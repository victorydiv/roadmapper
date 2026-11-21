namespace Roadmapper.Core.Portfolio;

/// <summary>
/// Turns a signed SOW written here into a development project in a product's pipeline: its name, customer, number
/// (as the reference), overview (as the description) and one-time costs (as the cost breakdown). Annual costs are left
/// out: they're running costs, not the project's. The project stays linked to the SOW (<see cref="DevProject.SowId"/>),
/// and billing is recorded on the SOW.
/// </summary>
public static class SowConversion
{
    /// <summary>Only a signed SOW becomes a project.</summary>
    public static bool CanConvert(SowStatus status) => status == SowStatus.Approved;

    /// <summary>"953100 · Acme ASN": the SOW's number (if any) and project name.</summary>
    public static string Label(Sow s) => s.Number is { Length: > 0 } n ? $"{n} · {s.ProjectName}" : s.ProjectName;

    /// <summary>
    /// The names a SOW category usually goes by among development cost categories, best first. A name matches a
    /// category with that name, else one whose name contains it.
    /// </summary>
    private static string[] Candidates(SowCostCategory c) => c switch
    {
        SowCostCategory.LaborItPm => ["PM", "Project", "Management"],
        SowCostCategory.LaborWms => ["WMS", "DEV", "Development"],
        SowCostCategory.LaborTms => ["TMS", "DEV", "Development"],
        SowCostCategory.LaborEdi => ["EDI", "DEV", "Development"],
        SowCostCategory.LaborTesting => ["QA", "Test", "Testing"],
        SowCostCategory.LaborInfrastructure => ["Infrastructure", "INFRA", "DEV", "Development"],
        SowCostCategory.ItInfrastructure => ["Infrastructure", "INFRA", "IT"],
        SowCostCategory.Hardware => ["Hardware", "HW", "Equipment"],
        SowCostCategory.Software => ["Software", "License", "Licence", "SW"],
        SowCostCategory.Travel => ["Travel", "T&E", "Expenses"],
        _ => [],
    };

    /// <summary>
    /// The development cost category a SOW category's costs go to: the best match by name (see <see cref="Candidates"/>),
    /// else the first category. Null when there are no categories.
    /// </summary>
    public static int? GuessCategory(SowCostCategory c, IReadOnlyList<DevCostCategory> categories)
    {
        var ordered = categories.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToList();
        foreach (var name in Candidates(c))
        {
            if (ordered.FirstOrDefault(x => string.Equals(x.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact.Id;
            if (ordered.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) is { } partial) return partial.Id;
        }
        return ordered.FirstOrDefault()?.Id;
    }

    /// <summary>
    /// A new project for <paramref name="productId"/>, approved, filled in from the SOW. Each one-time cost line becomes
    /// a cost line: hours × rate when it counts hours, else its amount. Lines that cost nothing are skipped.
    /// </summary>
    public static DevProjectDraft ToDevProject(Sow sow, int productId, IReadOnlyList<DevCostCategory> categories)
    {
        var draft = DevProjectDraft.New(productId, DevStatus.Approved);
        draft.Name = Clip(sow.ProjectName.Trim(), PortfolioRules.MaxNameLength) ?? "";
        draft.Reference = Clip(sow.Number?.Trim(), DevRules.MaxReferenceLength);
        draft.Description = Clip(sow.Overview?.Trim(), PortfolioRules.MaxNotesLength);
        draft.CustomerId = sow.CustomerId;
        draft.SowId = sow.Id;
        draft.SowLabel = Label(sow);
        foreach (var l in sow.Lines.Where(l => l.Frequency == SowFrequency.OneTime && l.Amount != 0).OrderBy(l => l.SortOrder).ThenBy(l => l.Id))
        {
            var byHours = CountsHours(l);
            draft.Lines.Add(new DevCostLineDraft
            {
                CategoryId = GuessCategory(l.Category, categories) ?? 0,
                Hours = byHours ? l.Quantity : null,
                Rate = byHours ? l.Rate : null,
                Amount = byHours ? null : l.Amount,
                Note = Clip(NoteOf(l), DevRules.MaxNoteLength),
            });
        }
        return draft;
    }

    /// <summary>A labor line counted in hours (its unit is blank or "hour…").</summary>
    public static bool CountsHours(SowLine l) =>
        SowRules.IsLabor(l.Category) && (string.IsNullOrWhiteSpace(l.Unit) || l.Unit.Trim().StartsWith("hour", StringComparison.OrdinalIgnoreCase)) && l.Quantity > 0;

    /// <summary>What's left out of the project: the SOW's annual costs, for one year.</summary>
    public static decimal AnnualLeftOut(Sow sow) => sow.Totals.Annual;

    private static string? NoteOf(SowLine l)
    {
        var d = l.Description.Trim();
        // A fixed amount loses its quantity × rate, so keep it in the note ("3 trips × $1,200").
        if (!CountsHours(l) && l.Quantity != 1 && l.Quantity != 0)
            d = $"{d} ({SowRules.Plain(l.Quantity)} {l.Unit ?? "each"} × {l.Rate:#,0.##})".Trim();
        return d.Length == 0 ? null : d;
    }

    private static string? Clip(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
}
