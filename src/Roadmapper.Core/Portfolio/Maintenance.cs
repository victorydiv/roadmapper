namespace Roadmapper.Core.Portfolio;

/// <summary>What users notice while maintenance runs.</summary>
public enum MaintenanceDowntime { None, Partial, Full }

/// <summary>
/// How often a maintenance event repeats: not at all, or every <see cref="MaintenanceEvent.RepeatEvery"/> days, weeks or
/// months. Months keep the first start's date (the 8th); <see cref="MonthWeekday"/> keeps its weekday and week (the
/// second Tuesday), and <see cref="MonthLastWeekday"/> the month's last such weekday (the last Friday).
/// </summary>
public enum MaintenanceRepeat { None, Days, Weeks, Months, MonthWeekday, MonthLastWeekday }

/// <summary>
/// Planned maintenance on an application: when it starts (local time, as entered), how long it lasts, what's done and
/// whether it takes the application down. It may repeat (e.g. every 2 weeks), until a date or indefinitely; each
/// repeat is an occurrence (see <see cref="MaintenanceRules.Occurrences"/>).
/// </summary>
public class MaintenanceEvent
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public Application? Application { get; set; }
    public string Description { get; set; } = "";
    public DateTime StartsAt { get; set; }
    public int DurationMinutes { get; set; }
    public MaintenanceDowntime Downtime { get; set; } = MaintenanceDowntime.Full;
    public MaintenanceRepeat Repeat { get; set; }
    /// <summary>Every how many days, weeks or months it repeats (1 or more).</summary>
    public int RepeatEvery { get; set; } = 1;
    /// <summary>The last day an occurrence may start; null repeats indefinitely.</summary>
    public DateOnly? RepeatUntil { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public bool Repeats => Repeat != MaintenanceRepeat.None;
}

/// <summary>
/// One occurrence of a maintenance event: the <see cref="Number"/>th (from 1), of <see cref="Of"/> when the series ends.
/// </summary>
public sealed record MaintenanceOccurrence(MaintenanceEvent Event, int Number, int? Of, DateTime Start, DateTime End)
{
    public bool IsPast(DateTime now) => End <= now;
    public bool IsUnderway(DateTime now) => Start <= now && now < End;
}

public static class MaintenanceRules
{
    public const int MaxDescriptionLength = 200;
    public const int MaxNotesLength = 2000;
    public const int MaxRepeatEvery = 365;
    /// <summary>Thirty days: the longest a single maintenance window can last.</summary>
    public const int MaxDurationMinutes = 30 * 24 * 60;
    /// <summary>No series lists more occurrences than this.</summary>
    public const int MaxOccurrences = 1000;

    /// <summary>The start of occurrence <paramref name="index"/> (0 = the first). Months keep the first's day, or the month's last day when it's shorter.</summary>
    public static DateTime StartOf(MaintenanceEvent e, int index)
    {
        var n = index * Math.Max(1, e.RepeatEvery);
        return e.Repeat switch
        {
            MaintenanceRepeat.Days => e.StartsAt.AddDays(n),
            MaintenanceRepeat.Weeks => e.StartsAt.AddDays(7 * n),
            MaintenanceRepeat.Months => e.StartsAt.AddMonths(n), // AddMonths clamps to the month's last day
            MaintenanceRepeat.MonthWeekday => WeekdayInMonth(e.StartsAt, n, WeekOf(e.StartsAt)),
            MaintenanceRepeat.MonthLastWeekday => WeekdayInMonth(e.StartsAt, n, 5),
            _ => e.StartsAt,
        };
    }

    /// <summary>Which week of its month a day falls in: 1 for days 1–7, 2 for 8–14, … 5 for 29–31.</summary>
    public static int WeekOf(DateTime d) => (d.Day - 1) / 7 + 1;

    /// <summary>Whether <paramref name="d"/> is the last of its weekday in its month.</summary>
    public static bool InLastWeek(DateTime d) => d.Day + 7 > DateTime.DaysInMonth(d.Year, d.Month);

    /// <summary>"second Tuesday", "last Friday": the weekday a monthly-by-weekday series keeps.</summary>
    public static string WeekdayLabel(DateTime start, bool last) =>
        $"{(last || WeekOf(start) == 5 ? "last" : Ordinals[WeekOf(start)])} {start.DayOfWeek}";

    private static readonly string[] Ordinals = ["", "first", "second", "third", "fourth"];

    /// <summary>
    /// The same weekday and time as <paramref name="first"/>, <paramref name="months"/> months on, in week
    /// <paramref name="week"/> of that month (1–4), or its last one (5).
    /// </summary>
    private static DateTime WeekdayInMonth(DateTime first, int months, int week)
    {
        var month = new DateTime(first.Year, first.Month, 1).AddMonths(months);
        int day;
        if (week >= 5)
        {
            day = DateTime.DaysInMonth(month.Year, month.Month);
            while (new DateTime(month.Year, month.Month, day).DayOfWeek != first.DayOfWeek) day--;
        }
        else day = 1 + ((int)first.DayOfWeek - (int)month.DayOfWeek + 7) % 7 + 7 * (week - 1);
        return new DateTime(month.Year, month.Month, day) + first.TimeOfDay;
    }

    /// <summary>How many occurrences the series has; null when it repeats indefinitely.</summary>
    public static int? Count(MaintenanceEvent e)
    {
        if (!e.Repeats) return 1;
        if (e.RepeatUntil is not { } until) return null;
        var last = until.ToDateTime(TimeOnly.MaxValue);
        var count = 0;
        while (count < MaxOccurrences && StartOf(e, count) <= last) count++;
        return Math.Max(count, 1);
    }

    /// <summary>
    /// The occurrences that overlap <paramref name="from"/>–<paramref name="to"/> (either may be null: unbounded), in
    /// order. One that repeats indefinitely is listed up to <paramref name="to"/>, so pass an end for those.
    /// </summary>
    public static List<MaintenanceOccurrence> Occurrences(MaintenanceEvent e, DateTime? from, DateTime? to)
    {
        var result = new List<MaintenanceOccurrence>();
        var of = Count(e);
        var limit = of ?? MaxOccurrences;
        var length = TimeSpan.FromMinutes(e.DurationMinutes);
        for (var i = 0; i < limit; i++)
        {
            var start = StartOf(e, i);
            if (to is { } t && start >= t) break;
            var end = start + length;
            if (from is { } f && end <= f) continue;
            result.Add(new MaintenanceOccurrence(e, i + 1, of, start, end));
        }
        return result;
    }

    /// <summary>The occurrences of all <paramref name="events"/> in the window, by start time.</summary>
    public static List<MaintenanceOccurrence> Schedule(IEnumerable<MaintenanceEvent> events, DateTime? from, DateTime? to) =>
        events.SelectMany(e => Occurrences(e, from, to)).OrderBy(o => o.Start).ThenBy(o => o.Event.Description, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The next occurrence that hasn't finished yet, of any of the events.</summary>
    public static MaintenanceOccurrence? Next(IEnumerable<MaintenanceEvent> events, DateTime now) =>
        events.Select(e => Occurrences(e, now, null).FirstOrDefault()).OfType<MaintenanceOccurrence>()
            .OrderBy(o => o.Start).FirstOrDefault();

    /// <summary>"Every 2 weeks until Mar 1, 2027", "Monthly", "Monthly on the second Tuesday", or "" for a single event.</summary>
    public static string RepeatLabel(MaintenanceEvent e)
    {
        if (!e.Repeats) return "";
        var n = Math.Max(1, e.RepeatEvery);
        var unit = e.Repeat switch { MaintenanceRepeat.Days => "day", MaintenanceRepeat.Weeks => "week", _ => "month" };
        var every = n == 1 ? e.Repeat switch { MaintenanceRepeat.Days => "Daily", MaintenanceRepeat.Weeks => "Weekly", _ => "Monthly" } : $"Every {n} {unit}s";
        if (e.Repeat is MaintenanceRepeat.MonthWeekday or MaintenanceRepeat.MonthLastWeekday)
            every += $" on the {WeekdayLabel(e.StartsAt, e.Repeat == MaintenanceRepeat.MonthLastWeekday)}";
        return e.RepeatUntil is { } u ? $"{every} until {u:MMM d, yyyy}" : every;
    }

    /// <summary>"45 min", "2 h", "1 h 30 min", "2 d 4 h".</summary>
    public static string Duration(int minutes)
    {
        var d = minutes / 1440;
        var h = minutes % 1440 / 60;
        var m = minutes % 60;
        var parts = new List<string>();
        if (d > 0) parts.Add($"{d} d");
        if (h > 0) parts.Add($"{h} h");
        if (m > 0 || parts.Count == 0) parts.Add($"{m} min");
        return string.Join(" ", parts);
    }

    public static string Label(MaintenanceDowntime d) => d switch
    {
        MaintenanceDowntime.None => "No downtime",
        MaintenanceDowntime.Partial => "Partial / degraded",
        _ => "Full outage",
    };
}

/// <summary>A maintenance event being added or edited. The duration is entered as a number and a unit.</summary>
public class MaintenanceDraft
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public string Description { get; set; } = "";
    public DateTime? StartsAt { get; set; }
    public decimal? Duration { get; set; } = 2;
    /// <summary>Minutes in one <see cref="Duration"/> unit: 1, 60 or 1440.</summary>
    public int DurationUnit { get; set; } = 60;
    public MaintenanceDowntime Downtime { get; set; } = MaintenanceDowntime.Full;
    public MaintenanceRepeat Repeat { get; set; }
    public int RepeatEvery { get; set; } = 1;
    public DateOnly? RepeatUntil { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    /// <summary>
    /// Keeps a monthly-by-weekday repeat consistent with the start: a start in the month's fifth week can only be its
    /// last weekday, and "last" needs a start in the month's last week (otherwise it's the start's own week).
    /// </summary>
    public void FitRepeatToStart()
    {
        if (StartsAt is not { } s) return;
        if (Repeat == MaintenanceRepeat.MonthWeekday && MaintenanceRules.WeekOf(s) == 5) Repeat = MaintenanceRepeat.MonthLastWeekday;
        else if (Repeat == MaintenanceRepeat.MonthLastWeekday && !MaintenanceRules.InLastWeek(s)) Repeat = MaintenanceRepeat.MonthWeekday;
    }
    public int DurationMinutes => Duration is { } d ? (int)Math.Round(d * DurationUnit, MidpointRounding.AwayFromZero) : 0;

    public static MaintenanceDraft New(int applicationId, DateOnly day) =>
        new() { ApplicationId = applicationId, StartsAt = day.ToDateTime(new TimeOnly(22, 0)) };

    public static MaintenanceDraft From(MaintenanceEvent e)
    {
        var (amount, unit) = e.DurationMinutes % 1440 == 0 ? (e.DurationMinutes / 1440m, 1440)
            : e.DurationMinutes % 60 == 0 ? (e.DurationMinutes / 60m, 60) : (e.DurationMinutes, 1);
        return new()
        {
            Id = e.Id, ApplicationId = e.ApplicationId, Description = e.Description, StartsAt = e.StartsAt, Duration = amount, DurationUnit = unit,
            Downtime = e.Downtime, Repeat = e.Repeat, RepeatEvery = e.RepeatEvery, RepeatUntil = e.RepeatUntil, Notes = e.Notes,
        };
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Description)) return "Describe the maintenance.";
        if (Description.Trim().Length > MaintenanceRules.MaxDescriptionLength) return $"Description can be at most {MaintenanceRules.MaxDescriptionLength} characters.";
        if (StartsAt is null) return "Enter when it starts.";
        if (DurationUnit is not (1 or 60 or 1440)) return "Choose minutes, hours or days for the duration.";
        if (DurationMinutes <= 0) return "Enter how long it lasts.";
        if (DurationMinutes > MaintenanceRules.MaxDurationMinutes) return "Maintenance can last at most 30 days.";
        if (Repeat != MaintenanceRepeat.None)
        {
            if (RepeatEvery is < 1 or > MaintenanceRules.MaxRepeatEvery) return $"Repeat every 1 to {MaintenanceRules.MaxRepeatEvery}.";
            if (RepeatUntil is { } u && u < DateOnly.FromDateTime(StartsAt.Value)) return "The repeat end date is before it starts.";
        }
        if (Notes?.Trim().Length > MaintenanceRules.MaxNotesLength) return $"Notes can be at most {MaintenanceRules.MaxNotesLength} characters.";
        return null;
    }

    public void ApplyTo(MaintenanceEvent e)
    {
        FitRepeatToStart();
        e.ApplicationId = ApplicationId;
        e.Description = Description.Trim();
        e.StartsAt = DateTime.SpecifyKind(StartsAt!.Value.AddSeconds(-StartsAt.Value.Second).AddMilliseconds(-StartsAt.Value.Millisecond), DateTimeKind.Unspecified);
        e.DurationMinutes = DurationMinutes;
        e.Downtime = Downtime;
        e.Repeat = Repeat;
        e.RepeatEvery = Repeat == MaintenanceRepeat.None ? 1 : RepeatEvery;
        e.RepeatUntil = Repeat == MaintenanceRepeat.None ? null : RepeatUntil;
        e.Notes = DraftText.Clean(Notes);
    }
}
