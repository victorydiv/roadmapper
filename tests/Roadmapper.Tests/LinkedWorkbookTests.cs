using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core.Portfolio;
using Roadmapper.Data;
using Roadmapper.Data.Portfolio;

namespace Roadmapper.Tests;

public class LinkedWorkbookRulesTests
{
    [Fact]
    public void Paths_lose_quotes_and_folders_get_the_default_name()
    {
        Assert.Equal(@"C:\Share\YMS customer matrix.xlsx", LinkedWorkbookRules.Normalize("  \"C:\\Share\"  ", AppCategory.YMS, LinkedWorkbookContent.CustomerMatrix));
        Assert.Equal(@"C:\Share\YMS comparison.xlsx", LinkedWorkbookRules.Normalize(@"C:\Share\", AppCategory.YMS, LinkedWorkbookContent.FullWorkbook));
        Assert.Equal(@"C:\Share\mine.xlsx", LinkedWorkbookRules.Normalize(@"C:\Share\mine.xlsx", AppCategory.YMS, LinkedWorkbookContent.CustomerMatrix));
        Assert.Equal("", LinkedWorkbookRules.Normalize("  ", AppCategory.YMS, LinkedWorkbookContent.CustomerMatrix));
    }

    [Fact]
    public void Paths_must_be_full_and_xlsx()
    {
        Assert.Null(LinkedWorkbookRules.Validate(@"C:\Share\mine.xlsx"));
        Assert.NotNull(LinkedWorkbookRules.Validate(""));
        Assert.NotNull(LinkedWorkbookRules.Validate(@"Share\mine.xlsx"));
        Assert.NotNull(LinkedWorkbookRules.Validate(@"C:\Share\mine.xls"));
        Assert.NotNull(LinkedWorkbookRules.Validate(@"C:\Share\" + new string('x', 400) + ".xlsx"));
    }
}

public sealed class LinkedWorkbookServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly PortfolioService _svc;
    // A temp folder of our own: never the user's OneDrive.
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "roadmapper-tests", Guid.NewGuid().ToString("N"));

    public LinkedWorkbookServiceTests()
    {
        _connection.Open();
        var factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(_connection).Options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        _svc = new PortfolioService(factory);
    }

    public void Dispose()
    {
        _connection.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static List<string> Sheets(string path)
    {
        using var wb = new XLWorkbook(path);
        return wb.Worksheets.Select(w => w.Name).ToList();
    }

    [Fact]
    public async Task A_linked_file_is_written_and_rewritten_only_when_its_contents_change()
    {
        var app = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "OpenDock", Category = AppCategory.YMS, Status = LifecycleStatus.Active });
        await _svc.SaveDeploymentAsync(new DeploymentDraft { Category = AppCategory.YMS, ApplicationId = app, NewCustomerName = "Oatly", Sites = "UT" });

        // A folder (that doesn't exist yet) gets the default name and is created.
        var link = await _svc.LinkWorkbookAsync(AppCategory.YMS, $"\"{_dir}\\\"", LinkedWorkbookContent.CustomerMatrix);
        var file = Path.Combine(_dir, "YMS customer matrix.xlsx");
        Assert.Equal(file, link.Path);
        Assert.True(File.Exists(file));
        Assert.Null(link.LastError);
        Assert.NotNull(link.LastWrittenAt);
        Assert.Equal(["Customers"], Sheets(file));

        // Nothing changed: not rewritten.
        Assert.Equal(LinkedWriteOutcome.Unchanged, (await _svc.RefreshLinkedWorkbooksAsync()).Single().Outcome);

        // A new deployment: rewritten, and the file has it.
        await _svc.SaveDeploymentAsync(new DeploymentDraft { Category = AppCategory.YMS, ApplicationId = app, NewCustomerName = "Hisense" });
        Assert.Equal(LinkedWriteOutcome.Written, (await _svc.RefreshLinkedWorkbooksAsync()).Single().Outcome);
        using (var wb = new XLWorkbook(file))
            Assert.Contains(wb.Worksheet("Customers").Column(1).CellsUsed(), c => c.GetString() == "Hisense");

        // Deleted by someone: written again.
        File.Delete(file);
        Assert.Equal(LinkedWriteOutcome.Written, (await _svc.RefreshLinkedWorkbooksAsync()).Single().Outcome);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task An_open_file_is_retried_and_the_error_is_kept_until_it_works()
    {
        await _svc.LinkWorkbookAsync(AppCategory.YMS, Path.Combine(_dir, "matrix.xlsx"), LinkedWorkbookContent.CustomerMatrix);
        var file = Path.Combine(_dir, "matrix.xlsx");
        await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "OpenDock", Category = AppCategory.YMS, Status = LifecycleStatus.Active });

        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // as Excel holds it
        {
            var r = await _svc.WriteLinkedWorkbookAsync(AppCategory.YMS);
            Assert.Equal(LinkedWriteOutcome.Failed, r.Outcome);
            Assert.Contains("open", r.Error);
            Assert.Contains("open", (await _svc.GetLinkedWorkbookAsync(AppCategory.YMS))!.LastError);
        }
        Assert.Empty(Directory.GetFiles(_dir, "~$*")); // no temp file left behind

        Assert.Equal(LinkedWriteOutcome.Written, (await _svc.WriteLinkedWorkbookAsync(AppCategory.YMS)).Outcome);
        Assert.Null((await _svc.GetLinkedWorkbookAsync(AppCategory.YMS))!.LastError);
    }

    [Fact]
    public async Task The_whole_comparison_can_be_linked_and_unlinking_leaves_the_file()
    {
        var link = await _svc.LinkWorkbookAsync(AppCategory.WMS, _dir, LinkedWorkbookContent.FullWorkbook);
        Assert.EndsWith("WMS comparison.xlsx", link.Path);
        Assert.Equal(["Comparison", "Heat map", "Customers"], Sheets(link.Path));

        // Re-linking to another file writes that one straight away.
        var other = Path.Combine(_dir, "sub", "wms.xlsx");
        await _svc.LinkWorkbookAsync(AppCategory.WMS, other, LinkedWorkbookContent.CustomerMatrix);
        Assert.True(File.Exists(other));
        Assert.Single(await _svc.GetLinkedWorkbooksAsync());

        await _svc.UnlinkWorkbookAsync(AppCategory.WMS);
        Assert.Null(await _svc.GetLinkedWorkbookAsync(AppCategory.WMS));
        Assert.True(File.Exists(other));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.LinkWorkbookAsync(AppCategory.WMS, "relative.xlsx", LinkedWorkbookContent.CustomerMatrix));
    }

    private sealed class TestDbFactory(DbContextOptions<RoadmapDbContext> options) : IDbContextFactory<RoadmapDbContext>
    {
        public RoadmapDbContext CreateDbContext() => new(options);
    }
}
