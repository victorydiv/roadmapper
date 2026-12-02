using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core;
using Roadmapper.Core.Exchange;
using Roadmapper.Core.Portfolio;
using Roadmapper.Data;
using Roadmapper.Data.Portfolio;

namespace Roadmapper.Tests;

public class FreezeRulesTests
{
    private static FreezePeriod Peak() => new() { Name = "Peak season", StartsOn = new DateOnly(2026, 11, 16), EndsOn = new DateOnly(2027, 1, 4), IsGlobal = true };

    [Fact]
    public void A_freeze_covers_whole_days_from_its_first_to_its_last()
    {
        var f = Peak();
        Assert.Equal(50, f.Days);
        Assert.Equal(FreezeState.Upcoming, FreezeRules.State(f, new DateOnly(2026, 11, 15)));
        Assert.Equal(FreezeState.Active, FreezeRules.State(f, new DateOnly(2027, 1, 4)));
        Assert.Equal(FreezeState.Ended, FreezeRules.State(f, new DateOnly(2027, 1, 5)));
        Assert.Equal("Active, last day", FreezeRules.StateLabel(f, new DateOnly(2027, 1, 4)));
        Assert.Equal("Starts tomorrow", FreezeRules.StateLabel(f, new DateOnly(2026, 11, 15)));
        Assert.Equal("Nov 16, 2026 – Jan 4, 2027", FreezeRules.Dates(f));

        // A window ending at midnight as the freeze starts doesn't touch it; one running into its last evening does.
        Assert.False(FreezeRules.Overlaps(f, new DateTime(2026, 11, 15, 22, 0, 0), new DateTime(2026, 11, 16, 0, 0, 0)));
        Assert.True(FreezeRules.Overlaps(f, new DateTime(2027, 1, 4, 22, 0, 0), new DateTime(2027, 1, 5, 2, 0, 0)));
        Assert.False(FreezeRules.Overlaps(f, new DateTime(2027, 1, 5, 0, 0, 0), new DateTime(2027, 1, 5, 2, 0, 0)));
    }

    [Fact]
    public void Global_freezes_apply_to_every_application_others_to_those_named()
    {
        var global = Peak();
        var some = new FreezePeriod { Name = "WMS cutover", StartsOn = new DateOnly(2026, 12, 1), EndsOn = new DateOnly(2026, 12, 5), Applications = [new() { ApplicationId = 7 }] };
        Assert.True(FreezeRules.AppliesTo(global, 99));
        Assert.True(FreezeRules.AppliesTo(some, 7));
        Assert.False(FreezeRules.AppliesTo(some, 8));
        Assert.Equal("Dec 1 – 5, 2026", FreezeRules.Dates(some));

        var weekly = new MaintenanceEvent { Description = "Patching", StartsAt = new DateTime(2026, 11, 3, 22, 0, 0), DurationMinutes = 120, Repeat = MaintenanceRepeat.Weeks };
        var inFreeze = MaintenanceRules.Occurrences(weekly, null, new DateTime(2026, 12, 8)).Where(o => FreezeRules.During([global, some], o).Count > 0).ToList();
        Assert.Equal([17, 24, 1], inFreeze.Select(o => o.Start.Day));
        Assert.Equal(["Peak season", "WMS cutover"], FreezeRules.During([global, some], inFreeze[2]).Select(f => f.Name));
    }

    [Fact]
    public void Drafts_need_a_name_dates_in_order_and_applications_unless_global()
    {
        var d = new FreezeDraft();
        Assert.Contains("Name", d.Validate());
        d.Name = " Year-end close ";
        Assert.Contains("first and last day", d.Validate());
        d.StartsOn = new DateOnly(2026, 12, 31);
        d.EndsOn = new DateOnly(2026, 12, 30);
        Assert.Contains("before the first", d.Validate());
        d.EndsOn = new DateOnly(2027, 1, 3);
        Assert.Contains("or make it global", d.Validate());
        d.IsGlobal = true;
        Assert.Null(d.Validate());
        var f = new FreezePeriod();
        d.ApplyTo(f);
        Assert.Equal(("Year-end close", 4, true), (f.Name, f.Days, f.IsGlobal));
    }
}

public sealed class FreezeServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly TestDbFactory _factory;
    private readonly PortfolioService _svc;

    public FreezeServiceTests()
    {
        _connection.Open();
        _factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(_connection).Options);
        using (var db = _factory.CreateDbContext()) db.Database.Migrate();
        _svc = new PortfolioService(_factory);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Freezes_are_saved_with_their_applications_and_found_per_application()
    {
        var wms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS" });
        var tms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "MercuryGate" });
        var peak = await _svc.SaveFreezePeriodAsync(new FreezeDraft { Name = "Peak season", StartsOn = new DateOnly(2026, 11, 16), EndsOn = new DateOnly(2027, 1, 4), IsGlobal = true, ApplicationIds = [wms] });
        var cutover = await _svc.SaveFreezePeriodAsync(new FreezeDraft { Name = "WMS cutover", StartsOn = new DateOnly(2026, 12, 1), EndsOn = new DateOnly(2026, 12, 5), ApplicationIds = [wms] });

        var all = await _svc.GetFreezePeriodsAsync();
        Assert.Equal(["Peak season", "WMS cutover"], all.Select(f => f.Name));
        Assert.Empty(all[0].Applications); // global keeps no list
        Assert.Equal("Synapse WMS", Assert.Single(all[1].Applications).Application!.Name);
        Assert.Equal(["Peak season", "WMS cutover"], (await _svc.GetFreezePeriodsForAsync(wms)).Select(f => f.Name));
        Assert.Equal(["Peak season"], (await _svc.GetFreezePeriodsForAsync(tms)).Select(f => f.Name));

        // Switch the cutover to the TMS only.
        var edit = FreezeDraft.From(all[1]);
        edit.ApplicationIds = [tms];
        await _svc.SaveFreezePeriodAsync(edit);
        Assert.Equal(["Peak season"], (await _svc.GetFreezePeriodsForAsync(wms)).Select(f => f.Name));
        Assert.Equal(2, (await _svc.GetFreezePeriodsForAsync(tms)).Count);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveFreezePeriodAsync(new FreezeDraft { Name = "x", StartsOn = new DateOnly(2026, 1, 1), EndsOn = new DateOnly(2026, 1, 1), ApplicationIds = [999] }));

        // Deleting an application drops it from freezes; deleting a freeze removes its links.
        await _svc.DeleteApplicationAsync(tms);
        Assert.Empty((await _svc.GetFreezePeriodsAsync()).Single(f => f.Id == cutover).Applications);
        await _svc.DeleteFreezePeriodAsync(cutover);
        await _svc.DeleteFreezePeriodAsync(peak);
        using var db = _factory.CreateDbContext();
        Assert.Equal((0, 0), (await db.FreezePeriods.CountAsync(), await db.FreezePeriodApplications.CountAsync()));
    }

    [Fact]
    public async Task Backups_carry_freezes_and_relink_their_applications()
    {
        await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Filler" });
        var wms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS" });
        await _svc.SaveFreezePeriodAsync(new FreezeDraft { Name = "Peak season", StartsOn = new DateOnly(2026, 11, 16), EndsOn = new DateOnly(2027, 1, 4), IsGlobal = true, Notes = "Emergency fixes only" });
        await _svc.SaveFreezePeriodAsync(new FreezeDraft { Name = "WMS cutover", StartsOn = new DateOnly(2026, 12, 1), EndsOn = new DateOnly(2026, 12, 5), ApplicationIds = [wms] });

        using var buffer = new MemoryStream((await _svc.ExportPortfolioAsync()).ToBytes());
        var file = PortfolioFile.Read(buffer);
        using var other = new SqliteConnection("DataSource=:memory:");
        other.Open();
        var factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(other).Options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        var target = new PortfolioService(factory);
        await target.SaveApplicationAsync(new ApplicationDraft { Name = "Already here" }); // shifts ids, so links must be remapped
        await target.ImportPortfolioAsync(file, PortfolioImportMode.Merge);

        var restored = await target.GetFreezePeriodsAsync();
        Assert.Equal([("Peak season", true, "Emergency fixes only"), ("WMS cutover", false, null)], restored.Select(f => (f.Name, f.IsGlobal, f.Notes)));
        Assert.Equal("Synapse WMS", Assert.Single(restored[1].Applications).Application!.Name);

        // Merging the same file again doesn't duplicate them.
        await target.ImportPortfolioAsync(file, PortfolioImportMode.Merge);
        Assert.Equal(2, (await target.GetFreezePeriodsAsync()).Count);
    }

    [Fact]
    public async Task Applications_keep_an_optional_url_that_must_be_a_web_address()
    {
        Assert.Contains("web address", new ApplicationDraft { Name = "x", Url = "ftp://files.example.com" }.Validate());
        Assert.Contains("web address", new ApplicationDraft { Name = "x", Url = "not a url" }.Validate());
        Assert.Null(new ApplicationDraft { Name = "x", Url = "  " }.Validate());

        var id = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS", Url = " wms.example.com/login " });
        var app = (await _svc.GetApplicationAsync(id))!;
        Assert.Equal("https://wms.example.com/login", app.Url);

        var edit = ApplicationDraft.From(app);
        edit.Url = "";
        await _svc.SaveApplicationAsync(edit);
        Assert.Null((await _svc.GetApplicationAsync(id))!.Url);

        edit.Url = "http://intranet/wms";
        await _svc.SaveApplicationAsync(edit);
        var file = await _svc.ExportPortfolioAsync();
        Assert.Equal("http://intranet/wms", file.Applications.Single().Url);
    }

    private sealed class TestDbFactory(DbContextOptions<RoadmapDbContext> options) : IDbContextFactory<RoadmapDbContext>
    {
        public RoadmapDbContext CreateDbContext() => new(options);
    }
}
