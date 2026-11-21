using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Roadmapper.Core;
using Roadmapper.Core.Exchange;
using Roadmapper.Core.Portfolio;
using Roadmapper.Data;
using Roadmapper.Data.Portfolio;

namespace Roadmapper.Tests;

public class SowBillingRulesTests
{
    private static Sow Sow() => new()
    {
        Lines =
        [
            new() { Category = SowCostCategory.LaborItPm, Quantity = 20, Unit = "hour", Rate = 150 },        // 3,000
            new() { Category = SowCostCategory.LaborEdi, Quantity = 100, Unit = "hour", Rate = 150 },        // 15,000
            new() { Category = SowCostCategory.Software, Quantity = 1, Unit = "each", Rate = 500, Frequency = SowFrequency.Annual },
        ],
    };

    private static SowBillingEntry Bill(SowCostCategory c, decimal amount, decimal? hours = null) => new() { Category = c, Amount = amount, Hours = hours, Description = "x" };

    [Fact]
    public void Budget_is_one_time_plus_a_year_of_annual_costs_by_category()
    {
        var spend = SowBillingRules.Spend(Sow(), [Bill(SowCostCategory.LaborEdi, 6_000, 40), Bill(SowCostCategory.LaborItPm, 1_500, 10)]);
        Assert.Equal((18_500m, 7_500m, 11_000m), (spend.Budget, spend.Spent, spend.Remaining));
        Assert.Equal(BudgetState.Ok, spend.State);
        Assert.Equal((120m, 50m), (spend.BudgetHours, spend.HoursUsed));
        Assert.Equal(3, spend.Rows.Count);
        Assert.Equal(40m, spend.Rows.Single(r => r.Key == nameof(SowCostCategory.LaborEdi)).Percent);
        Assert.Equal("Labor - EDI", spend.Rows.Single(r => r.Key == nameof(SowCostCategory.LaborEdi)).Label);
    }

    [Fact]
    public void Nearly_spent_from_the_warning_and_over_past_the_budget()
    {
        Assert.Equal(BudgetState.Near, SowBillingRules.Spend(Sow(), [Bill(SowCostCategory.LaborEdi, 14_800)]).State);
        Assert.Equal(BudgetState.Ok, SowBillingRules.Spend(Sow(), [Bill(SowCostCategory.LaborEdi, 14_800)], warnPercent: 90).State);
        var over = SowBillingRules.Spend(Sow(), [Bill(SowCostCategory.LaborEdi, 19_000)]);
        Assert.Equal(BudgetState.Over, over.State);
        Assert.Equal(-500m, over.Remaining);
        Assert.Equal(BudgetState.Over, over.Rows.Single(r => r.Key == nameof(SowCostCategory.LaborEdi)).State);
    }

    [Fact]
    public void A_category_can_be_over_while_the_total_is_not_and_unbudgeted_spend_is_over()
    {
        var spend = SowBillingRules.Spend(Sow(), [Bill(SowCostCategory.LaborItPm, 3_200), Bill(SowCostCategory.Travel, 1_800), Bill(SowCostCategory.LaborEdi, -200)]);
        Assert.Equal(BudgetState.Ok, spend.State);
        Assert.Equal([nameof(SowCostCategory.Travel), nameof(SowCostCategory.LaborItPm)], spend.OverRows.Select(r => r.Key).ToList());
        Assert.Equal(4_800m, spend.Spent); // the credit counts against the total
    }

    [Fact]
    public void A_development_projects_cost_breakdown_is_the_budget_of_its_uploaded_SOW()
    {
        DevCostCategory[] categories =
        [
            new() { Id = 1, Name = "DEV", SortOrder = 0 }, new() { Id = 2, Name = "QA", SortOrder = 1 },
            new() { Id = 3, Name = "EDI", SortOrder = 2, DefaultRate = 140 },
        ];
        var project = new DevProject
        {
            CostLines = [new() { CategoryId = 1, FixedAmount = 900 }, new() { CategoryId = 2, Hours = 20, Rate = 150 }],
        };
        var budget = SowBillingRules.Budget(project, categories);
        Assert.Equal(["d1", "d2", "d3"], budget.Select(c => c.Key));
        Assert.Equal((150m, 140m), (budget[1].Rate!.Value, budget[2].Rate!.Value)); // the project's rate, else the category's default
        Assert.Null(budget[0].Rate);

        var bills = new[]
        {
            new SowBillingEntry { DevProjectId = 7, DevCategoryId = 2, Amount = 1_500, Hours = 10, Description = "x" },
            new SowBillingEntry { DevProjectId = 7, DevCategoryId = 3, Amount = 200, Description = "x" },
        };
        var spend = SowBillingRules.Spend(project, categories, bills);
        Assert.Equal((3_900m, 1_700m), (spend.Budget, spend.Spent));
        Assert.Equal(["DEV", "QA", "EDI"], spend.Rows.Select(r => r.Label));
        Assert.Equal(["EDI"], spend.OverRows.Select(r => r.Label)); // billed with no budget
        Assert.Equal((20m, 10m), (spend.BudgetHours, spend.HoursUsed));
    }

    [Fact]
    public void A_billing_draft_needs_a_category_that_fits_where_it_is_billed()
    {
        var draft = new SowBillingDraft { Target = BillingTarget.OfDevProject(4), Description = "Invoice", Amount = 10, CategoryKey = nameof(SowCostCategory.LaborEdi) };
        Assert.NotNull(draft.Validate());
        draft.CategoryKey = "d2";
        Assert.Null(draft.Validate());
        var entry = new SowBillingEntry { SowId = 9 };
        draft.ApplyTo(entry);
        Assert.Equal((null, 4, 2), (entry.SowId, entry.DevProjectId, entry.DevCategoryId));
        Assert.Equal(new BillingTarget(BillingKind.DevProject, 4), entry.Target);
        Assert.Equal("/sows/project/4", entry.Target.Href);
        Assert.NotNull(new SowBillingDraft { SowId = 1, Description = "Invoice", Amount = 10, CategoryKey = "d2" }.Validate());
        Assert.NotNull(new SowBillingDraft { SowId = 1, Description = "Invoice", Amount = 10, CategoryKey = "99" }.Validate());
    }

    [Fact]
    public void Billed_hours_are_priced_at_the_SOWs_rate_for_the_category()
    {
        Assert.Equal(150m, SowBillingRules.HourlyRate(Sow(), SowCostCategory.LaborEdi));
        Assert.Null(SowBillingRules.HourlyRate(Sow(), SowCostCategory.Software));
    }

    [Fact]
    public void A_billing_entry_needs_a_description_and_an_amount()
    {
        Assert.NotNull(new SowBillingDraft { Amount = 5 }.Validate());
        Assert.NotNull(new SowBillingDraft { Description = "Invoice" }.Validate());
        Assert.NotNull(new SowBillingDraft { Description = "Invoice", Amount = 5, Hours = -1 }.Validate());
        Assert.Null(new SowBillingDraft { Description = "Credit", Amount = -50 }.Validate());
    }
}

public class LicenseRulesTests
{
    [Theory]
    [InlineData(null, 10, LicenseState.NoLimit)]
    [InlineData(100, null, LicenseState.NotAudited)]
    [InlineData(100, 101, LicenseState.Over)]
    [InlineData(100, 100, LicenseState.AtLimit)]
    [InlineData(100, 90, LicenseState.Near)]
    [InlineData(100, 89, LicenseState.Ok)]
    [InlineData(100, 50, LicenseState.Ok)]
    [InlineData(100, 49, LicenseState.Underused)]
    public void States(int? max, int? count, LicenseState expected) => Assert.Equal(expected, LicenseRules.State(max, count));

    [Fact]
    public void Usage_compares_the_latest_count_with_the_current_limit()
    {
        var app = new Application { Id = 1, Name = "WMS", MaxUsers = 200 };
        var usage = LicenseRules.Usage(app,
        [
            new UserAudit { Id = 1, AuditedOn = new DateOnly(2026, 1, 15), UserCount = 150, MaxUsers = 150 },
            new UserAudit { Id = 2, AuditedOn = new DateOnly(2026, 7, 15), UserCount = 210, MaxUsers = 150 },
        ]);
        Assert.Equal((210, 200, -10, 105, 60), (usage.Count!.Value, usage.MaxUsers!.Value, usage.Spare!.Value, usage.Percent!.Value, usage.Change!.Value));
        Assert.Equal(LicenseState.Over, usage.State);

        app.MaxUsers = null; // the limit removed: compare with the one recorded at the audit
        Assert.Equal(150, LicenseRules.Usage(app, [new UserAudit { AuditedOn = new DateOnly(2026, 7, 15), UserCount = 100, MaxUsers = 150 }]).MaxUsers);
    }
}

public sealed class BillingAndLicenseServiceTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly TestDbFactory _factory;
    private readonly PortfolioService _svc;

    public BillingAndLicenseServiceTests()
    {
        _connection.Open();
        _factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(_connection).Options);
        using (var db = _factory.CreateDbContext()) db.Database.Migrate();
        _svc = new PortfolioService(_factory);
    }

    public void Dispose() => _connection.Dispose();

    private Task<int> NewSowAsync() => _svc.SaveSowAsync(new SowDraft
    {
        ProjectName = "McCormick EDI", CustomerName = "McCormick", PreparedOn = new DateOnly(2026, 3, 12),
        Lines = [new() { Category = SowCostCategory.LaborEdi, Description = "Development", Quantity = 100, Unit = "hour", Rate = 150 }],
    });

    [Fact]
    public async Task Billing_entries_are_saved_edited_and_deleted_and_survive_saving_the_SOW()
    {
        var sowId = await NewSowAsync();
        var id = await _svc.SaveSowBillingAsync(new SowBillingDraft
        {
            SowId = sowId, BilledOn = new DateOnly(2026, 4, 30), Category = SowCostCategory.LaborEdi, Description = "Cleo, April", Hours = 40, Amount = 6_000, Reference = "INV-1",
        });
        await _svc.SaveSowBillingAsync(new SowBillingDraft { SowId = sowId, BilledOn = new DateOnly(2026, 5, 31), Category = SowCostCategory.LaborEdi, Description = "Cleo, May", Amount = 10_000 });

        // Saving the SOW replaces its cost lines but keeps the billing.
        await _svc.SaveSowAsync(SowDraft.From((await _svc.GetSowAsync(sowId))!));
        var sow = (await _svc.GetSowAsync(sowId))!;
        Assert.Equal(2, sow.Billing.Count);
        Assert.Equal(BudgetState.Over, SowBillingRules.Spend(sow, sow.Billing).State);

        var edit = SowBillingDraft.From(sow.Billing.Single(b => b.Id == id));
        edit.Amount = 4_000;
        await _svc.SaveSowBillingAsync(edit);
        sow = (await _svc.GetSowAsync(sowId))!;
        Assert.Equal(BudgetState.Near, SowBillingRules.Spend(sow, sow.Billing).State);
        Assert.Equal("Cleo, May", (await _svc.GetSowBillingAsync(sowId)).First().Description);

        await _svc.DeleteSowBillingAsync(id);
        Assert.Single(await _svc.GetSowBillingAsync(sowId));
        await _svc.DeleteSowAsync(sowId);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.SowBilling.CountAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveSowBillingAsync(new SowBillingDraft { SowId = sowId, Description = "x", Amount = 1 }));
    }

    private async Task<(int Product, int Project, int Qa, int Edi)> UploadedSowAsync(PortfolioService svc, RoadmapService roadmaps)
    {
        var product = (await roadmaps.CreateProductAsync("EDI", null, ScoringModel.Rice)).Id;
        var categories = await svc.GetDevCostCategoriesAsync();
        var (qa, edi) = (categories.Single(c => c.Name == "QA").Id, categories.Single(c => c.Name == "EDI").Id);
        var customer = await svc.SavePartnerAsync(new TradingPartnerDraft { Name = "Niagara", Type = PartnerType.Customer });
        var project = await svc.SaveDevProjectAsync(new DevProjectDraft
        {
            ProductId = product, Name = "Niagara EDI Phase 3", Status = DevStatus.InDevelopment, Reference = "Q-7", CustomerId = customer,
            Lines = [new DevCostLineDraft { CategoryId = edi, Hours = 200, Rate = 150 }, new DevCostLineDraft { CategoryId = qa, Hours = 20, Rate = 150 }],
        });
        await svc.SaveDocumentAsync(new DocumentDraft
        {
            Title = "Niagara EDI Phase 3 SOW", Category = DocumentCategory.Sow, Url = "https://kenco.sharepoint.com/sites/IT/SOWs/niagara.pdf",
            Target = new DocumentTarget(DocumentTargetKind.DevProject, project), ProductId = product, DocumentDate = new DateOnly(2026, 6, 1),
        });
        return (product, project, qa, edi);
    }

    [Fact]
    public async Task Uploaded_SOWs_are_billed_and_listed_with_SOWs_written_here()
    {
        var roadmaps = new RoadmapService(_factory);
        var (_, project, qa, edi) = await UploadedSowAsync(_svc, roadmaps);
        var target = BillingTarget.OfDevProject(project);
        await _svc.SaveSowBillingAsync(new SowBillingDraft
        {
            Target = target, CategoryKey = SowBillingRules.DevKey(edi), BilledOn = new DateOnly(2026, 7, 31), Description = "July hours", Hours = 180, Amount = 27_000,
        });
        await _svc.SaveSowBillingAsync(new SowBillingDraft
        {
            Target = target, CategoryKey = SowBillingRules.DevKey(qa), BilledOn = new DateOnly(2026, 8, 31), Description = "Testing", Hours = 30, Amount = 4_500,
        });
        await NewSowAsync();

        var sheet = (await _svc.GetBillingAsync(target))!;
        Assert.Equal("Niagara EDI Phase 3", sheet.Title);
        var spend = sheet.Spend(80);
        Assert.Equal((33_000m, 31_500m, BudgetState.Near), (spend.Budget, spend.Spent, spend.State));
        Assert.Equal(["QA"], spend.OverRows.Select(r => r.Label));
        Assert.Equal("Testing", sheet.Entries.First().Description);

        var register = await _svc.GetSowRegisterAsync();
        Assert.Equal(2, register.Count);
        var uploaded = register.Single(r => r.IsUploaded);
        Assert.Equal(("Q-7", "Niagara", "EDI", DevStatus.InDevelopment, 33_000m), (uploaded.Number, uploaded.CustomerName, uploaded.ProductName, uploaded.DevStatus!.Value, uploaded.OneTime));
        Assert.Equal(("Niagara EDI Phase 3 SOW", new DateOnly(2026, 6, 1)), (uploaded.Document!.Title, uploaded.Date));
        Assert.True(uploaded.IsSigned);
        Assert.Equal(31_500m, uploaded.Spend.Spent);
        Assert.Single(await _svc.GetSowRegisterAsync(uploaded.CustomerId));

        // Saving the project keeps its billing; a cost category that's been billed can't be deleted.
        await _svc.SaveDevProjectAsync(DevProjectDraft.From((await _svc.GetDevProjectAsync(project))!));
        Assert.Equal(2, (await _svc.GetBillingAsync(target))!.Entries.Count);
        var withoutQa = DevProjectDraft.From((await _svc.GetDevProjectAsync(project))!);
        withoutQa.Lines.RemoveAll(l => l.CategoryId == qa);
        await _svc.SaveDevProjectAsync(withoutQa);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.DeleteDevCostCategoryAsync(qa));
        Assert.Contains("billing", error.Message);

        // A billing entry can't move to another SOW, and needs a real cost category.
        var entry = SowBillingDraft.From(sheet.Entries.First());
        entry.Target = BillingTarget.OfSow(1);
        entry.CategoryKey = nameof(SowCostCategory.LaborEdi);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveSowBillingAsync(entry));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.SaveSowBillingAsync(new SowBillingDraft { Target = target, CategoryKey = "d999", Description = "x", Amount = 1 }));

        // Deleting the project deletes its billing; its SOW document stays.
        await _svc.DeleteDevProjectAsync(project);
        using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.SowBilling.CountAsync(b => b.DevProjectId != null));
        Assert.Null(await _svc.GetBillingAsync(target));
        Assert.Single(await _svc.GetSowRegisterAsync());
    }

    [Fact]
    public async Task Audits_record_the_limit_at_the_time_and_follow_the_application()
    {
        var wms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS", MaxUsers = 100 });
        var tms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "MercuryGate" });
        Assert.Equal(2, await _svc.RecordUserAuditsAsync(
        [
            new UserAuditDraft { ApplicationId = wms, AuditedOn = new DateOnly(2026, 1, 15), UserCount = 95 },
            new UserAuditDraft { ApplicationId = tms, AuditedOn = new DateOnly(2026, 1, 15), UserCount = 30, Note = " Q1 " },
        ]));
        await _svc.SetMaxUsersAsync(wms, 120);
        await _svc.RecordUserAuditsAsync([new UserAuditDraft { ApplicationId = wms, AuditedOn = new DateOnly(2026, 7, 15), UserCount = 125 }]);

        var audits = await _svc.GetUserAuditsAsync(wms);
        Assert.Equal([(125, 120), (95, 100)], audits.Select(a => (a.UserCount, a.MaxUsers!.Value)).ToList());
        var usage = await _svc.GetLicenseUsageAsync();
        Assert.Equal((LicenseState.Over, 30), (usage.Single(u => u.App.Id == wms).State, usage.Single(u => u.App.Id == wms).Change!.Value));
        Assert.Equal(LicenseState.NoLimit, usage.Single(u => u.App.Id == tms).State);
        Assert.Equal("Q1", (await _svc.GetUserAuditsAsync(tms)).Single().Note);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.RecordUserAuditsAsync([new UserAuditDraft { ApplicationId = wms, AuditedOn = default }]));

        await _svc.DeleteUserAuditAsync(audits[0].Id);
        Assert.Single(await _svc.GetUserAuditsAsync(wms));
    }

    [Fact]
    public async Task Backups_carry_billing_limits_and_audits()
    {
        var sowId = await NewSowAsync();
        await _svc.SaveSowBillingAsync(new SowBillingDraft { SowId = sowId, BilledOn = new DateOnly(2026, 4, 30), Category = SowCostCategory.LaborEdi, Description = "Cleo", Hours = 10, Amount = 1_500 });
        var (_, project, _, edi) = await UploadedSowAsync(_svc, new RoadmapService(_factory));
        await _svc.SaveSowBillingAsync(new SowBillingDraft
        {
            Target = BillingTarget.OfDevProject(project), CategoryKey = SowBillingRules.DevKey(edi), BilledOn = new DateOnly(2026, 7, 31), Description = "July", Amount = 900, Reference = "INV-9",
        });
        var wms = await _svc.SaveApplicationAsync(new ApplicationDraft { Name = "Synapse WMS", MaxUsers = 100 });
        await _svc.RecordUserAuditsAsync([new UserAuditDraft { ApplicationId = wms, AuditedOn = new DateOnly(2026, 1, 15), UserCount = 95 }]);
        var settings = SowSettingsDraft.From(await _svc.GetSowSettingsAsync());
        settings.BudgetWarnPercent = 75;
        await _svc.SaveSowSettingsAsync(settings);

        using var buffer = new MemoryStream((await _svc.ExportPortfolioAsync()).ToBytes());
        var file = PortfolioFile.Read(buffer);

        using var other = new SqliteConnection("DataSource=:memory:");
        other.Open();
        var factory = new TestDbFactory(new DbContextOptionsBuilder<RoadmapDbContext>().UseSqlite(other).Options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        var target = new PortfolioService(factory);
        await new RoadmapService(factory).CreateProductAsync("EDI", null, ScoringModel.Rice);
        await target.ImportPortfolioAsync(file, PortfolioImportMode.Restore);
        var restored = (await target.GetSowRegisterAsync()).Single(r => r.IsUploaded);
        var bill = (await target.GetBillingAsync(restored.Target))!.Entries.Single();
        Assert.Equal(("July", 900m, "INV-9", "EDI"), (bill.Description, bill.Amount, bill.Reference, bill.DevCategory!.Name));

        var sow = (await target.GetSowsAsync()).Single();
        Assert.Equal(("Cleo", 10m, 1_500m), (sow.Billing.Single().Description, sow.Billing.Single().Hours!.Value, sow.Billing.Single().Amount));
        Assert.Equal(75, (await target.GetSowSettingsAsync()).BudgetWarnPercent);
        var usage = (await target.GetLicenseUsageAsync()).Single();
        Assert.Equal((100, 95, LicenseState.Near), (usage.MaxUsers!.Value, usage.Count!.Value, usage.State));
    }

    private sealed class TestDbFactory(DbContextOptions<RoadmapDbContext> options) : IDbContextFactory<RoadmapDbContext>
    {
        public RoadmapDbContext CreateDbContext() => new(options);
    }
}
