namespace Roadmapper.Core.Portfolio;

/// <summary>What a linked workbook holds: just the customer matrix, or the whole comparison export.</summary>
public enum LinkedWorkbookContent { CustomerMatrix, FullWorkbook }

/// <summary>
/// A comparison's Excel file kept up to date in a folder, typically one OneDrive or SharePoint syncs, so others see the
/// latest customer matrix without asking for an export. One per category. Roadmapper overwrites the file whenever what
/// it would write changes; edits made in the file itself are lost.
/// </summary>
public class LinkedWorkbook
{
    public int Id { get; set; }
    public AppCategory Category { get; set; }
    /// <summary>The full path of the .xlsx file on this PC.</summary>
    public string Path { get; set; } = "";
    public LinkedWorkbookContent Content { get; set; } = LinkedWorkbookContent.CustomerMatrix;
    /// <summary>When the file was last written.</summary>
    public DateTime? LastWrittenAt { get; set; }
    /// <summary>A hash of what was last written, so the file is only rewritten when its contents change.</summary>
    public string? LastHash { get; set; }
    /// <summary>Why the last attempt failed (e.g. the file is open in Excel); null when it worked.</summary>
    public string? LastError { get; set; }
    public DateTime? LastErrorAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class LinkedWorkbookRules
{
    public const int MaxPathLength = 400;

    /// <summary>"YMS customer matrix.xlsx" or "YMS comparison.xlsx".</summary>
    public static string DefaultFileName(AppCategory category, LinkedWorkbookContent content) =>
        $"{PortfolioText.Label(category)} {(content == LinkedWorkbookContent.CustomerMatrix ? "customer matrix" : "comparison")}.xlsx";

    /// <summary>
    /// The path as typed or pasted: quotes from Explorer's "Copy as path" removed, %VARIABLES% expanded, and a folder
    /// (ending in a slash, or with no .xlsx name) completed with the default file name.
    /// </summary>
    public static string Normalize(string? text, AppCategory category, LinkedWorkbookContent content)
    {
        var p = Environment.ExpandEnvironmentVariables((text ?? "").Trim().Trim('"').Trim());
        if (p.Length == 0) return "";
        if (p.EndsWith('\\') || p.EndsWith('/') || !p.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) && System.IO.Path.GetExtension(p).Length == 0)
            p = System.IO.Path.Combine(p, DefaultFileName(category, content));
        return p;
    }

    /// <summary>Null when <paramref name="path"/> (already normalized) can be used.</summary>
    public static string? Validate(string path)
    {
        if (path.Length == 0) return "Type the folder or file to keep up to date, e.g. a folder in your OneDrive.";
        if (path.Length > MaxPathLength) return $"The path can be at most {MaxPathLength} characters.";
        if (path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return "The path has characters a file path can't have.";
        if (!System.IO.Path.IsPathFullyQualified(path)) return @"Use the full path, starting with the drive, e.g. C:\Users\you\OneDrive - Kenco Group\…";
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return "The file must be an Excel workbook (.xlsx).";
        if (System.IO.Path.GetFileName(path).IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return "The file name has characters a file name can't have.";
        return null;
    }
}
