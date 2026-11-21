using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core;
using Roadmapper.Core.Exchange;
using Roadmapper.Core.Portfolio;
using Roadmapper.Data;
using Roadmapper.Data.Portfolio;

namespace Roadmapper.Tests;

public class SowConversionRulesTests
{
    private static readonly List<DevCostCategory> Defaults =
    [
        new() { Id = 1, Name = "DEV", SortOrder = 0 }, new() { Id = 2, Name = "QA", SortOrder = 1 },
        new() { Id = 3, Name = "EDI", SortOrder = 2 }, new() { Id = 4, Name = "PM", SortOrder = 3 },
    ];

    [Theory]
    [InlineData(SowCostCategory.LaborItPm, 4)]
    [InlineData(SowCostCategory.LaborWms, 1)]
    [InlineData(SowCostCategory.LaborEdi, 3)]
    [InlineData(SowCostCategory.LaborTesting, 2)]
    [InlineData(SowCostCategory.Hardware, 1)] // no match: the first category
    public void SOW_categories_go_to_the_closest_cost_category(SowCostCategory c, int expected) =>
        Assert.Equal(expected, SowConversion.GuessCategory(c, Defaults));

    [Fact]
    public void A_category_named_for_it_wins_and_none_means_no_guess()
    {
        var withHardware = Defaults.Append(new DevCostCategory { Id = 9, Name = "Hardware & devices", SortOrder = 9 }).ToList();
        Assert.Equal(9, SowConversion.GuessCategory(SowCostCategory.Hardware, withHardware));
        Assert.Null(SowConversion.GuessCategory(SowCostCategory.LaborEdi, []));
    }

    [Fact]
    public void The_project_is_filled_in_from_the_SOWs_one_time_costs()
    {
        var sow = new Sow
        {
            Id = 7, Number = "953100", ProjectName = "Acme ASN", CustomerId = 3, Overview = "New ASN for Acme.", Status = SowStatus.Approved,
            Lines =
            [
                new() { Category = SowCostCategory.LaborEdi, Quantity = 100, Unit = "hour", Rate = 150, Description = "EDI build", SortOrder = 0 },
                new() { Category = SowCostCategory.Travel, Quantity = 2, Unit = "trip", Rate = 1_200, Description = "Site visits", SortOrder = 1 },
                new() { Category = SowCostCategory.Software, Quantity = 1, Rate = 500, Frequency = SowFrequency.Annual, Description = "License", SortOrder = 2 },
                new() { Category = SowCostCategory.LaborTesting, Quantity = 0, Unit = "hour", Rate = 150, Description = "Unused", SortOrder = 3 },
            ],
        };
        var d = SowConversion.ToDevProject(sow, productId: 5, Defaults);
        Assert.Equal(("Acme ASN", "953100", "New ASN for Acme.", 3, DevStatus.Approved, 7, 5), (d.Name, d.Reference, d.Description, d.CustomerId!.Value, d.Status, d.SowId!.Value, d.ProductId));
        Assert.Equal("953100 · Acme ASN", d.SowLabel);
        Assert.Equal(2, d.Lines.Count); // the annual license and the empty line are left out
        Assert.Equal((3, 100m, 150m, (decimal?)null), (d.Lines[0].CategoryId, d.Lines[0].Hours!.Value, d.Lines[0].Rate!.Value, d.Lines[0].Amount));
        Assert.Equal(((decimal?)null, 2_400m, "Site visits (2 trip × 1,200)"), (d.Lines[1].Hours, d.Lines[1].Amount!.Value, d.Lines[1].Note));
        Assert.Equal(17_400m, d.Total);
        Assert.Null(d.Validate());
        Assert.Equal(500m, SowConversion.AnnualLeftOut(sow));
    }
}

public sealed class SowConversionServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly TestDbFactory _factory;
    private readonly PortfolioService _svc;

    public SowConversionServiceTests()
    {
        _connection.Open();
        _factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(_connection).Options);
        using (var db = _factory.CreateDbContext()) db.Database.Migrate();
        _svc = new PortfolioService(_factory);
    }

    public void Dispose() => _connection.Dispose();

    private async Task<(int Sow, int Product)> SignedSowAsync(SowStatus status = SowStatus.Approved)
    {
        var product = (await new RoadmapService(_factory).CreateProductAsync("EDI", null, ScoringModel.Rice)).Id;
        var sow = await _svc.SaveSowAsync(new SowDraft
        {
            Number = "953100", ProjectName = "Acme ASN", CustomerName = "Acme", Status = status, PreparedOn = new DateOnly(2026, 3, 1),
            Lines = [new SowLineDraft { Category = SowCostCategory.LaborEdi, Quantity = 100, Unit = "hour", Rate = 150, Description = "EDI build" }],
        });
        return (sow, product);
    }

    [Fact]
    public async Task A_signed_SOW_becomes_one_linked_project_and_keeps_its_billing()
    {
        var (sowId, product) = await SignedSowAsync();
        await _svc.SaveSowBillingAsync(new SowBillingDraft { SowId = sowId, BilledOn = new DateOnly(2026, 4, 30), Category = SowCostCategory.LaborEdi, Description = "April", Amount = 3_000 });
        Assert.Null(await _svc.GetDevProjectForSowAsync(sowId));

        var draft = await _svc.DraftDevProjectFromSowAsync(sowId, product);
        var projectId = await _svc.SaveDevProjectAsync(draft);

        var project = (await _svc.GetDevProjectAsync(projectId))!;
        Assert.Equal((sowId, DevStatus.Approved, 15_000m), (project.SowId!.Value, project.Status, project.TotalCost));
        Assert.Equal(BillingTarget.OfSow(sowId), project.BillingTarget);
        Assert.Equal(projectId, (await _svc.GetDevProjectForSowAsync(sowId))!.Id);
        Assert.Equal("953100 · Acme ASN", DevProjectDraft.From(project).SowLabel);

        // Listed once, as the SOW written here, with its project; the billing stays on the SOW.
        var row = Assert.Single(await _svc.GetSowRegisterAsync());
        Assert.Equal((false, true, projectId, "EDI", 3_000m), (row.IsUploaded, row.HasProject, row.ProjectId!.Value, row.ProductName, row.Spend.Spent));
        await _svc.SaveDocumentAsync(new DocumentDraft
        {
            Title = "Signed SOW", Category = DocumentCategory.Sow, Url = "https://kenco.sharepoint.com/sows/acme.pdf",
            Target = new DocumentTarget(DocumentTargetKind.DevProject, projectId), ProductId = product,
        });
        Assert.Single(await _svc.GetSowRegisterAsync());

        // Only once, and saving the project later keeps the link.
        var again = await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.DraftDevProjectFromSowAsync(sowId, product));
        Assert.Contains("already", again.Message);
        var dup = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _svc.SaveDevProjectAsync(SowConversion.ToDevProject((await _svc.GetSowAsync(sowId))!, product, await _svc.GetDevCostCategoriesAsync())));
        Assert.Contains("already", dup.Message);
        var edit = DevProjectDraft.From(project);
        edit.SowId = null;
        edit.Name = "Acme ASN build";
        await _svc.SaveDevProjectAsync(edit);
        Assert.Equal(sowId, (await _svc.GetDevProjectAsync(projectId))!.SowId);

        // Deleting the SOW keeps the project, unlinked.
        await _svc.DeleteSowAsync(sowId);
        Assert.Null((await _svc.GetDevProjectAsync(projectId))!.SowId);
    }

    [Fact]
    public async Task Only_a_signed_SOW_becomes_a_project()
    {
        var (sowId, product) = await SignedSowAsync(SowStatus.Sent);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.DraftDevProjectFromSowAsync(sowId, product));
        var forced = SowConversion.ToDevProject((await _svc.GetSowAsync(sowId))!, product, await _svc.GetDevCostCategoriesAsync());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveDevProjectAsync(forced));
        Assert.Contains("signed", error.Message);
    }

    [Fact]
    public async Task Backups_keep_the_link_between_a_SOW_and_its_project()
    {
        var (sowId, product) = await SignedSowAsync();
        await _svc.SaveDevProjectAsync(await _svc.DraftDevProjectFromSowAsync(sowId, product));

        using var buffer = new MemoryStream((await _svc.ExportPortfolioAsync()).ToBytes());
        var file = PortfolioFile.Read(buffer);
        using var other = new SqliteConnection("DataSource=:memory:");
        other.Open();
        var factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(other).Options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        var target = new PortfolioService(factory);
        await new RoadmapService(factory).CreateProductAsync("EDI", null, ScoringModel.Rice);
        await target.ImportPortfolioAsync(file, PortfolioImportMode.Restore);

        var sow = (await target.GetSowsAsync()).Single();
        var project = await target.GetDevProjectForSowAsync(sow.Id);
        Assert.Equal("Acme ASN", project!.Name);
        Assert.True(Assert.Single(await target.GetSowRegisterAsync()).HasProject);
    }

    private sealed class TestDbFactory(DbContextOptions<RoadmapDbContext> options) : IDbContextFactory<RoadmapDbContext>
    {
        public RoadmapDbContext CreateDbContext() => new(options);
    }
}
