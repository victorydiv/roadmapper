using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;

namespace Roadmapper.Data.Portfolio;

/// <summary>What happened when a linked workbook was brought up to date.</summary>
public enum LinkedWriteOutcome { Written, Unchanged, Failed }

public sealed record LinkedWriteResult(LinkedWriteOutcome Outcome, string? Error = null);

public partial class PortfolioService
{
    // One write at a time across the app: the background refresh and "Update now" can't overlap on the same file.
    private static readonly SemaphoreSlim LinkedWriteLock = new(1, 1);

    public async Task<LinkedWorkbook?> GetLinkedWorkbookAsync(AppCategory category)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.LinkedWorkbooks.AsNoTracking().FirstOrDefaultAsync(l => l.Category == category);
    }

    public async Task<List<LinkedWorkbook>> GetLinkedWorkbooksAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.LinkedWorkbooks.AsNoTracking().ToListAsync();
    }

    /// <summary>
    /// Links (or re-links) a comparison to a file, then writes it straight away. <paramref name="path"/> may be a folder,
    /// which gets the default file name. Returns the link as saved; a failed first write is recorded on it, not thrown.
    /// </summary>
    public async Task<LinkedWorkbook> LinkWorkbookAsync(AppCategory category, string? path, LinkedWorkbookContent content)
    {
        var full = LinkedWorkbookRules.Normalize(path, category, content);
        if (LinkedWorkbookRules.Validate(full) is { } error) throw new InvalidOperationException(error);
        full = Path.GetFullPath(full);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var link = await db.LinkedWorkbooks.FirstOrDefaultAsync(l => l.Category == category);
            if (link is null) link = db.LinkedWorkbooks.Add(new LinkedWorkbook { Category = category }).Entity;
            if (!string.Equals(link.Path, full, StringComparison.OrdinalIgnoreCase) || link.Content != content)
                (link.LastHash, link.LastWrittenAt) = (null, null); // a new file: write it whatever was written before
            (link.Path, link.Content, link.LastError, link.LastErrorAt) = (full, content, null, null);
            await db.SaveChangesAsync();
        }
        await WriteLinkedWorkbookAsync(category, force: true);
        return (await GetLinkedWorkbookAsync(category))!;
    }

    /// <summary>Stops keeping the file up to date. The file itself is left where it is.</summary>
    public async Task UnlinkWorkbookAsync(AppCategory category)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.LinkedWorkbooks.Where(l => l.Category == category).ExecuteDeleteAsync();
    }

    /// <summary>Brings every linked workbook up to date; called in the background every few seconds.</summary>
    public async Task<List<LinkedWriteResult>> RefreshLinkedWorkbooksAsync()
    {
        var results = new List<LinkedWriteResult>();
        foreach (var link in await GetLinkedWorkbooksAsync())
            results.Add(await WriteLinkedWorkbookAsync(link.Category));
        return results;
    }

    /// <summary>
    /// Writes the comparison's linked file if what it holds has changed, the file is missing, or <paramref name="force"/>.
    /// The workbook is written beside the file and then swapped in, so readers never see half a file. Failures (the
    /// file is open in Excel, the folder is gone) are recorded on the link and retried next time.
    /// </summary>
    public async Task<LinkedWriteResult> WriteLinkedWorkbookAsync(AppCategory category, bool force = false)
    {
        await LinkedWriteLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            if (await db.LinkedWorkbooks.FirstOrDefaultAsync(l => l.Category == category) is not { } link)
                return new LinkedWriteResult(LinkedWriteOutcome.Failed, "This comparison isn't linked to a file.");

            var m = await GetCapabilityMatrixAsync(category);
            var deployments = await GetDeploymentsAsync(category);
            var bytes = link.Content == LinkedWorkbookContent.CustomerMatrix
                ? CapabilityExport.CustomersXlsx(m, deployments)
                : CapabilityExport.ToXlsx(m, deployments);
            var hash = ContentHash(bytes);
            if (!force && hash == link.LastHash && link.LastError is null && File.Exists(link.Path))
                return new LinkedWriteResult(LinkedWriteOutcome.Unchanged);

            try
            {
                WriteReplacing(link.Path, bytes);
                (link.LastHash, link.LastWrittenAt, link.LastError, link.LastErrorAt) = (hash, DateTime.UtcNow, null, null);
                await db.SaveChangesAsync();
                return new LinkedWriteResult(LinkedWriteOutcome.Written);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var message = Explain(ex, link.Path);
                if (message != link.LastError) (link.LastError, link.LastErrorAt) = (message, DateTime.UtcNow);
                await db.SaveChangesAsync();
                return new LinkedWriteResult(LinkedWriteOutcome.Failed, message);
            }
        }
        finally { LinkedWriteLock.Release(); }
    }

    private static void WriteReplacing(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        // OneDrive doesn't upload files named ~$…, so the half-written copy never syncs.
        var temp = Path.Combine(dir, $"~$rm-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private const string OpenInExcel = "The file is open (in Excel?), so it couldn't be updated. It will be updated once it's closed.";

    private static string Explain(Exception ex, string path) => ex switch
    {
        // Replacing a file Excel has open can fail as "access denied" rather than a sharing violation.
        UnauthorizedAccessException when IsInUse(path) => OpenInExcel,
        UnauthorizedAccessException => $"Roadmapper isn't allowed to write {path}. Is it read-only? Otherwise pick another folder.",
        DirectoryNotFoundException => $"The folder {Path.GetDirectoryName(path)} can't be found. Is the drive or OneDrive connected?",
        // Sharing (32) and lock (33) violations: someone has the file open.
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 => OpenInExcel,
        _ => $"Couldn't write the file: {ex.Message}",
    };

    private static bool IsInUse(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // Package parts that differ on every build without the data changing: document properties (the time it was made,
    // under a random name in package/) and the package's own relationships (random ids).
    private static readonly string[] VolatileParts = ["docProps/", "package/", "_rels/"];

    /// <summary>
    /// A hash of the workbook's contents, leaving out the parts that change on every build, so the same data gives the
    /// same hash and the file isn't rewritten (and re-uploaded) for nothing.
    /// </summary>
    internal static string ContentHash(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in zip.Entries.Where(e => !VolatileParts.Any(p => e.FullName.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes(entry.FullName));
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            sha.AppendData(ms.ToArray());
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
