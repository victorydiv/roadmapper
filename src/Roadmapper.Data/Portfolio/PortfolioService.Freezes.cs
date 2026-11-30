using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;

namespace Roadmapper.Data.Portfolio;

public partial class PortfolioService
{
    // ---- Freeze periods ----

    /// <summary>Every freeze period with its applications, by start.</summary>
    public async Task<List<FreezePeriod>> GetFreezePeriodsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await db.FreezePeriods.AsNoTracking().Include(f => f.Applications).ThenInclude(a => a.Application).AsSplitQuery().ToListAsync())
            .OrderBy(f => f.StartsOn).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The freeze periods that apply to an application: the global ones and those naming it.</summary>
    public async Task<List<FreezePeriod>> GetFreezePeriodsForAsync(int applicationId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await db.FreezePeriods.AsNoTracking().Include(f => f.Applications)
                .Where(f => f.IsGlobal || f.Applications.Any(a => a.ApplicationId == applicationId)).ToListAsync())
            .OrderBy(f => f.StartsOn).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every application's maintenance, to check against freezes.</summary>
    public async Task<List<MaintenanceEvent>> GetAllMaintenanceAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.MaintenanceEvents.AsNoTracking().Include(m => m.Application).ToListAsync();
    }

    /// <summary>Adds or updates a freeze period. A global one keeps no application list. Returns its id.</summary>
    public async Task<int> SaveFreezePeriodAsync(FreezeDraft draft)
    {
        if (draft.Validate() is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var appIds = draft.IsGlobal ? [] : draft.ApplicationIds.ToHashSet();
        if (appIds.Count > 0 && await db.Applications.CountAsync(a => appIds.Contains(a.Id)) != appIds.Count) throw NotFound("Application");
        FreezePeriod row;
        if (draft.IsNew) row = db.FreezePeriods.Add(new FreezePeriod()).Entity;
        else row = await db.FreezePeriods.Include(f => f.Applications).FirstOrDefaultAsync(f => f.Id == draft.Id) ?? throw NotFound("Freeze period");
        draft.ApplyTo(row);
        row.Applications.RemoveAll(a => !appIds.Contains(a.ApplicationId));
        foreach (var id in appIds.Where(id => row.Applications.All(a => a.ApplicationId != id)))
            row.Applications.Add(new FreezePeriodApplication { ApplicationId = id });
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return row.Id;
    }

    public async Task DeleteFreezePeriodAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.FreezePeriods.Where(f => f.Id == id).ExecuteDeleteAsync();
    }
}
