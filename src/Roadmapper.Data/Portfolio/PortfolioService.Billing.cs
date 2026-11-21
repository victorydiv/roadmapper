using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;

namespace Roadmapper.Data.Portfolio;

/// <summary>A SOW's budget by category and its billing entries (most recent first).</summary>
public sealed record BillingSheet(BillingTarget Target, string Title, IReadOnlyList<BillingCategory> Categories, List<SowBillingEntry> Entries)
{
    public SowSpend Spend(int warnPercent) => SowBillingRules.Spend(Categories, Entries, warnPercent);
}

/// <summary>
/// One SOW in the list of every SOW: written here (<see cref="Status"/> set) or uploaded to a development project
/// (<see cref="DevStatus"/> set, with its <see cref="Document"/>). For an uploaded SOW, <see cref="Number"/> is the
/// project's reference and <see cref="OneTime"/> its cost breakdown's total.
/// </summary>
public sealed record SowRegisterRow(BillingTarget Target, string? Number, string Project, int? CustomerId, string? CustomerName, string? Site,
    int? ProductId, string? ProductName, SowStatus? Status, DevStatus? DevStatus, bool Expired, decimal OneTime, decimal Annual,
    DateOnly Date, DateOnly? ExpiresOn, SowSpend Spend, PortfolioDocument? Document, int? ProjectId = null)
{
    /// <summary>A written SOW that's been turned into a development project (<see cref="ProjectId"/>, in <see cref="ProductId"/>).</summary>
    public bool HasProject => !IsUploaded && ProjectId is not null;
    public bool IsUploaded => Target.Kind == BillingKind.DevProject;
    /// <summary>Not agreed yet: a draft or sent SOW, or a project that's only requested or quoted.</summary>
    public bool IsOpen => Status is SowStatus.Draft or SowStatus.Sent || DevStatus is { } d && DevRules.IsProposed(d);
    /// <summary>Agreed: a signed SOW, or a project that's approved or further along (not cancelled).</summary>
    public bool IsSigned => Status == SowStatus.Approved || DevStatus is { } d && !DevRules.IsProposed(d) && d != Core.Portfolio.DevStatus.Cancelled;
}

public partial class PortfolioService
{
    // ---- SOW billing ----

    /// <summary>A SOW's billing entries, most recent first.</summary>
    public async Task<List<SowBillingEntry>> GetSowBillingAsync(int sowId) =>
        (await GetBillingAsync(BillingTarget.OfSow(sowId)))?.Entries ?? [];

    /// <summary>
    /// What a written SOW or a development project's SOW budgets, by category, and its billing entries (most recent
    /// first). Null when it no longer exists.
    /// </summary>
    public async Task<BillingSheet?> GetBillingAsync(BillingTarget target)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        IReadOnlyList<BillingCategory> budget;
        string title;
        if (target.Kind == BillingKind.Sow)
        {
            if (await db.Sows.AsNoTracking().Include(s => s.Lines).FirstOrDefaultAsync(s => s.Id == target.Id) is not { } sow) return null;
            (budget, title) = (SowBillingRules.Budget(sow), sow.ProjectName);
        }
        else
        {
            if (await db.DevProjects.AsNoTracking().Include(p => p.CostLines).FirstOrDefaultAsync(p => p.Id == target.Id) is not { } project) return null;
            var categories = await db.DevCostCategories.AsNoTracking().ToListAsync();
            (budget, title) = (SowBillingRules.Budget(project, categories), project.Name);
        }
        var q = db.SowBilling.AsNoTracking().Include(b => b.DevCategory).AsQueryable();
        q = target.Kind == BillingKind.Sow ? q.Where(b => b.SowId == target.Id) : q.Where(b => b.DevProjectId == target.Id);
        var entries = (await q.ToListAsync()).OrderByDescending(b => b.BilledOn).ThenByDescending(b => b.Id).ToList();
        return new BillingSheet(target, title, budget, entries);
    }

    /// <summary>Adds or updates a billing entry on a written SOW or a development project. Returns its id.</summary>
    public async Task<int> SaveSowBillingAsync(SowBillingDraft draft)
    {
        if (draft.Validate() is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var target = draft.Target;
        if (target.Kind == BillingKind.Sow)
        {
            if (!await db.Sows.AnyAsync(s => s.Id == target.Id)) throw NotFound("SOW");
        }
        else
        {
            if (!await db.DevProjects.AnyAsync(p => p.Id == target.Id)) throw NotFound("Development project");
            var categoryId = SowBillingRules.ParseDevKey(draft.CategoryKey);
            if (!await db.DevCostCategories.AnyAsync(c => c.Id == categoryId)) throw NotFound("Cost category");
        }
        SowBillingEntry entry;
        if (draft.IsNew) entry = db.SowBilling.Add(new SowBillingEntry()).Entity;
        else
        {
            entry = await db.SowBilling.FirstOrDefaultAsync(b => b.Id == draft.Id) ?? throw NotFound("Billing entry");
            if (entry.Target != target) throw NotFound("Billing entry");
        }
        draft.ApplyTo(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }

    public async Task DeleteSowBillingAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.SowBilling.Where(b => b.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>
    /// Every SOW in one list: those written here (with the project each was turned into, if any), and those uploaded to
    /// development projects (a project with a SOW document, or with billing, that wasn't created from a SOW written
    /// here), each with its budget against its billing. Most recent first.
    /// </summary>
    public async Task<List<SowRegisterRow>> GetSowRegisterAsync(int? customerId = null)
    {
        var warn = (await GetSowSettingsAsync()).BudgetWarnPercent;
        var today = Today;
        await using var db = await dbFactory.CreateDbContextAsync();
        var linked = (await db.DevProjects.AsNoTracking().Include(p => p.Product).Where(p => p.SowId != null).ToListAsync())
            .ToDictionary(p => p.SowId!.Value);
        var rows = (await GetSowsAsync(customerId)).Select(s =>
        {
            var p = linked.GetValueOrDefault(s.Id);
            return new SowRegisterRow(
                BillingTarget.OfSow(s.Id), s.Number, s.ProjectName, s.CustomerId, s.CustomerName, s.Site, p?.ProductId, p?.Product?.Name,
                s.Status, null, SowRules.IsExpired(s, today), s.Totals.OneTime, s.Totals.Annual, s.PreparedOn, s.ExpiresOn,
                SowBillingRules.Spend(s, s.Billing, warn), null, p?.Id);
        }).ToList();

        var docs = (await db.Documents.AsNoTracking().Where(d => d.DevProjectId != null && d.Category == DocumentCategory.Sow).ToListAsync())
            .GroupBy(d => d.DevProjectId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.DocumentDate ?? DateOnly.FromDateTime(d.CreatedAt)).ThenByDescending(d => d.Id).First());
        var q = db.DevProjects.AsNoTracking().Include(p => p.CostLines).Include(p => p.Billing).ThenInclude(b => b.DevCategory)
            .Include(p => p.Customer).Include(p => p.Product).AsSplitQuery()
            .Where(p => p.Billing.Any() || p.SowId == null && db.Documents.Any(d => d.DevProjectId == p.Id && d.Category == DocumentCategory.Sow));
        if (customerId is { } cid) q = q.Where(p => p.CustomerId == cid);
        var categories = await db.DevCostCategories.AsNoTracking().ToListAsync();
        foreach (var p in await q.ToListAsync())
        {
            var doc = docs.GetValueOrDefault(p.Id);
            rows.Add(new SowRegisterRow(BillingTarget.OfDevProject(p.Id), p.Reference, p.Name, p.CustomerId, p.Customer?.Name, null,
                p.ProductId, p.Product?.Name, null, p.Status, false, p.TotalCost, 0,
                doc?.DocumentDate ?? DateOnly.FromDateTime(doc?.CreatedAt ?? p.CreatedAt), null,
                SowBillingRules.Spend(p, categories, p.Billing, warn), doc));
        }
        return rows.OrderByDescending(r => r.Date).ThenBy(r => r.Project, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---- User licenses ----

    /// <summary>Every application's allowed users against its latest user audit.</summary>
    public async Task<List<LicenseUsage>> GetLicenseUsageAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var apps = await db.Applications.AsNoTracking().Include(a => a.Vendor).ToListAsync();
        var audits = (await db.UserAudits.AsNoTracking().ToListAsync()).ToLookup(a => a.ApplicationId);
        return apps.Select(a => LicenseRules.Usage(a, audits[a.Id])).OrderBy(u => u.App.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>An application's user audits, most recent first.</summary>
    public async Task<List<UserAudit>> GetUserAuditsAsync(int applicationId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await db.UserAudits.AsNoTracking().Where(a => a.ApplicationId == applicationId).ToListAsync())
            .OrderByDescending(a => a.AuditedOn).ThenByDescending(a => a.Id).ToList();
    }

    /// <summary>
    /// Records user counts (one per application), each with the application's current limit. Applications that no longer
    /// exist are skipped. Returns how many were recorded.
    /// </summary>
    public async Task<int> RecordUserAuditsAsync(IEnumerable<UserAuditDraft> drafts)
    {
        var list = drafts.ToList();
        foreach (var d in list)
            if (d.Validate() is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var ids = list.Select(d => d.ApplicationId).ToList();
        var limits = await db.Applications.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.MaxUsers);
        var count = 0;
        foreach (var d in list.Where(d => limits.ContainsKey(d.ApplicationId)))
        {
            db.UserAudits.Add(new UserAudit
            {
                ApplicationId = d.ApplicationId, AuditedOn = d.AuditedOn, UserCount = d.UserCount!.Value, MaxUsers = limits[d.ApplicationId],
                Note = string.IsNullOrWhiteSpace(d.Note) ? null : d.Note.Trim(),
            });
            count++;
        }
        await db.SaveChangesAsync();
        return count;
    }

    public async Task DeleteUserAuditAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.UserAudits.Where(a => a.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>Sets how many users an application's license allows (null: no limit). The change shows in its history.</summary>
    public async Task SetMaxUsersAsync(int applicationId, int? maxUsers)
    {
        if (maxUsers is < 0 or > LicenseRules.MaxUsersLimit) throw new InvalidOperationException("Max users must be between 0 and 10,000,000.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var app = await db.Applications.FirstOrDefaultAsync(a => a.Id == applicationId) ?? throw NotFound("Application");
        if (app.MaxUsers == maxUsers) return;
        app.MaxUsers = maxUsers;
        app.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }
}
