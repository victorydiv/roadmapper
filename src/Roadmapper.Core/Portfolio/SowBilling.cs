namespace Roadmapper.Core.Portfolio;

/// <summary>
/// Money billed against a statement of work: an invoice, a timesheet, a purchase. A SOW is either written here
/// (<see cref="SowId"/>) or uploaded to a development project (<see cref="DevProjectId"/>); exactly one is set. Entries
/// add up to what the project has spent, which is compared with its budget overall and by category: a written SOW's
/// cost lines (one-time plus a year of annual costs) or the development project's cost breakdown.
/// </summary>
public class SowBillingEntry
{
    public int Id { get; set; }
    public int? SowId { get; set; }
    public Sow? Sow { get; set; }
    public int? DevProjectId { get; set; }
    public DevProject? DevProject { get; set; }
    public DateOnly BilledOn { get; set; }
    /// <summary>The category, for a written SOW.</summary>
    public SowCostCategory Category { get; set; }
    /// <summary>The cost category (DEV, QA…), for a development project's SOW.</summary>
    public int? DevCategoryId { get; set; }
    public DevCostCategory? DevCategory { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Hours billed, for labor; compared with the hours the SOW planned.</summary>
    public decimal? Hours { get; set; }
    /// <summary>What was billed; a negative amount is a credit.</summary>
    public decimal Amount { get; set; }
    /// <summary>An invoice, PO or timesheet number.</summary>
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public BillingTarget Target => DevProjectId is { } p ? new(BillingKind.DevProject, p) : new(BillingKind.Sow, SowId ?? 0);

    /// <summary>The entry's category as a <see cref="BillingCategory.Key"/>.</summary>
    public string CategoryKey => DevProjectId is not null ? SowBillingRules.DevKey(DevCategoryId ?? 0) : Category.ToString();
}

/// <summary>Where a SOW lives: written here, or uploaded to a development project.</summary>
public enum BillingKind { Sow, DevProject }

/// <summary>What billing is recorded against: a written SOW or a development project's (uploaded) SOW.</summary>
public readonly record struct BillingTarget(BillingKind Kind, int Id)
{
    public static BillingTarget OfSow(int id) => new(BillingKind.Sow, id);
    public static BillingTarget OfDevProject(int id) => new(BillingKind.DevProject, id);

    /// <summary>The SOW's page, where its billing is.</summary>
    public string Href => Kind == BillingKind.Sow ? $"/sows/{Id}" : $"/sows/project/{Id}";
}

/// <summary>
/// A category billing can be recorded in, with what the SOW budgets for it. <see cref="Key"/> is the
/// <see cref="SowCostCategory"/> name for a written SOW, or "d" + the cost category's id for a development project.
/// <see cref="Rate"/> prices billed hours (null when nothing sets one).
/// </summary>
public sealed record BillingCategory(string Key, string Label, decimal Budget, decimal BudgetHours, decimal? Rate, bool IsLabor);

/// <summary>How a budget stands: nothing to compare with, fine, close to the limit, or over it.</summary>
public enum BudgetState { NoBudget, Ok, Near, Over }

/// <summary>Budget and spending for one cost category of a SOW.</summary>
public sealed record SowSpendRow(string Key, string Label, decimal Budget, decimal Spent, decimal BudgetHours, decimal HoursUsed, BudgetState State)
{
    public decimal Remaining => Budget - Spent;
    public decimal? Percent => Budget > 0 ? Math.Round(Spent / Budget * 100, 1) : null;
}

/// <summary>A SOW's budget against what has been billed.</summary>
public sealed record SowSpend(decimal Budget, decimal Spent, decimal BudgetHours, decimal HoursUsed, BudgetState State, BudgetState HoursState,
    IReadOnlyList<SowSpendRow> Rows, int Entries)
{
    public decimal Remaining => Budget - Spent;
    public decimal? Percent => Budget > 0 ? Math.Round(Spent / Budget * 100, 1) : null;
    /// <summary>Categories that are over their own budget (or billed with no budget), even when the total isn't.</summary>
    public IEnumerable<SowSpendRow> OverRows => Rows.Where(r => r.State == BudgetState.Over);
}

public static class SowBillingRules
{
    public const int DefaultWarnPercent = 80;
    public const int MaxReferenceLength = 50;

    /// <summary>The <see cref="BillingCategory.Key"/> of a development cost category.</summary>
    public static string DevKey(int categoryId) => $"d{categoryId}";

    /// <summary>The cost category id in a development key ("d3" → 3), else null.</summary>
    public static int? ParseDevKey(string? key) =>
        key is { Length: > 1 } && key[0] == 'd' && int.TryParse(key.AsSpan(1), out var id) && id > 0 ? id : null;

    /// <summary>Over when spent is more than the budget; near when it reaches <paramref name="warnPercent"/>% of it.</summary>
    public static BudgetState State(decimal budget, decimal spent, int warnPercent)
    {
        if (budget <= 0) return spent > 0 ? BudgetState.Over : BudgetState.NoBudget;
        if (spent > budget) return BudgetState.Over;
        return spent * 100 >= budget * warnPercent ? BudgetState.Near : BudgetState.Ok;
    }

    /// <summary>Hours a cost line plans: labor lines counted in hours.</summary>
    public static decimal PlannedHours(ISowCost line, string? unit, decimal quantity) =>
        SowRules.IsLabor(line.Category) && (unit ?? "hour").StartsWith("hour", StringComparison.OrdinalIgnoreCase) ? quantity : 0;

    /// <summary>
    /// A written SOW's budget by category, in print order: its one-time costs plus one year of its annual costs. The rate
    /// for billed hours is the category's labor amount ÷ its hours.
    /// </summary>
    public static IReadOnlyList<BillingCategory> Budget(Sow sow) => SowRules.Categories.Select(c =>
    {
        var lines = sow.Lines.Where(l => l.Category == c).ToList();
        var hourly = lines.Where(l => PlannedHours(l, l.Unit, l.Quantity) > 0).ToList();
        var hours = hourly.Sum(l => l.Quantity);
        decimal? rate = hours > 0 ? Math.Round(hourly.Sum(l => l.Amount) / hours, 2, MidpointRounding.AwayFromZero) : null;
        return new BillingCategory(c.ToString(), PortfolioText.Label(c), lines.Sum(l => l.Amount), hours, rate, SowRules.IsLabor(c));
    }).ToList();

    /// <summary>
    /// A development project's budget: its cost breakdown, by cost category in their order (every category, so any can be
    /// billed). The rate for billed hours is the category's hourly cost on the project, else the category's default rate.
    /// </summary>
    public static IReadOnlyList<BillingCategory> Budget(DevProject project, IEnumerable<DevCostCategory> categories) =>
        categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Select(c =>
        {
            var lines = project.CostLines.Where(l => l.CategoryId == c.Id).ToList();
            var hourly = lines.Where(l => l.Hours is > 0).ToList();
            var hours = hourly.Sum(l => l.Hours!.Value);
            decimal? rate = hours > 0 ? Math.Round(hourly.Sum(l => l.Amount) / hours, 2, MidpointRounding.AwayFromZero) : c.DefaultRate;
            return new BillingCategory(DevKey(c.Id), c.Name, lines.Sum(l => l.Amount), hours, rate, true);
        }).ToList();

    /// <summary>
    /// A budget against the billing entries. Every category with a budget or a bill gets a row, in the budget's order;
    /// entries in a category the budget doesn't list come last.
    /// </summary>
    public static SowSpend Spend(IReadOnlyList<BillingCategory> budget, IEnumerable<SowBillingEntry> entries, int warnPercent = DefaultWarnPercent)
    {
        var bills = entries.ToList();
        var byKey = bills.ToLookup(b => b.CategoryKey);
        var rows = new List<SowSpendRow>();
        foreach (var c in budget)
        {
            var billed = byKey[c.Key].ToList();
            var spent = billed.Sum(b => b.Amount);
            if (c.Budget == 0 && spent == 0) continue;
            rows.Add(new SowSpendRow(c.Key, c.Label, c.Budget, spent, c.BudgetHours, billed.Sum(b => b.Hours ?? 0), State(c.Budget, spent, warnPercent)));
        }
        foreach (var g in byKey.Where(g => budget.All(c => c.Key != g.Key)))
        {
            var spent = g.Sum(b => b.Amount);
            rows.Add(new SowSpendRow(g.Key, g.First().DevCategory?.Name ?? "Other", 0, spent, 0, g.Sum(b => b.Hours ?? 0), State(0, spent, warnPercent)));
        }
        var total = rows.Sum(r => r.Budget);
        var used = rows.Sum(r => r.Spent);
        var (hours, hoursUsed) = (rows.Sum(r => r.BudgetHours), rows.Sum(r => r.HoursUsed));
        return new SowSpend(total, used, hours, hoursUsed, State(total, used, warnPercent),
            hours > 0 || hoursUsed > 0 ? State(hours, hoursUsed, warnPercent) : BudgetState.NoBudget, rows, bills.Count);
    }

    /// <summary>A written SOW's budget against its billing entries.</summary>
    public static SowSpend Spend(Sow sow, IEnumerable<SowBillingEntry> entries, int warnPercent = DefaultWarnPercent) =>
        Spend(Budget(sow), entries, warnPercent);

    /// <summary>A development project's cost breakdown against its billing entries.</summary>
    public static SowSpend Spend(DevProject project, IEnumerable<DevCostCategory> categories, IEnumerable<SowBillingEntry> entries, int warnPercent = DefaultWarnPercent) =>
        Spend(Budget(project, categories), entries, warnPercent);

    /// <summary>
    /// The SOW's hourly rate for a category (its labor amount ÷ its hours), to price billed hours; null when the
    /// category has no hours planned.
    /// </summary>
    public static decimal? HourlyRate(Sow sow, SowCostCategory category) =>
        Budget(sow).First(c => c.Key == category.ToString()).Rate;

    /// <summary>A few words for a budget state.</summary>
    public static string Label(BudgetState state) => state switch
    {
        BudgetState.Over => "Over budget",
        BudgetState.Near => "Nearly spent",
        BudgetState.Ok => "Within budget",
        _ => "No budget",
    };
}

/// <summary>A billing entry being added or edited.</summary>
public class SowBillingDraft
{
    public int Id { get; set; }
    public BillingTarget Target { get; set; }
    public DateOnly BilledOn { get; set; }
    /// <summary>A <see cref="BillingCategory.Key"/>: a <see cref="SowCostCategory"/> name for a written SOW, "d" + id for a development project.</summary>
    public string CategoryKey { get; set; } = nameof(SowCostCategory.ItInfrastructure);
    public string Description { get; set; } = "";
    public decimal? Hours { get; set; }
    public decimal? Amount { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }

    public bool IsNew => Id == 0;

    /// <summary>Shorthand for a written SOW's entry: sets the target and category.</summary>
    public int SowId { set => Target = BillingTarget.OfSow(value); }
    public SowCostCategory Category { set => CategoryKey = value.ToString(); }

    public static SowBillingDraft From(SowBillingEntry b) => new()
    {
        Id = b.Id, Target = b.Target, BilledOn = b.BilledOn, CategoryKey = b.CategoryKey, Description = b.Description,
        Hours = b.Hours is { } h ? SowRules.Plain(h) : null, Amount = SowRules.Plain(b.Amount), Reference = b.Reference, Note = b.Note,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Description)) return "Say what was billed.";
        if (Description.Trim().Length > SowRules.MaxLineLength) return $"A description can be at most {SowRules.MaxLineLength} characters.";
        if (Amount is null) return "Enter the amount billed.";
        if (Hours < 0) return "Hours can't be negative.";
        if (Reference?.Trim().Length > SowBillingRules.MaxReferenceLength) return $"A reference can be at most {SowBillingRules.MaxReferenceLength} characters.";
        if (Note?.Trim().Length > SowRules.MaxNoteLength) return $"A note can be at most {SowRules.MaxNoteLength} characters.";
        var validCategory = Target.Kind == BillingKind.Sow
            ? Enum.TryParse<SowCostCategory>(CategoryKey, out var c) && Enum.IsDefined(c) && !int.TryParse(CategoryKey, out _)
            : SowBillingRules.ParseDevKey(CategoryKey) is not null;
        if (!validCategory) return "Choose a category.";
        return null;
    }

    public void ApplyTo(SowBillingEntry b)
    {
        if (Target.Kind == BillingKind.Sow)
        {
            (b.SowId, b.DevProjectId, b.DevCategoryId) = (Target.Id, null, null);
            b.Category = Enum.Parse<SowCostCategory>(CategoryKey);
        }
        else
        {
            (b.SowId, b.DevProjectId, b.DevCategoryId) = (null, Target.Id, SowBillingRules.ParseDevKey(CategoryKey));
            b.Category = default;
        }
        b.BilledOn = BilledOn;
        b.Description = Description.Trim();
        b.Hours = Hours is > 0 ? Hours : null;
        b.Amount = Math.Round(Amount ?? 0, 2, MidpointRounding.AwayFromZero);
        b.Reference = DraftText.Clean(Reference);
        b.Note = DraftText.Clean(Note);
    }
}
