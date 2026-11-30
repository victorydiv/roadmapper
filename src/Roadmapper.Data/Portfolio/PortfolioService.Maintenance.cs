using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;

namespace Roadmapper.Data.Portfolio;

public partial class PortfolioService
{
    // ---- Planned maintenance ----

    /// <summary>An application's maintenance events (each a single event or a repeating series), by start.</summary>
    public async Task<List<MaintenanceEvent>> GetMaintenanceAsync(int applicationId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await db.MaintenanceEvents.AsNoTracking().Where(m => m.ApplicationId == applicationId).ToListAsync())
            .OrderBy(m => m.StartsAt).ThenBy(m => m.Id).ToList();
    }

    /// <summary>Adds or updates a maintenance event. Returns its id.</summary>
    public async Task<int> SaveMaintenanceAsync(MaintenanceDraft draft)
    {
        if (draft.Validate() is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await db.Applications.AnyAsync(a => a.Id == draft.ApplicationId)) throw NotFound("Application");
        MaintenanceEvent row;
        if (draft.IsNew) row = db.MaintenanceEvents.Add(new MaintenanceEvent()).Entity;
        else
        {
            row = await db.MaintenanceEvents.FirstOrDefaultAsync(m => m.Id == draft.Id) ?? throw NotFound("Maintenance event");
            if (row.ApplicationId != draft.ApplicationId) throw NotFound("Maintenance event");
        }
        draft.ApplyTo(row);
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return row.Id;
    }

    /// <summary>Deletes a maintenance event, with every occurrence of its series.</summary>
    public async Task DeleteMaintenanceAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.MaintenanceEvents.Where(m => m.Id == id).ExecuteDeleteAsync();
    }
}
