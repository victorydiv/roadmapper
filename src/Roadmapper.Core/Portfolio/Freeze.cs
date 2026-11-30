namespace Roadmapper.Core.Portfolio;

/// <summary>
/// A change freeze: whole days (<see cref="StartsOn"/> to <see cref="EndsOn"/>, both included) when no changes or
/// maintenance should happen, e.g. peak season or year-end close. It applies to every application when
/// <see cref="IsGlobal"/>, otherwise to the ones in <see cref="Applications"/>.
/// </summary>
public class FreezePeriod
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public bool IsGlobal { get; set; }
    public string? Notes { get; set; }
    public List<FreezePeriodApplication> Applications { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The first moment after the freeze: midnight at the end of <see cref="EndsOn"/>.</summary>
    public DateTime EndsAt => EndsOn.AddDays(1).ToDateTime(TimeOnly.MinValue);
    public DateTime StartsAt => StartsOn.ToDateTime(TimeOnly.MinValue);
    public int Days => EndsOn.DayNumber - StartsOn.DayNumber + 1;
}

/// <summary>An application a (non-global) freeze period applies to.</summary>
public class FreezePeriodApplication
{
    public int FreezePeriodId { get; set; }
    public FreezePeriod? FreezePeriod { get; set; }
    public int ApplicationId { get; set; }
    public Application? Application { get; set; }
}

public enum FreezeState { Upcoming, Active, Ended }

public static class FreezeRules
{
    public const int MaxNotesLength = 2000;

    public static bool AppliesTo(FreezePeriod f, int applicationId) =>
        f.IsGlobal || f.Applications.Any(a => a.ApplicationId == applicationId);

    public static FreezeState State(FreezePeriod f, DateOnly today) =>
        today < f.StartsOn ? FreezeState.Upcoming : today > f.EndsOn ? FreezeState.Ended : FreezeState.Active;

    /// <summary>Whether a window from <paramref name="start"/> to <paramref name="end"/> touches the freeze.</summary>
    public static bool Overlaps(FreezePeriod f, DateTime start, DateTime end) => start < f.EndsAt && end > f.StartsAt;

    /// <summary>The freezes (of those given) that a maintenance occurrence falls in.</summary>
    public static List<FreezePeriod> During(IEnumerable<FreezePeriod> freezes, MaintenanceOccurrence o) =>
        freezes.Where(f => Overlaps(f, o.Start, o.End)).ToList();

    /// <summary>Freezes that haven't ended, by start: the active ones first.</summary>
    public static List<FreezePeriod> Current(IEnumerable<FreezePeriod> freezes, DateOnly today) =>
        freezes.Where(f => f.EndsOn >= today).OrderBy(f => f.StartsOn).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"Nov 16 – Jan 4, 2027", "Dec 24, 2026", "Dec 1 – 5, 2026".</summary>
    public static string Dates(FreezePeriod f)
    {
        if (f.StartsOn == f.EndsOn) return $"{f.StartsOn:MMM d, yyyy}";
        if (f.StartsOn.Year != f.EndsOn.Year) return $"{f.StartsOn:MMM d, yyyy} – {f.EndsOn:MMM d, yyyy}";
        if (f.StartsOn.Month != f.EndsOn.Month) return $"{f.StartsOn:MMM d} – {f.EndsOn:MMM d, yyyy}";
        return $"{f.StartsOn:MMM d} – {f.EndsOn:d, yyyy}";
    }

    /// <summary>"Active, ends in 3 days", "Starts in 12 days", "Ended Jan 4".</summary>
    public static string StateLabel(FreezePeriod f, DateOnly today) => State(f, today) switch
    {
        FreezeState.Active => f.EndsOn == today ? "Active, last day" : $"Active, {Plural(f.EndsOn.DayNumber - today.DayNumber, "day")} left",
        FreezeState.Upcoming => f.StartsOn.DayNumber - today.DayNumber == 1 ? "Starts tomorrow" : $"Starts in {Plural(f.StartsOn.DayNumber - today.DayNumber, "day")}",
        _ => $"Ended {f.EndsOn:MMM d, yyyy}",
    };

    private static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")}";
}

/// <summary>A freeze period being added or edited.</summary>
public class FreezeDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateOnly? StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public bool IsGlobal { get; set; }
    public HashSet<int> ApplicationIds { get; set; } = [];
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public static FreezeDraft From(FreezePeriod f) => new()
    {
        Id = f.Id, Name = f.Name, StartsOn = f.StartsOn, EndsOn = f.EndsOn, IsGlobal = f.IsGlobal, Notes = f.Notes,
        ApplicationIds = f.Applications.Select(a => a.ApplicationId).ToHashSet(),
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Name the freeze period.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (StartsOn is null || EndsOn is null) return "Enter the first and last day of the freeze.";
        if (EndsOn < StartsOn) return "The last day is before the first.";
        if (!IsGlobal && ApplicationIds.Count == 0) return "Choose the applications it applies to, or make it global.";
        if (Notes?.Trim().Length > FreezeRules.MaxNotesLength) return $"Notes can be at most {FreezeRules.MaxNotesLength} characters.";
        return null;
    }

    /// <summary>Copies the fields; the service sets the applications.</summary>
    public void ApplyTo(FreezePeriod f)
    {
        f.Name = Name.Trim();
        f.StartsOn = StartsOn!.Value;
        f.EndsOn = EndsOn!.Value;
        f.IsGlobal = IsGlobal;
        f.Notes = DraftText.Clean(Notes);
    }
}
