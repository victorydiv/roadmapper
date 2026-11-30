using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core;
using Roadmapper.Core.Exchange;
using Roadmapper.Core.Portfolio;
using Roadmapper.Data;
using Roadmapper.Data.Portfolio;

namespace Roadmapper.Tests;

public class MaintenanceRulesTests
{
    private static MaintenanceEvent Ev(MaintenanceRepeat repeat = MaintenanceRepeat.None, int every = 1, DateOnly? until = null, string start = "2026-12-01 22:00", int minutes = 120) => new()
    {
        Description = "Patching", StartsAt = DateTime.Parse(start), DurationMinutes = minutes, Repeat = repeat, RepeatEvery = every, RepeatUntil = until,
    };

    [Fact]
    public void Every_two_weeks_until_a_date_lists_each_occurrence_numbered()
    {
        var e = Ev(MaintenanceRepeat.Weeks, 2, new DateOnly(2027, 1, 26));
        var all = MaintenanceRules.Occurrences(e, null, null);
        Assert.Equal(["2026-12-01 22:00", "2026-12-15 22:00", "2026-12-29 22:00", "2027-01-12 22:00", "2027-01-26 22:00"],
            all.Select(o => o.Start.ToString("yyyy-MM-dd HH:mm")));
        Assert.All(all, o => Assert.Equal(5, o.Of));
        Assert.Equal(new DateTime(2026, 12, 30, 0, 0, 0), all[2].End);
        Assert.Equal("Every 2 weeks until Jan 26, 2027", MaintenanceRules.RepeatLabel(e));
    }

    [Fact]
    public void Monthly_keeps_the_day_or_the_months_last_day()
    {
        var e = Ev(MaintenanceRepeat.Months, 1, new DateOnly(2027, 4, 30), start: "2027-01-31 01:00");
        Assert.Equal(["01-31", "02-28", "03-31", "04-30"], MaintenanceRules.Occurrences(e, null, null).Select(o => o.Start.ToString("MM-dd")));
        Assert.Equal("Monthly until Apr 30, 2027", MaintenanceRules.RepeatLabel(e));
    }

    [Fact]
    public void Monthly_by_weekday_keeps_the_second_tuesday()
    {
        // Dec 8, 2026 is the second Tuesday of December.
        var e = Ev(MaintenanceRepeat.MonthWeekday, 1, new DateOnly(2027, 6, 30), start: "2026-12-08 22:00");
        Assert.Equal(["2026-12-08 22:00", "2027-01-12 22:00", "2027-02-09 22:00", "2027-03-09 22:00", "2027-04-13 22:00", "2027-05-11 22:00", "2027-06-08 22:00"],
            MaintenanceRules.Occurrences(e, null, null).Select(o => o.Start.ToString("yyyy-MM-dd HH:mm")));
        Assert.All(MaintenanceRules.Occurrences(e, null, null), o => Assert.Equal(DayOfWeek.Tuesday, o.Start.DayOfWeek));
        Assert.Equal("Monthly on the second Tuesday until Jun 30, 2027", MaintenanceRules.RepeatLabel(e));

        e.RepeatEvery = 3;
        Assert.Equal(["12-08", "03-09", "06-08"], MaintenanceRules.Occurrences(e, null, null).Select(o => o.Start.ToString("MM-dd")));
        Assert.Equal("Every 3 months on the second Tuesday until Jun 30, 2027", MaintenanceRules.RepeatLabel(e));
    }

    [Fact]
    public void Monthly_by_last_weekday_and_drafts_keep_the_choice_consistent_with_the_start()
    {
        // Dec 25, 2026 is the last Friday of December (and its fourth).
        var e = Ev(MaintenanceRepeat.MonthLastWeekday, 1, new DateOnly(2027, 4, 30), start: "2026-12-25 18:00");
        Assert.Equal(["12-25", "01-29", "02-26", "03-26", "04-30"], MaintenanceRules.Occurrences(e, null, null).Select(o => o.Start.ToString("MM-dd")));
        Assert.Equal("Monthly on the last Friday until Apr 30, 2027", MaintenanceRules.RepeatLabel(e));
        e.Repeat = MaintenanceRepeat.MonthWeekday; // the fourth Friday instead
        Assert.Equal(["12-25", "01-22", "02-26", "03-26", "04-23"], MaintenanceRules.Occurrences(e, null, null).Select(o => o.Start.ToString("MM-dd")));

        // A fifth-week start can only mean "last"; "last" from a start that isn't in the last week means its own week.
        var d = new MaintenanceDraft { Description = "x", StartsAt = new DateTime(2026, 12, 29, 22, 0, 0), Repeat = MaintenanceRepeat.MonthWeekday };
        d.ApplyTo(new MaintenanceEvent());
        Assert.Equal(MaintenanceRepeat.MonthLastWeekday, d.Repeat);
        d.StartsAt = new DateTime(2026, 12, 8, 22, 0, 0);
        d.ApplyTo(new MaintenanceEvent());
        Assert.Equal(MaintenanceRepeat.MonthWeekday, d.Repeat);
    }

    [Fact]
    public void Without_an_end_it_repeats_up_to_the_window_and_the_window_trims_past_ones()
    {
        var e = Ev(MaintenanceRepeat.Days, 3);
        Assert.Null(MaintenanceRules.Count(e));
        var window = MaintenanceRules.Occurrences(e, new DateTime(2026, 12, 5), new DateTime(2026, 12, 13));
        // Dec 4 22:00 runs to Dec 5 00:00, so it's over by the window's start; Dec 7, 10 are in; Dec 13 22:00 starts after the end.
        Assert.Equal([(3, 7), (4, 10)], window.Select(o => (o.Number, o.Start.Day)));
        Assert.Null(window[0].Of);
        Assert.Equal("Every 3 days", MaintenanceRules.RepeatLabel(e));
    }

    [Fact]
    public void Next_is_the_first_unfinished_occurrence_of_any_event_and_underway_counts()
    {
        var weekly = Ev(MaintenanceRepeat.Weeks);
        var once = Ev(start: "2026-12-09 08:00", minutes: 60);
        var now = new DateTime(2026, 12, 8, 23, 0, 0); // during the Dec 8 22:00–00:00 window
        var next = MaintenanceRules.Next([weekly, once], now)!;
        Assert.Equal((weekly, new DateTime(2026, 12, 8, 22, 0, 0)), (next.Event, next.Start));
        Assert.True(next.IsUnderway(now));
        Assert.Equal(2, MaintenanceRules.Schedule([weekly, once], now, now.AddDays(2)).Count);
    }

    [Theory]
    [InlineData(45, "45 min")]
    [InlineData(120, "2 h")]
    [InlineData(90, "1 h 30 min")]
    [InlineData(3120, "2 d 4 h")]
    public void Durations_read_naturally(int minutes, string expected) => Assert.Equal(expected, MaintenanceRules.Duration(minutes));

    [Fact]
    public void Drafts_check_their_fields_and_keep_the_duration_unit()
    {
        var d = MaintenanceDraft.New(1, new DateOnly(2026, 12, 1));
        Assert.Equal(new DateTime(2026, 12, 1, 22, 0, 0), d.StartsAt);
        Assert.Contains("Describe", d.Validate());
        d.Description = " Patching ";
        Assert.Null(d.Validate());
        d.Duration = 0;
        Assert.Contains("how long", d.Validate());
        d.Duration = 1.5m;
        d.Repeat = MaintenanceRepeat.Weeks;
        d.RepeatEvery = 0;
        Assert.Contains("Repeat every", d.Validate());
        d.RepeatEvery = 2;
        d.RepeatUntil = new DateOnly(2026, 11, 1);
        Assert.Contains("before it starts", d.Validate());
        d.RepeatUntil = null;
        Assert.Null(d.Validate());

        var e = new MaintenanceEvent();
        d.ApplyTo(e);
        Assert.Equal(("Patching", 90, MaintenanceRepeat.Weeks, 2), (e.Description, e.DurationMinutes, e.Repeat, e.RepeatEvery));
        Assert.Equal((90m, 1), (MaintenanceDraft.From(e).Duration!.Value, MaintenanceDraft.From(e).DurationUnit));
        e.DurationMinutes = 2880;
        Assert.Equal((2m, 1440), (MaintenanceDraft.From(e).Duration!.Value, MaintenanceDraft.From(e).DurationUnit));

        // Not repeating clears the repeat settings.
        d.Repeat = MaintenanceRepeat.None;
        d.RepeatEvery = 5;
        d.RepeatUntil = new DateOnly(2027, 1, 1);
        d.ApplyTo(e);
        Assert.Equal((1, (DateOnly?)null), (e.RepeatEvery, e.RepeatUntil));
    }
}

public sealed class MaintenanceServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly TestDbFactory _factory;
    private readonly PortfolioService _svc;

    public MaintenanceServiceTests()
    {
        _connection.Open();
        _factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(_connection).Options);
        using (var db = _factory.CreateDbContext()) db.Database.Migrate();
        _svc = new PortfolioService(_factory);
    }

    public void Dispose() => _connection.Dispose();

    private static MaintenanceDraft Patching(int app) => new()
    {
        ApplicationId = app, Description = "Patching", StartsAt = new DateTime(2026, 12, 1, 22, 0, 0), Duration = 2, DurationUnit = 60,
        Downtime = MaintenanceDowntime.Partial, Repeat = MaintenanceRepeat.Weeks, RepeatEvery = 2, RepeatUntil = new DateOnly(2027, 3, 1), Notes = "CHG-12",
    };

    [Fact]
    public async Task Maintenance_is_saved_edited_deleted_and_goes_with_its_application()
    {
        var app = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS" });
        var id = await _svc.SaveMaintenanceAsync(Patching(app));
        await _svc.SaveMaintenanceAsync(new MaintenanceDraft { ApplicationId = app, Description = "DB upgrade", StartsAt = new DateTime(2026, 12, 5, 6, 0, 0), Duration = 4 });

        var list = await _svc.GetMaintenanceAsync(app);
        Assert.Equal(["Patching", "DB upgrade"], list.Select(m => m.Description));
        Assert.Equal((120, MaintenanceDowntime.Partial, 7), (list[0].DurationMinutes, list[0].Downtime, MaintenanceRules.Count(list[0])!.Value));

        var edit = MaintenanceDraft.From(list[0]);
        edit.RepeatEvery = 1;
        await _svc.SaveMaintenanceAsync(edit);
        Assert.Equal(13, MaintenanceRules.Count((await _svc.GetMaintenanceAsync(app)).First(m => m.Id == id)));

        var other = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "MercuryGate" });
        edit.ApplicationId = other; // can't move to another application
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveMaintenanceAsync(edit));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveMaintenanceAsync(new MaintenanceDraft { ApplicationId = app }));

        await _svc.DeleteMaintenanceAsync(id);
        Assert.Single(await _svc.GetMaintenanceAsync(app));
        await _svc.DeleteApplicationAsync(app);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.MaintenanceEvents.CountAsync());
    }

    [Fact]
    public async Task Backups_carry_maintenance()
    {
        var app = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS" });
        await _svc.SaveMaintenanceAsync(Patching(app));

        using var buffer = new MemoryStream((await _svc.ExportPortfolioAsync()).ToBytes());
        var file = PortfolioFile.Read(buffer);
        using var other = new SqliteConnection("DataSource=:memory:");
        other.Open();
        var factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(other).Options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        var target = new PortfolioService(factory);
        await target.ImportPortfolioAsync(file, PortfolioImportMode.Restore);

        var restoredApp = (await target.GetApplicationsAsync()).Single();
        var m = Assert.Single(await target.GetMaintenanceAsync(restoredApp.Id));
        Assert.Equal(("Patching", new DateTime(2026, 12, 1, 22, 0, 0), 120, MaintenanceDowntime.Partial, MaintenanceRepeat.Weeks, 2, new DateOnly(2027, 3, 1), "CHG-12"),
            (m.Description, m.StartsAt, m.DurationMinutes, m.Downtime, m.Repeat, m.RepeatEvery, m.RepeatUntil!.Value, m.Notes));
    }

    private sealed class TestDbFactory(DbContextOptions<RoadmapDbContext> options) : IDbContextFactory<RoadmapDbContext>
    {
        public RoadmapDbContext CreateDbContext() => new(options);
    }
}
