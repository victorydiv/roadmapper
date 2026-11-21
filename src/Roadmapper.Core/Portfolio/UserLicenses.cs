namespace Roadmapper.Core.Portfolio;

/// <summary>
/// A user count taken for an application on a date (a license audit), with the number of users allowed at the time, so
/// past audits still compare with the limit that applied then.
/// </summary>
public class UserAudit
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public Application? Application { get; set; }
    public DateOnly AuditedOn { get; set; }
    public int UserCount { get; set; }
    /// <summary>The application's <see cref="Application.MaxUsers"/> when the count was recorded.</summary>
    public int? MaxUsers { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>How a user count compares with the users allowed.</summary>
public enum LicenseState { NoLimit, NotAudited, Over, AtLimit, Near, Ok, Underused }

/// <summary>An application's allowed users against its latest audit, and the change since the audit before.</summary>
public sealed record LicenseUsage(Application App, int? MaxUsers, UserAudit? Latest, UserAudit? Previous, LicenseState State)
{
    public int? Count => Latest?.UserCount;
    /// <summary>Allowed users not in use (negative when over).</summary>
    public int? Spare => MaxUsers is { } m && Count is { } c ? m - c : null;
    public int? Percent => MaxUsers is > 0 && Count is { } c ? (int)Math.Round(c * 100m / MaxUsers.Value, MidpointRounding.AwayFromZero) : null;
    public int? Change => Latest is { } l && Previous is { } p ? l.UserCount - p.UserCount : null;
}

public static class LicenseRules
{
    /// <summary>At or above this share of the limit, an application is nearly full.</summary>
    public const int NearPercent = 90;
    /// <summary>Below this share of the limit, licenses may be going to waste.</summary>
    public const int UnderusedPercent = 50;
    public const int MaxUsersLimit = 10_000_000;

    public static LicenseState State(int? maxUsers, int? count)
    {
        if (maxUsers is not { } max) return LicenseState.NoLimit;
        if (count is not { } c) return LicenseState.NotAudited;
        if (c > max) return LicenseState.Over;
        if (c == max) return LicenseState.AtLimit;
        if (c * 100 >= max * NearPercent) return LicenseState.Near;
        if (c * 100 < max * UnderusedPercent) return LicenseState.Underused;
        return LicenseState.Ok;
    }

    /// <summary>
    /// An application's usage from its audits (any order): the latest count against the application's current limit, or
    /// the limit recorded with the audit when the application no longer has one.
    /// </summary>
    public static LicenseUsage Usage(Application app, IEnumerable<UserAudit> audits)
    {
        var ordered = audits.OrderByDescending(a => a.AuditedOn).ThenByDescending(a => a.Id).Take(2).ToList();
        var latest = ordered.FirstOrDefault();
        var max = app.MaxUsers ?? latest?.MaxUsers;
        return new LicenseUsage(app, max, latest, ordered.ElementAtOrDefault(1), State(max, latest?.UserCount));
    }

    public static string Label(LicenseState s) => s switch
    {
        LicenseState.Over => "Over the limit",
        LicenseState.AtLimit => "At the limit",
        LicenseState.Near => "Nearly full",
        LicenseState.Ok => "Within the limit",
        LicenseState.Underused => "Under-used",
        LicenseState.NotAudited => "Not audited",
        _ => "No limit set",
    };

    /// <summary>The worst first: over, at the limit, nearly full, then the rest.</summary>
    public static int Severity(LicenseState s) => s switch
    {
        LicenseState.Over => 0,
        LicenseState.AtLimit => 1,
        LicenseState.Near => 2,
        LicenseState.Underused => 3,
        LicenseState.NotAudited => 4,
        LicenseState.Ok => 5,
        _ => 6,
    };
}

/// <summary>A user count being recorded.</summary>
public class UserAuditDraft
{
    public int ApplicationId { get; set; }
    public DateOnly AuditedOn { get; set; }
    public int? UserCount { get; set; }
    public string? Note { get; set; }

    public string? Validate()
    {
        if (UserCount is null) return "Enter the number of users counted.";
        if (UserCount is < 0 or > LicenseRules.MaxUsersLimit) return "A user count must be between 0 and 10,000,000.";
        if (Note?.Trim().Length > SowRules.MaxNoteLength) return $"A note can be at most {SowRules.MaxNoteLength} characters.";
        return null;
    }
}
