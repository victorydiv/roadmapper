using Roadmapper.Data.Portfolio;

namespace Roadmapper.Web;

/// <summary>
/// Keeps linked workbooks (e.g. a customer matrix in OneDrive) up to date: every few seconds it rebuilds each one and
/// rewrites the file only if its contents changed. OneDrive then uploads it like any other file in the folder.
/// </summary>
public sealed class LinkedWorkbookWriter(IServiceScopeFactory scopes, ILogger<LinkedWorkbookWriter> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var svc = scope.ServiceProvider.GetRequiredService<PortfolioService>();
                foreach (var r in await svc.RefreshLinkedWorkbooksAsync())
                    if (r.Outcome == LinkedWriteOutcome.Failed) log.LogDebug("Linked workbook not updated: {Error}", r.Error);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Updating linked workbooks failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>The folders OneDrive syncs on this PC: the user's OneDrive and any SharePoint libraries they've synced.</summary>
public static class OneDriveFolders
{
    public static IReadOnlyList<string> Find()
    {
        var found = new List<string>();
        foreach (var v in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 0 } p) found.Add(p);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var providers = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
                foreach (var name in providers?.GetSubKeyNames() ?? [])
                {
                    using var k = providers!.OpenSubKey(name);
                    if (k?.GetValue("MountPoint") is string mount && mount.Length > 0) found.Add(mount);
                }
            }
            catch (Exception) { /* no registry access: the environment variables will do */ }
        }
        return found.Select(p => p.TrimEnd('\\')).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The synced folder <paramref name="path"/> is in, or null when OneDrive doesn't sync it.</summary>
    public static string? Containing(string path, IReadOnlyList<string> folders) => folders
        .Where(f => path.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(f => f.Length).FirstOrDefault();
}
