using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;

namespace Roadmapper.Data.Portfolio;

/// <summary>A saved fit check with its answer as of now. <see cref="Changed"/>: the answer isn't the one it was saved with.</summary>
public sealed record FitCheckSummary(FitCheck Check, FitResult Result)
{
    public bool Changed => Check.Verdict is not null && (Check.RecommendedApplicationId != Result.Recommended?.Id || Check.Verdict != Result.Verdict);
}

public partial class PortfolioService
{
    /// <summary>A comparison's fit check settings (no standard and the default margin when never set).</summary>
    public async Task<ComparisonSettings> GetComparisonSettingsAsync(AppCategory category)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.ComparisonSettings.AsNoTracking().Include(c => c.StandardApplication).FirstOrDefaultAsync(c => c.Category == category)
            ?? new ComparisonSettings { Category = category };
    }

    /// <summary>Sets a comparison's standard application (null: none) and how much better another must fit to replace it.</summary>
    public async Task SetComparisonStandardAsync(AppCategory category, int? standardAppId, int margin)
    {
        if (FitRules.ValidateMargin(margin) is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        if (standardAppId is { } id && !await db.Applications.AnyAsync(a => a.Id == id)) throw NotFound("Application");
        var row = await db.ComparisonSettings.FirstOrDefaultAsync(c => c.Category == category)
            ?? db.ComparisonSettings.Add(new ComparisonSettings { Category = category }).Entity;
        (row.StandardApplicationId, row.SwitchMargin, row.UpdatedAt) = (standardAppId, margin, DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    /// <summary>A comparison's fit checks, newest first, each with its answer as of now.</summary>
    public async Task<List<FitCheckSummary>> GetFitChecksAsync(AppCategory category)
    {
        List<FitCheck> checks;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            checks = await db.FitChecks.AsNoTracking().Where(f => f.Category == category)
                .Include(f => f.Requirements).Include(f => f.TradingPartner).Include(f => f.ChosenApplication).Include(f => f.SiteProfile)
                .AsSplitQuery().ToListAsync();
        }
        if (checks.Count == 0) return [];
        var settings = await GetComparisonSettingsAsync(category);
        var matrices = new Dictionary<int, CapabilityMatrix>();
        var list = new List<FitCheckSummary>();
        foreach (var c in checks.OrderByDescending(c => c.UpdatedAt))
        {
            var key = c.SiteProfileId ?? 0;
            if (!matrices.TryGetValue(key, out var m)) matrices[key] = m = await GetCapabilityMatrixAsync(category, profileId: c.SiteProfileId);
            list.Add(new FitCheckSummary(c, FitCheckEngine.Evaluate(m, Needs(c), settings.StandardApplicationId, settings.SwitchMargin)));
        }
        return list;
    }

    public async Task<FitCheck?> GetFitCheckAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.FitChecks.AsNoTracking().Include(f => f.Requirements).Include(f => f.TradingPartner).Include(f => f.ChosenApplication)
            .AsSplitQuery().FirstOrDefaultAsync(f => f.Id == id);
    }

    private static Dictionary<int, FeatureImportance> Needs(FitCheck c) =>
        c.Requirements.Where(r => r.Importance != FeatureImportance.NotNeeded).ToDictionary(r => r.FeatureId, r => r.Importance);

    /// <summary>Works out a fit check's answer for a site profile (the comparison's default when null).</summary>
    public async Task<FitResult> EvaluateFitAsync(AppCategory category, IReadOnlyDictionary<int, FeatureImportance> needs, int? siteProfileId = null)
    {
        var settings = await GetComparisonSettingsAsync(category);
        var m = await GetCapabilityMatrixAsync(category, profileId: siteProfileId);
        return FitCheckEngine.Evaluate(m, needs, settings.StandardApplicationId, settings.SwitchMargin);
    }

    /// <summary>Creates or updates a fit check, with what it needs, and keeps the answer it gives now.</summary>
    public async Task<int> SaveFitCheckAsync(FitCheckDraft draft)
    {
        if (draft.Validate() is { } error) throw new InvalidOperationException(error);
        var result = await EvaluateFitAsync(draft.Category, draft.Needs, draft.SiteProfileId);
        await using var db = await dbFactory.CreateDbContextAsync();
        if (draft.TradingPartnerId is { } pid && !await db.TradingPartners.AnyAsync(p => p.Id == pid)) throw NotFound("Customer");
        if (draft.SiteProfileId is { } sid && !await db.SiteProfiles.AnyAsync(p => p.Id == sid && p.Category == draft.Category)) throw NotFound("Site profile");
        if (draft.ChosenApplicationId is { } cid && result.ScoreOf(cid) is null)
            throw new InvalidOperationException("The chosen application isn't in this comparison.");
        var features = (await db.CapabilityFeatures.Where(f => f.Category == draft.Category).Select(f => f.Id).ToListAsync()).ToHashSet();

        FitCheck check;
        if (draft.IsNew)
        {
            check = db.FitChecks.Add(new FitCheck { CreatedAt = DateTime.UtcNow }).Entity;
        }
        else
        {
            check = await db.FitChecks.Include(f => f.Requirements).FirstOrDefaultAsync(f => f.Id == draft.Id) ?? throw NotFound("Fit check");
            if (check.Category != draft.Category) throw new InvalidOperationException("A fit check can't move to another comparison.");
        }
        draft.ApplyTo(check);
        // A chosen application that is the recommended one isn't an override.
        if (check.ChosenApplicationId == result.Recommended?.Id) (check.ChosenApplicationId, check.OverrideReason) = (null, null);
        (check.RecommendedApplicationId, check.Verdict, check.UpdatedAt) = (result.Recommended?.Id, result.Verdict, DateTime.UtcNow);

        var wanted = draft.Needs.Where(n => n.Value != FeatureImportance.NotNeeded && features.Contains(n.Key)).ToDictionary(n => n.Key, n => n.Value);
        foreach (var r in check.Requirements.ToList())
        {
            if (!wanted.TryGetValue(r.FeatureId, out var imp)) check.Requirements.Remove(r);
            else r.Importance = imp;
        }
        foreach (var (fid, imp) in wanted.Where(w => check.Requirements.All(r => r.FeatureId != w.Key)))
            check.Requirements.Add(new FitRequirement { FeatureId = fid, Importance = imp });
        await db.SaveChangesAsync();
        return check.Id;
    }

    public async Task DeleteFitCheckAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.FitChecks.Where(f => f.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>Starts a new fit check from another: same needs and site profile, no customer or override.</summary>
    public async Task<int> CopyFitCheckAsync(int id)
    {
        var from = await GetFitCheckAsync(id) ?? throw NotFound("Fit check");
        var draft = FitCheckDraft.From(from);
        draft.Id = 0;
        draft.TradingPartnerId = null;
        (draft.ChosenApplicationId, draft.OverrideReason) = (null, null);
        draft.Name = $"Copy of {from.Name}";
        if (draft.Name.Length > PortfolioRules.MaxNameLength) draft.Name = draft.Name[..PortfolioRules.MaxNameLength];
        return await SaveFitCheckAsync(draft);
    }

    /// <summary>
    /// Records a fit check's outcome in the decision log: the application used (the chosen one, else the recommended
    /// one), why, and the others with what kept them out. Linked to that application and the customer.
    /// </summary>
    public async Task<int> RecordFitDecisionAsync(int id)
    {
        var check = await GetFitCheckAsync(id) ?? throw NotFound("Fit check");
        var result = await EvaluateFitAsync(check.Category, Needs(check), check.SiteProfileId);
        var usedId = check.ChosenApplicationId ?? result.Recommended?.Id
            ?? throw new InvalidOperationException("There's no answer to record yet: no application meets every must-have. Choose one first.");
        var used = result.ScoreOf(usedId) ?? throw new InvalidOperationException("The chosen application isn't in this comparison any more.");
        var category = PortfolioText.Label(check.Category);
        var needs = check.Requirements.Where(r => r.Importance != FeatureImportance.NotNeeded).ToList();
        var featureNames = (await GetCapabilityMatrixAsync(check.Category)).Features.ToDictionary(f => f.Id, f => f.Name);

        string Needed(FeatureImportance i) => string.Join(", ", needs.Where(r => r.Importance == i).Select(r => featureNames.GetValueOrDefault(r.FeatureId)).Where(n => n is not null));
        var context = new List<string> { $"Fit check “{check.Name}” on the {category} comparison." };
        foreach (var i in new[] { FeatureImportance.MustHave, FeatureImportance.Important, FeatureImportance.NiceToHave })
            if (Needed(i) is { Length: > 0 } list) context.Add($"{FitRules.Label(i)}: {list}.");

        var text = check.ChosenApplicationId is null
            ? $"Use {used.App.Name} (fit score {used.Rounded}). {string.Join(" ", result.Reasons)}"
            : $"Use {used.App.Name} (fit score {used.Rounded}), not the recommended {result.Recommended?.Name ?? "application"}: {check.OverrideReason}";

        var draft = new DecisionDraft
        {
            Title = $"{category} for {check.TradingPartner?.Name ?? check.Name}",
            DecidedOn = Today,
            Context = string.Join("\n", context),
            DecisionText = text,
            Alternatives = result.Ranking.Where(r => r.App.Id != usedId).Select(r => new AlternativeDraft
            {
                Option = r.App.Name,
                Pros = $"Fit score {r.Rounded}." + (r.Cost.IsComplete ? $" {PortfolioMoney(r.Cost.Monthly)} a month." : ""),
                WhyRejected = r.Qualifies ? $"Fit score {r.Rounded} against {used.Rounded}." : $"Misses must-haves: {string.Join(", ", r.Misses)}.",
            }).ToList(),
        };
        var decisionId = await SaveDecisionAsync(draft, new DecisionTarget(DecisionTargetKind.Application, usedId));
        if (check.TradingPartnerId is { } pid) await LinkDecisionAsync(decisionId, new DecisionTarget(DecisionTargetKind.TradingPartner, pid));
        return decisionId;
    }

    private static string PortfolioMoney(decimal v) => v.ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
}
