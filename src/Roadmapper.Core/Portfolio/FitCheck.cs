using System.Globalization;

namespace Roadmapper.Core.Portfolio;

/// <summary>
/// A comparison's settings for fit checks: its standard application (e.g. OpenDock for YMS), which a fit check
/// recommends unless another application is clearly better, and how much better (<see cref="SwitchMargin"/> points of
/// fit score) another has to be.
/// </summary>
public class ComparisonSettings
{
    public AppCategory Category { get; set; }
    public int? StandardApplicationId { get; set; }
    public Application? StandardApplication { get; set; }
    public int SwitchMargin { get; set; } = FitRules.DefaultMargin;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// A saved "which application fits this site?" question: how much the site needs each feature of a comparison. The
/// answer is worked out from the comparison's ratings each time (<see cref="FitCheckEngine.Evaluate"/>); the one given
/// when it was saved is kept in <see cref="RecommendedApplicationId"/>/<see cref="Verdict"/>, to show when it has changed.
/// </summary>
public class FitCheck
{
    public int Id { get; set; }
    public AppCategory Category { get; set; }
    public string Name { get; set; } = "";
    public int? TradingPartnerId { get; set; }
    public TradingPartner? TradingPartner { get; set; }
    /// <summary>The site profile costs are worked out for (the comparison's default when not set).</summary>
    public int? SiteProfileId { get; set; }
    public SiteProfile? SiteProfile { get; set; }
    public string? Notes { get; set; }
    public int? RecommendedApplicationId { get; set; }
    public FitVerdict? Verdict { get; set; }
    /// <summary>The application chosen in the end, when it isn't the recommended one; <see cref="OverrideReason"/> says why.</summary>
    public int? ChosenApplicationId { get; set; }
    public Application? ChosenApplication { get; set; }
    public string? OverrideReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<FitRequirement> Requirements { get; set; } = new();
}

/// <summary>How much a fit check's site needs one feature. Features without a row aren't needed.</summary>
public class FitRequirement
{
    public int FitCheckId { get; set; }
    public FitCheck? FitCheck { get; set; }
    public int FeatureId { get; set; }
    public CapabilityFeature? Feature { get; set; }
    public FeatureImportance Importance { get; set; }
}

public class FitCheckDraft
{
    public int Id { get; set; }
    public AppCategory Category { get; set; }
    public string Name { get; set; } = "";
    public int? TradingPartnerId { get; set; }
    public int? SiteProfileId { get; set; }
    public string? Notes { get; set; }
    public int? ChosenApplicationId { get; set; }
    public string? OverrideReason { get; set; }
    /// <summary>Importance by feature id; Not needed may be left out.</summary>
    public Dictionary<int, FeatureImportance> Needs { get; set; } = new();

    public bool IsNew => Id == 0;

    public FeatureImportance Need(int featureId) => Needs.GetValueOrDefault(featureId);

    public static FitCheckDraft New(AppCategory category) => new() { Category = category };

    public static FitCheckDraft From(FitCheck f) => new()
    {
        Id = f.Id, Category = f.Category, Name = f.Name, TradingPartnerId = f.TradingPartnerId, SiteProfileId = f.SiteProfileId, Notes = f.Notes,
        ChosenApplicationId = f.ChosenApplicationId, OverrideReason = f.OverrideReason,
        Needs = f.Requirements.Where(r => r.Importance != FeatureImportance.NotNeeded).ToDictionary(r => r.FeatureId, r => r.Importance),
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Give the fit check a name, e.g. the customer and site.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (Notes?.Trim().Length > PortfolioRules.MaxNotesLength) return $"Notes can be at most {PortfolioRules.MaxNotesLength} characters.";
        if (OverrideReason?.Trim().Length > CapabilityRules.MaxNoteLength) return $"The reason can be at most {CapabilityRules.MaxNoteLength} characters.";
        if (ChosenApplicationId is not null && string.IsNullOrWhiteSpace(OverrideReason)) return "Say why a different application was chosen.";
        return null;
    }

    public void ApplyTo(FitCheck f)
    {
        f.Category = Category;
        f.Name = Name.Trim();
        f.TradingPartnerId = TradingPartnerId;
        f.SiteProfileId = SiteProfileId;
        f.Notes = DraftText.Clean(Notes);
        f.ChosenApplicationId = ChosenApplicationId;
        f.OverrideReason = ChosenApplicationId is null ? null : DraftText.Clean(OverrideReason);
    }
}

/// <summary>Weights and limits for fit checks.</summary>
public static class FitRules
{
    /// <summary>How many points of fit score another application must beat the standard by to be recommended instead.</summary>
    public const int DefaultMargin = 10;
    public const int MaxMargin = 50;
    /// <summary>Applications this close to the top score count as tied; the cheaper one is recommended.</summary>
    public const double TieBand = 3;

    public static int Weight(FeatureImportance i) => i switch
    {
        FeatureImportance.MustHave or FeatureImportance.Important => 3,
        FeatureImportance.NiceToHave => 1,
        _ => 0,
    };

    public static double Points(FeatureAvailability? a) => a switch
    {
        FeatureAvailability.Yes => 1,
        FeatureAvailability.Partial => 0.5,
        _ => 0,
    };

    public static string Label(FeatureImportance i) => i switch
    {
        FeatureImportance.MustHave => "Must have",
        FeatureImportance.Important => "Important",
        FeatureImportance.NiceToHave => "Nice to have",
        _ => "Not needed",
    };

    public static string? ValidateMargin(int margin) =>
        margin is < 0 or > MaxMargin ? $"The margin must be between 0 and {MaxMargin} points." : null;
}

/// <summary>Why an application fails a must-have.</summary>
public sealed record FitMiss(CapabilityFeature Feature, FeatureAvailability? Rating)
{
    public string Reason => Rating switch
    {
        FeatureAvailability.Partial => "only partial",
        FeatureAvailability.No => "doesn't have it",
        _ => "not rated",
    };

    public override string ToString() => $"{Feature.Name} ({Reason})";
}

/// <summary>
/// How one application fits: its <see cref="Score"/> (0–100: weighted points over the most possible), the must-haves
/// it misses (<see cref="Qualifies"/> when none), the needed features it isn't rated on, and its cost.
/// </summary>
public sealed record FitScore(MatrixApp App, double Score, int MustHaves, IReadOnlyList<FitMiss> Misses, int NotRated, int StrengthPoints,
    CostEstimate Cost, bool IsStandard)
{
    public bool Qualifies => Misses.Count == 0;
    public int MustHavesMet => MustHaves - Misses.Count;
    public int Rounded => (int)Math.Round(Score, MidpointRounding.AwayFromZero);
}

/// <summary>A fit check's answer: what to use, why, and how every application did.</summary>
public sealed record FitResult(FitVerdict Verdict, MatrixApp? Recommended, IReadOnlyList<string> Reasons, IReadOnlyList<FitScore> Ranking,
    IReadOnlyList<string> Warnings, int Needed, MatrixApp? Standard)
{
    public FitScore? ScoreOf(int appId) => Ranking.FirstOrDefault(r => r.App.Id == appId);

    /// <summary>The answer in a few words, e.g. "Use OpenDock (the standard)".</summary>
    public string Headline => Verdict switch
    {
        FitVerdict.UseStandard => $"Use {Recommended!.Name}, the standard",
        FitVerdict.Switch => $"Use {Recommended!.Name} instead of {Standard?.Name}",
        FitVerdict.BestFit => $"Use {Recommended!.Name}",
        FitVerdict.NoneQualify => "No application meets every must-have",
        _ => "Mark the features this site needs",
    };
}

/// <summary>Works out a fit check's answer from a comparison's ratings.</summary>
public static class FitCheckEngine
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Scores every application in <paramref name="m"/> on the features <paramref name="needs"/> marks as needed and
    /// recommends one:
    /// <list type="bullet">
    /// <item>an application must have every must-have fully (Yes) to qualify;</item>
    /// <item>the standard is recommended when it qualifies, unless another qualifying application scores at least
    /// <paramref name="margin"/> points more;</item>
    /// <item>otherwise the best-scoring qualifying application, with applications within <see cref="FitRules.TieBand"/>
    /// points of it counted as tied and the cheaper (fully costed) one preferred.</item>
    /// </list>
    /// </summary>
    public static FitResult Evaluate(CapabilityMatrix m, IReadOnlyDictionary<int, FeatureImportance> needs, int? standardAppId, int margin = FitRules.DefaultMargin)
    {
        var needed = m.Features.Select(f => (Feature: f, Importance: needs.GetValueOrDefault(f.Id)))
            .Where(x => x.Importance != FeatureImportance.NotNeeded).ToList();
        var standard = m.Apps.FirstOrDefault(a => a.Id == standardAppId);
        var max = needed.Sum(x => FitRules.Weight(x.Importance));

        FitScore Score(MatrixApp app)
        {
            double points = 0;
            int strength = 0, notRated = 0;
            var misses = new List<FitMiss>();
            foreach (var (f, imp) in needed)
            {
                var cell = m.Cell(f.Id, app.Id);
                var w = FitRules.Weight(imp);
                points += w * FitRules.Points(cell?.Availability);
                strength += w * (int)(cell?.Strength ?? FeatureStrength.None);
                if (cell?.Availability is null) notRated++;
                if (imp == FeatureImportance.MustHave && cell?.Availability != FeatureAvailability.Yes) misses.Add(new FitMiss(f, cell?.Availability));
            }
            return new FitScore(app, max == 0 ? 0 : 100.0 * points / max, needed.Count(x => x.Importance == FeatureImportance.MustHave), misses,
                notRated, strength, m.Cost(app.Id), app.Id == standard?.Id);
        }

        var ranking = m.Apps.Select(Score)
            .OrderByDescending(s => s.Qualifies)
            .ThenByDescending(s => s.Score)
            .ThenByDescending(s => s.StrengthPoints)
            .ThenBy(s => s.Misses.Count)
            .ThenBy(s => s.Cost.IsComplete ? s.Cost.Monthly : decimal.MaxValue)
            .ThenByDescending(s => s.IsStandard)
            // Already in use beats being evaluated, which beats on the way out.
            .ThenBy(s => s.App.Application.Status switch { LifecycleStatus.Active => 0, LifecycleStatus.Evaluating => 1, _ => 2 })
            .ThenBy(s => s.App.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var warnings = ranking.Where(s => s.NotRated > 0)
            .Select(s => $"{s.App.Name} isn't rated on {s.NotRated} of the {needed.Count} needed feature{(needed.Count == 1 ? "" : "s")}, which count as missing.")
            .ToList();

        if (needed.Count == 0)
            return new FitResult(FitVerdict.NothingSelected, null,
                [standard is null ? "Mark each feature Must have, Important or Nice to have." : $"Until features are marked, the answer is the standard, {standard.Name}."],
                ranking, [], 0, standard);

        var qualified = ranking.Where(s => s.Qualifies).ToList();
        var reasons = new List<string>();

        if (qualified.Count == 0)
        {
            var closest = ranking.OrderBy(s => s.Misses.Count).ThenByDescending(s => s.Score).First();
            reasons.Add($"Closest: {closest.App.Name}, missing {closest.Misses.Count} of {closest.MustHaves} must-haves: {string.Join(", ", closest.Misses.Take(4))}.");
            reasons.Add("Relax a must-have to Important, or check the ratings on the comparison matrix.");
            return new FitResult(FitVerdict.NoneQualify, null, reasons, ranking, warnings, needed.Count, standard);
        }

        var std = ranking.FirstOrDefault(s => s.IsStandard);
        if (std is { Qualifies: true })
        {
            var others = qualified.Where(s => !s.IsStandard).ToList();
            var challenger = others.Count == 0 ? null : PickWithTies(others, out _);
            if (challenger is null || challenger.Score - std.Score < margin)
            {
                reasons.Add(MeetsAll(std));
                reasons.Add($"Fit score {std.Rounded} of 100.");
                if (challenger is not null && challenger.Score > std.Score)
                    reasons.Add($"{challenger.App.Name} scores {challenger.Rounded}: {challenger.Rounded - std.Rounded} more, short of the {margin} points it takes to move off the standard.");
                else if (challenger is not null && challenger.Rounded == std.Rounded)
                    reasons.Add($"{AlsoFull(others, std.Score)} as well, but the standard comes first.");
                else if (challenger is not null)
                    reasons.Add($"Next best: {challenger.App.Name} at {challenger.Rounded}.");
                return new FitResult(FitVerdict.UseStandard, std.App, reasons, ranking, warnings, needed.Count, standard);
            }
            reasons.Add($"{challenger.App.Name} scores {challenger.Rounded} against {std.App.Name}'s {std.Rounded}, at least the {margin} points it takes to move off the standard.");
            reasons.AddRange(Better(challenger, std, needed, m));
            return new FitResult(FitVerdict.Switch, challenger.App, reasons, ranking, warnings, needed.Count, standard);
        }

        var best = PickWithTies(qualified, out var tieNote);
        if (std is not null)
        {
            reasons.Add($"{std.App.Name} (the standard) misses {(std.Misses.Count == 1 ? "a must-have" : $"{std.Misses.Count} must-haves")}: {string.Join(", ", std.Misses.Take(4))}.");
            reasons.Add($"{MeetsAll(best)}, fit score {best.Rounded}.");
            if (tieNote is not null) reasons.Add(tieNote);
            else if (Tied(qualified, best) is { Count: > 0 } tiedWith) reasons.Add(TieText(best, tiedWith));
            reasons.AddRange(Better(best, std, needed, m).Take(2));
            return new FitResult(FitVerdict.Switch, best.App, reasons, ranking, warnings, needed.Count, standard);
        }

        reasons.Add($"{MeetsAll(best)}, fit score {best.Rounded}.");
        if (tieNote is not null) reasons.Add(tieNote);
        else if (Tied(qualified, best) is { Count: > 0 } tiedWith) reasons.Add(TieText(best, tiedWith));
        else if (qualified.Count > 1) reasons.Add($"Next best: {qualified.First(q => q != best).App.Name} at {qualified.First(q => q != best).Rounded}.");
        if (standardAppId is null) reasons.Add("No standard is set for this comparison, so the best fit wins.");
        return new FitResult(FitVerdict.BestFit, best.App, reasons, ranking, warnings, needed.Count, standard);
    }

    /// <summary>The other qualifying applications that score the same as <paramref name="best"/>.</summary>
    private static List<FitScore> Tied(List<FitScore> qualified, FitScore best) =>
        qualified.Where(q => q != best && q.Rounded == best.Rounded).ToList();

    private static string TieText(FitScore best, List<FitScore> tied)
    {
        var who = $"{Names(tied)} {(tied.Count == 1 ? "fits" : "fit")} as well";
        if (tied.All(t => t.StrengthPoints < best.StrengthPoints)) return $"{who}; {best.App.Name} has the stronger ratings.";
        if (best.App.Application.Status == LifecycleStatus.Active && tied.All(t => t.App.Application.Status != LifecycleStatus.Active))
            return $"{who}; {best.App.Name} is already in use (Active), the others aren't.";
        return $"{who}. Add pricing or strength ratings to separate them.";
    }

    private static string AlsoFull(List<FitScore> others, double score) =>
        $"{Names(others.Where(o => Math.Abs(o.Score - score) < 0.5).ToList())} {(others.Count(o => Math.Abs(o.Score - score) < 0.5) == 1 ? "fits" : "fit")}";

    private static string Names(List<FitScore> list) => list.Count switch
    {
        1 => list[0].App.Name,
        <= 3 => string.Join(", ", list.Take(list.Count - 1).Select(t => t.App.Name)) + " and " + list[^1].App.Name,
        _ => $"{string.Join(", ", list.Take(2).Select(t => t.App.Name))} and {list.Count - 2} others",
    };

    private static string MeetsAll(FitScore s) => s.MustHaves == 0
        ? $"{s.App.Name} qualifies (no must-haves marked)"
        : $"{s.App.Name} meets all {s.MustHaves} must-have{(s.MustHaves == 1 ? "" : "s")}";

    /// <summary>The top of <paramref name="candidates"/> (already ranked), or the cheapest among those within the tie band of it.</summary>
    private static FitScore PickWithTies(List<FitScore> candidates, out string? note)
    {
        note = null;
        var top = candidates[0];
        var tied = candidates.Where(c => top.Score - c.Score <= FitRules.TieBand).ToList();
        if (tied.Count < 2 || tied.Any(t => !t.Cost.IsComplete)) return top;
        var cheapest = tied.OrderBy(t => t.Cost.Monthly).ThenByDescending(t => t.Score).First();
        // The one it beat on cost: the best-scoring of the others in the band.
        var rival = tied.Where(t => t != cheapest).OrderByDescending(t => t.Score).First();
        if (rival.Cost.Monthly == cheapest.Cost.Monthly) return cheapest;
        note = $"{cheapest.App.Name} and {rival.App.Name} fit about as well ({cheapest.Rounded} vs {rival.Rounded}); {cheapest.App.Name} costs less: " +
               $"{cheapest.Cost.Monthly.ToString("C0", Us)} vs {rival.Cost.Monthly.ToString("C0", Us)} a month.";
        return cheapest;
    }

    /// <summary>The needed features where <paramref name="winner"/> does better than <paramref name="other"/>, most important first.</summary>
    private static IEnumerable<string> Better(FitScore winner, FitScore other, List<(CapabilityFeature Feature, FeatureImportance Importance)> needed, CapabilityMatrix m) =>
        needed.OrderByDescending(x => x.Importance).ThenBy(x => x.Feature.SortOrder)
            .Select(x => (x.Feature, x.Importance, Win: m.Cell(x.Feature.Id, winner.App.Id)?.Availability, Lose: m.Cell(x.Feature.Id, other.App.Id)?.Availability))
            .Where(x => FitRules.Points(x.Win) > FitRules.Points(x.Lose))
            .Take(3)
            .Select(x => $"{x.Feature.Name}: {Text(x.Win)} vs {Text(x.Lose)} for {other.App.Name} ({FitRules.Label(x.Importance)}).");

    private static string Text(FeatureAvailability? a) => a is { } v ? PortfolioText.Label(v) : "not rated";
}
