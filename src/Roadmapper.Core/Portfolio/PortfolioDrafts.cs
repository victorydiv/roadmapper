namespace Roadmapper.Core.Portfolio;

// Detached, editable copies of portfolio records, so the UI never binds to tracked entities (same idea as ItemDraft).
// Validate() returns a user-facing message or null; ApplyTo() copies cleaned values onto an entity.

internal static class DraftText
{
    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public class ContactDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Title { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int? VendorId { get; set; }
    public int? TradingPartnerId { get; set; }
    public string? Department { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public bool IsNew => Id == 0;
    public bool IsInternal => VendorId is null && TradingPartnerId is null;

    /// <summary>The company as one select value: "" internal, "v{id}" a vendor, "p{id}" a trading partner.</summary>
    public string CompanyKey
    {
        get => VendorId is { } v ? $"v{v}" : TradingPartnerId is { } p ? $"p{p}" : "";
        set
        {
            static int? IdOf(string k) => k.Length > 1 && int.TryParse(k.AsSpan(1), out var id) ? id : null;
            var key = value ?? "";
            VendorId = key.StartsWith('v') ? IdOf(key) : null;
            TradingPartnerId = key.StartsWith('p') ? IdOf(key) : null;
        }
    }

    public static ContactDraft From(Contact c) => new()
    {
        Id = c.Id, Name = c.Name, Title = c.Title, Email = c.Email, Phone = c.Phone, VendorId = c.VendorId,
        TradingPartnerId = c.TradingPartnerId, Department = c.Department, Notes = c.Notes, IsActive = c.IsActive,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (DraftText.Clean(Email) is { } e && (!e.Contains('@') || e.Contains(' '))) return "That email address doesn't look right.";
        if (VendorId is not null && TradingPartnerId is not null) return "A person works for a vendor or a trading partner, not both.";
        return null;
    }

    public void ApplyTo(Contact c)
    {
        c.Name = Name.Trim();
        c.Title = DraftText.Clean(Title);
        c.Email = DraftText.Clean(Email);
        c.Phone = DraftText.Clean(Phone);
        c.VendorId = VendorId;
        c.TradingPartnerId = TradingPartnerId;
        // Department describes internal staff only.
        c.Department = IsInternal ? DraftText.Clean(Department) : null;
        c.Notes = DraftText.Clean(Notes);
        c.IsActive = IsActive;
    }
}

public class VendorDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Website { get; set; }
    public int? AccountManagerId { get; set; }
    public int? TechnicalContactId { get; set; }
    public string? SupportPortalUrl { get; set; }
    public string? SupportPhone { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public static VendorDraft From(Vendor v) => new()
    {
        Id = v.Id, Name = v.Name, Website = v.Website, AccountManagerId = v.AccountManagerId,
        TechnicalContactId = v.TechnicalContactId, SupportPortalUrl = v.SupportPortalUrl, SupportPhone = v.SupportPhone, Notes = v.Notes,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Vendor name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        return null;
    }

    public void ApplyTo(Vendor v)
    {
        v.Name = Name.Trim();
        v.Website = DraftText.Clean(Website);
        v.AccountManagerId = AccountManagerId;
        v.TechnicalContactId = TechnicalContactId;
        v.SupportPortalUrl = DraftText.Clean(SupportPortalUrl);
        v.SupportPhone = DraftText.Clean(SupportPhone);
        v.Notes = DraftText.Clean(Notes);
    }
}

public class ContractDraft
{
    public int Id { get; set; }
    public int VendorId { get; set; }
    public string Name { get; set; } = "";
    public string? ContractNumber { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateOnly? RenewalDate { get; set; }
    public int? NoticePeriodDays { get; set; }
    public bool AutoRenews { get; set; }
    public decimal? AnnualValue { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public static ContractDraft New(int vendorId) => new() { VendorId = vendorId };

    public static ContractDraft From(Contract c) => new()
    {
        Id = c.Id, VendorId = c.VendorId, Name = c.Name, ContractNumber = c.ContractNumber, StartDate = c.StartDate,
        EndDate = c.EndDate, RenewalDate = c.RenewalDate, NoticePeriodDays = c.NoticePeriodDays, AutoRenews = c.AutoRenews,
        AnnualValue = c.AnnualValue, Notes = c.Notes,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Contract name is required.";
        if (StartDate is { } s && EndDate is { } e && e < s) return "End date can't be before the start date.";
        if (NoticePeriodDays is < 0) return "Notice period can't be negative.";
        if (AnnualValue is < 0) return "Annual value can't be negative.";
        return null;
    }

    public void ApplyTo(Contract c)
    {
        c.Name = Name.Trim();
        c.ContractNumber = DraftText.Clean(ContractNumber);
        c.StartDate = StartDate;
        c.EndDate = EndDate;
        c.RenewalDate = RenewalDate;
        c.NoticePeriodDays = NoticePeriodDays;
        c.AutoRenews = AutoRenews;
        c.AnnualValue = AnnualValue;
        c.Notes = DraftText.Clean(Notes);
    }
}

public class ApplicationDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Url { get; set; }
    public AppCategory Category { get; set; } = AppCategory.Other;
    public int? VendorId { get; set; }
    public int? ContractId { get; set; }
    public int? ProductId { get; set; }
    public int? BusinessOwnerId { get; set; }
    public int? TechnicalOwnerId { get; set; }
    public Criticality Criticality { get; set; } = Criticality.Tier2;
    public LifecycleStatus Status { get; set; } = LifecycleStatus.Active;
    public Hosting Hosting { get; set; } = Hosting.SaaS;
    public decimal? AnnualCost { get; set; }
    public int? MaxUsers { get; set; }
    public int? BusinessFit { get; set; }
    public int? TechnicalFit { get; set; }
    public DateOnly? GoLiveDate { get; set; }
    public DateOnly? RetireDate { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    /// <summary>Trimmed, blank as null, and "https://" added when no scheme is typed ("wms.example.com").</summary>
    public static string? NormalizedUrl(string? url)
    {
        var u = url?.Trim();
        if (string.IsNullOrEmpty(u)) return null;
        return u.Contains("://") ? u : "https://" + u;
    }

    public static ApplicationDraft From(Application a) => new()
    {
        Id = a.Id, Name = a.Name, Description = a.Description, Url = a.Url, Category = a.Category, VendorId = a.VendorId,
        ContractId = a.ContractId, ProductId = a.ProductId, BusinessOwnerId = a.BusinessOwnerId, TechnicalOwnerId = a.TechnicalOwnerId,
        Criticality = a.Criticality, Status = a.Status, Hosting = a.Hosting, AnnualCost = a.AnnualCost, MaxUsers = a.MaxUsers,
        BusinessFit = a.BusinessFit, TechnicalFit = a.TechnicalFit, GoLiveDate = a.GoLiveDate, RetireDate = a.RetireDate, Notes = a.Notes,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Application name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (NormalizedUrl(Url) is { } u && (u.Length > ExternalLinks.MaxUrlLength || !ExternalLinks.IsWebUrl(u)))
            return "The URL must be a web address, e.g. https://wms.example.com.";
        if (BusinessFit is < 1 or > 5 || TechnicalFit is < 1 or > 5) return "Fit scores go from 1 to 5.";
        if (AnnualCost is < 0) return "Annual cost can't be negative.";
        if (MaxUsers is < 0 or > LicenseRules.MaxUsersLimit) return "Max users must be between 0 and 10,000,000.";
        if (GoLiveDate is { } g && RetireDate is { } r && r < g) return "Retire date can't be before the go-live date.";
        if (ContractId is not null && VendorId is null) return "Choose the vendor before choosing a contract.";
        return null;
    }

    public void ApplyTo(Application a)
    {
        a.Name = Name.Trim();
        a.Description = DraftText.Clean(Description);
        a.Url = NormalizedUrl(Url);
        a.Category = Category;
        a.VendorId = VendorId;
        a.ContractId = VendorId is null ? null : ContractId;
        a.ProductId = ProductId;
        a.BusinessOwnerId = BusinessOwnerId;
        a.TechnicalOwnerId = TechnicalOwnerId;
        a.Criticality = Criticality;
        a.Status = Status;
        a.Hosting = Hosting;
        a.AnnualCost = AnnualCost;
        a.MaxUsers = MaxUsers;
        a.BusinessFit = BusinessFit;
        a.TechnicalFit = TechnicalFit;
        a.GoLiveDate = GoLiveDate;
        a.RetireDate = RetireDate;
        a.Notes = DraftText.Clean(Notes);
    }
}

public class IntegrationDraft
{
    public int Id { get; set; }
    /// <summary>Optional: when blank the service names it "Source → Target".</summary>
    public string? Name { get; set; }
    public int? SourceApplicationId { get; set; }
    public int? SourcePartnerId { get; set; }
    public int? TargetApplicationId { get; set; }
    public int? TargetPartnerId { get; set; }
    public int? ViaApplicationId { get; set; }
    public IntegrationType Type { get; set; } = IntegrationType.API;
    public FlowDirection Direction { get; set; } = FlowDirection.OneWay;
    public IntegrationFrequency Frequency { get; set; } = IntegrationFrequency.RealTime;
    public string? MessageFormat { get; set; }
    public string BusinessPurpose { get; set; } = "";
    public Criticality Criticality { get; set; } = Criticality.Tier2;
    public int? OwnerId { get; set; }
    public LifecycleStatus Status { get; set; } = LifecycleStatus.Active;
    public DateOnly? LastReviewDate { get; set; }
    public int ReviewIntervalMonths { get; set; } = 12;
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public NodeRef? Source => SourceApplicationId is null && SourcePartnerId is null ? null : NodeRef.Of(SourceApplicationId, SourcePartnerId);
    public NodeRef? Target => TargetApplicationId is null && TargetPartnerId is null ? null : NodeRef.Of(TargetApplicationId, TargetPartnerId);

    /// <summary>The source as one select value ("a12" application, "p3" partner, "" none).</summary>
    public string SourceKey
    {
        get => Source?.Key ?? "";
        set => (SourceApplicationId, SourcePartnerId) = Split(NodeRef.Parse(value));
    }

    /// <summary>The target as one select value ("a12" application, "p3" partner, "" none).</summary>
    public string TargetKey
    {
        get => Target?.Key ?? "";
        set => (TargetApplicationId, TargetPartnerId) = Split(NodeRef.Parse(value));
    }

    private static (int? App, int? Partner) Split(NodeRef? node) => node switch
    {
        { IsPartner: true } n => (null, n.Id),
        { } n => (n.Id, null),
        _ => (null, null),
    };

    public static IntegrationDraft From(Integration i) => new()
    {
        Id = i.Id, Name = i.Name, SourceApplicationId = i.SourceApplicationId, SourcePartnerId = i.SourcePartnerId,
        TargetApplicationId = i.TargetApplicationId, TargetPartnerId = i.TargetPartnerId,
        ViaApplicationId = i.ViaApplicationId, Type = i.Type, Direction = i.Direction, Frequency = i.Frequency,
        MessageFormat = i.MessageFormat, BusinessPurpose = i.BusinessPurpose, Criticality = i.Criticality, OwnerId = i.OwnerId,
        Status = i.Status, LastReviewDate = i.LastReviewDate, ReviewIntervalMonths = i.ReviewIntervalMonths, Notes = i.Notes,
    };

    public string? Validate()
    {
        if (Source is not { } source || Target is not { } target) return "Choose both the source and the target.";
        if ((SourceApplicationId is not null && SourcePartnerId is not null) || (TargetApplicationId is not null && TargetPartnerId is not null))
            return "Each end is either an application or a trading partner.";
        if (source == target) return "Source and target must be different.";
        if (source.IsPartner && target.IsPartner) return "At least one end must be one of your applications.";
        if (ViaApplicationId is { } via && (via == SourceApplicationId || via == TargetApplicationId))
            return "The “via” application must be different from the source and target.";
        if (string.IsNullOrWhiteSpace(BusinessPurpose)) return "Describe the business purpose: what the flow is for.";
        if (Name?.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (ReviewIntervalMonths is < 1 or > 60) return "Review interval must be between 1 and 60 months.";
        if (Status == LifecycleStatus.Evaluating) return "Evaluating is for applications being considered, not integrations. Use Planned.";
        return null;
    }

    public void ApplyTo(Integration i, string name)
    {
        i.Name = name;
        i.SourceApplicationId = SourceApplicationId;
        i.SourcePartnerId = SourcePartnerId;
        i.TargetApplicationId = TargetApplicationId;
        i.TargetPartnerId = TargetPartnerId;
        i.ViaApplicationId = ViaApplicationId;
        i.Type = Type;
        i.Direction = Direction;
        i.Frequency = Frequency;
        i.MessageFormat = DraftText.Clean(MessageFormat);
        i.BusinessPurpose = BusinessPurpose.Trim();
        i.Criticality = Criticality;
        i.OwnerId = OwnerId;
        i.Status = Status;
        i.LastReviewDate = LastReviewDate;
        i.ReviewIntervalMonths = ReviewIntervalMonths;
        i.Notes = DraftText.Clean(Notes);
    }
}

public class RiskDraft
{
    public int Id { get; set; }
    public int IntegrationId { get; set; }
    public string Description { get; set; } = "";
    public int Likelihood { get; set; } = 3;
    public int Impact { get; set; } = 3;
    public string? Mitigation { get; set; }
    public RiskStatus Status { get; set; } = RiskStatus.Open;
    public int? OwnerId { get; set; }
    public DateOnly? RaisedOn { get; set; }

    public bool IsNew => Id == 0;
    public int Score => Likelihood * Impact;

    public static RiskDraft New(int integrationId, DateOnly today) => new() { IntegrationId = integrationId, RaisedOn = today };

    public static RiskDraft From(IntegrationRisk r) => new()
    {
        Id = r.Id, IntegrationId = r.IntegrationId, Description = r.Description, Likelihood = r.Likelihood, Impact = r.Impact,
        Mitigation = r.Mitigation, Status = r.Status, OwnerId = r.OwnerId, RaisedOn = r.RaisedOn,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Description)) return "Describe the risk.";
        if (Description.Trim().Length > 1000) return "Description can be at most 1000 characters.";
        if (Likelihood is < 1 or > 5 || Impact is < 1 or > 5) return "Likelihood and impact go from 1 to 5.";
        return null;
    }

    public void ApplyTo(IntegrationRisk r)
    {
        r.Description = Description.Trim();
        r.Likelihood = Likelihood;
        r.Impact = Impact;
        r.Mitigation = DraftText.Clean(Mitigation);
        r.Status = Status;
        r.OwnerId = OwnerId;
        r.RaisedOn = RaisedOn;
    }
}

public class TradingPartnerDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public PartnerType Type { get; set; } = PartnerType.Customer;
    public PartnerStatus Status { get; set; } = PartnerStatus.Active;
    public PartnerImportance Importance { get; set; } = PartnerImportance.Standard;
    public string? AccountCode { get; set; }
    public string? EdiQualifier { get; set; }
    public string? EdiId { get; set; }
    public string? GsId { get; set; }
    public int? RelationshipOwnerId { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public static TradingPartnerDraft From(TradingPartner p) => new()
    {
        Id = p.Id, Name = p.Name, Type = p.Type, Status = p.Status, Importance = p.Importance, AccountCode = p.AccountCode,
        EdiQualifier = p.EdiQualifier, EdiId = p.EdiId, GsId = p.GsId, RelationshipOwnerId = p.RelationshipOwnerId, Notes = p.Notes,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (AccountCode?.Trim().Length > 100) return "Account code can be at most 100 characters.";
        if (DraftText.Clean(EdiQualifier) is { Length: > 2 }) return "The EDI ID qualifier is 2 characters, e.g. 01, 12 or ZZ.";
        if (EdiId?.Trim().Length > 35 || GsId?.Trim().Length > 35) return "EDI IDs can be at most 35 characters.";
        if (DraftText.Clean(EdiQualifier) is not null && DraftText.Clean(EdiId) is null) return "Enter the EDI ID that goes with the qualifier.";
        return null;
    }

    public void ApplyTo(TradingPartner p)
    {
        p.Name = Name.Trim();
        p.Type = Type;
        p.Status = Status;
        p.Importance = Importance;
        p.AccountCode = DraftText.Clean(AccountCode);
        p.EdiQualifier = DraftText.Clean(EdiQualifier)?.ToUpperInvariant();
        p.EdiId = DraftText.Clean(EdiId);
        p.GsId = DraftText.Clean(GsId);
        p.RelationshipOwnerId = RelationshipOwnerId;
        p.Notes = DraftText.Clean(Notes);
    }
}

public class ProcessDraft
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public ProcessDomain Domain { get; set; } = ProcessDomain.Other;
    public int? ProcessOwnerId { get; set; }
    public int? ParentProcessId { get; set; }

    public bool IsNew => Id == 0;

    public static ProcessDraft From(BusinessProcess p) => new()
    {
        Id = p.Id, Name = p.Name, Description = p.Description, Domain = p.Domain, ProcessOwnerId = p.ProcessOwnerId,
        ParentProcessId = p.ParentProcessId,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Process name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (Description?.Trim().Length > PortfolioRules.MaxNotesLength) return $"Description can be at most {PortfolioRules.MaxNotesLength} characters.";
        if (!IsNew && ParentProcessId == Id) return "A process can't be its own parent.";
        return null;
    }

    public void ApplyTo(BusinessProcess p)
    {
        p.Name = Name.Trim();
        p.Description = DraftText.Clean(Description);
        p.Domain = Domain;
        p.ProcessOwnerId = ProcessOwnerId;
        p.ParentProcessId = ParentProcessId;
    }
}

public class PainPointDraft
{
    public int Id { get; set; }
    public int ProcessId { get; set; }
    public string Description { get; set; } = "";
    public PainSeverity Severity { get; set; } = PainSeverity.Medium;
    public int? ApplicationId { get; set; }
    public int? AddressedByItemId { get; set; }
    public PainPointStatus Status { get; set; } = PainPointStatus.Open;

    public bool IsNew => Id == 0;

    public static PainPointDraft New(int processId) => new() { ProcessId = processId };

    public static PainPointDraft From(ProcessPainPoint p) => new()
    {
        Id = p.Id, ProcessId = p.ProcessId, Description = p.Description, Severity = p.Severity, ApplicationId = p.ApplicationId,
        AddressedByItemId = p.AddressedByItemId, Status = p.Status,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Description)) return "Describe the pain point.";
        if (Description.Trim().Length > 1000) return "Description can be at most 1000 characters.";
        return null;
    }

    public void ApplyTo(ProcessPainPoint p)
    {
        p.Description = Description.Trim();
        p.Severity = Severity;
        p.ApplicationId = ApplicationId;
        p.AddressedByItemId = AddressedByItemId;
        p.Status = Status;
    }
}

public class KpiDraft
{
    public int Id { get; set; }
    public int ProcessId { get; set; }
    public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public KpiDirection Direction { get; set; } = KpiDirection.HigherIsBetter;
    public decimal? Baseline { get; set; }
    public decimal? Target { get; set; }
    public decimal? Current { get; set; }
    public DateOnly? MeasuredOn { get; set; }

    public bool IsNew => Id == 0;

    public static KpiDraft New(int processId) => new() { ProcessId = processId };

    public static KpiDraft From(ProcessKpi k) => new()
    {
        Id = k.Id, ProcessId = k.ProcessId, Name = k.Name, Unit = k.Unit, Direction = k.Direction, Baseline = k.Baseline,
        Target = k.Target, Current = k.Current, MeasuredOn = k.MeasuredOn,
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "KPI name is required.";
        if (Name.Trim().Length > PortfolioRules.MaxNameLength) return $"Name can be at most {PortfolioRules.MaxNameLength} characters.";
        if (Unit?.Trim().Length > 30) return "Unit can be at most 30 characters.";
        if (Baseline is { } b && Target is { } t)
        {
            if (Direction == KpiDirection.HigherIsBetter && t < b) return "For a higher-is-better KPI the target should be above the baseline.";
            if (Direction == KpiDirection.LowerIsBetter && t > b) return "For a lower-is-better KPI the target should be below the baseline.";
        }
        return null;
    }

    public void ApplyTo(ProcessKpi k)
    {
        k.Name = Name.Trim();
        k.Unit = DraftText.Clean(Unit);
        k.Direction = Direction;
        k.Baseline = Baseline;
        k.Target = Target;
        k.Current = Current;
        k.MeasuredOn = Current is null ? null : MeasuredOn;
    }
}

public class BenefitDraft
{
    public int Id { get; set; }
    public int RoadmapItemId { get; set; }
    public int? ApplicationId { get; set; }
    public int? KpiId { get; set; }
    public BenefitCategory Category { get; set; } = BenefitCategory.CostSavings;
    public string Description { get; set; } = "";
    public BenefitUnit Unit { get; set; } = BenefitUnit.USD;
    public decimal? ExpectedValue { get; set; }
    public DateOnly? ExpectedBy { get; set; }
    public decimal? Baseline { get; set; }
    public string? Notes { get; set; }

    public bool IsNew => Id == 0;

    public static BenefitDraft From(Benefit b) => new()
    {
        Id = b.Id, RoadmapItemId = b.RoadmapItemId, ApplicationId = b.ApplicationId, KpiId = b.KpiId, Category = b.Category,
        Description = b.Description, Unit = b.Unit, ExpectedValue = b.ExpectedValue, ExpectedBy = b.ExpectedBy, Baseline = b.Baseline, Notes = b.Notes,
    };

    public string? Validate()
    {
        if (RoadmapItemId == 0) return "Choose the roadmap item that delivers this benefit.";
        if (string.IsNullOrWhiteSpace(Description)) return "Describe the benefit.";
        if (Description.Trim().Length > 1000) return "Description can be at most 1000 characters.";
        if (Notes?.Trim().Length > 2000) return "Notes can be at most 2000 characters.";
        if (Baseline is { } b && ExpectedValue is { } e && b == e) return "The expected value must differ from the baseline.";
        if (Baseline is null && ExpectedValue is < 0) return "The expected value can't be negative. To track a reduction, enter a baseline.";
        return null;
    }

    public void ApplyTo(Benefit b)
    {
        b.RoadmapItemId = RoadmapItemId;
        b.ApplicationId = ApplicationId;
        b.KpiId = KpiId;
        b.Category = Category;
        b.Description = Description.Trim();
        b.Unit = Unit;
        b.ExpectedValue = ExpectedValue;
        b.ExpectedBy = ExpectedBy;
        b.Baseline = Baseline;
        b.Notes = DraftText.Clean(Notes);
    }
}

public class AlternativeDraft
{
    public string Option { get; set; } = "";
    public string? Pros { get; set; }
    public string? Cons { get; set; }
    public string? WhyRejected { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Option) && string.IsNullOrWhiteSpace(Pros)
        && string.IsNullOrWhiteSpace(Cons) && string.IsNullOrWhiteSpace(WhyRejected);
}

public class DecisionDraft
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public DateOnly DecidedOn { get; set; }
    public DecisionStatus Status { get; set; } = DecisionStatus.Decided;
    public string? Context { get; set; }
    public string DecisionText { get; set; } = "";
    public string? Outcome { get; set; }
    public string? DecidedBy { get; set; }
    public int? SupersededById { get; set; }
    /// <summary>Options considered, in order. Blank rows are dropped on save.</summary>
    public List<AlternativeDraft> Alternatives { get; set; } = new();

    public bool IsNew => Id == 0;

    public static DecisionDraft New(DateOnly today) => new() { DecidedOn = today };

    public static DecisionDraft From(Decision d) => new()
    {
        Id = d.Id, Title = d.Title, DecidedOn = d.DecidedOn, Status = d.Status, Context = d.Context, DecisionText = d.DecisionText,
        Outcome = d.Outcome, DecidedBy = d.DecidedBy, SupersededById = d.SupersededById,
        Alternatives = d.Alternatives.OrderBy(a => a.SortOrder)
            .Select(a => new AlternativeDraft { Option = a.Option, Pros = a.Pros, Cons = a.Cons, WhyRejected = a.WhyRejected }).ToList(),
    };

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Title)) return "Give the decision a title.";
        if (Title.Trim().Length > 300) return "Title can be at most 300 characters.";
        if (string.IsNullOrWhiteSpace(DecisionText)) return "Say what was decided.";
        if (DecisionText.Trim().Length > PortfolioRules.MaxNotesLength || Context?.Trim().Length > PortfolioRules.MaxNotesLength
            || Outcome?.Trim().Length > PortfolioRules.MaxNotesLength)
            return $"Context, decision and outcome can be at most {PortfolioRules.MaxNotesLength} characters each.";
        if (DecidedBy?.Trim().Length > PortfolioRules.MaxNameLength) return $"Decided by can be at most {PortfolioRules.MaxNameLength} characters.";
        if (Alternatives.Any(a => !a.IsBlank && string.IsNullOrWhiteSpace(a.Option))) return "Name each alternative, or clear the row.";
        if (Alternatives.Any(a => a.Option?.Trim().Length > 500)) return "An alternative's name can be at most 500 characters.";
        if (Alternatives.Any(a => a.Pros?.Trim().Length > 2000 || a.Cons?.Trim().Length > 2000 || a.WhyRejected?.Trim().Length > 2000))
            return "Pros, cons and why rejected can be at most 2000 characters each.";
        if (SupersededById is not null && !IsNew && SupersededById == Id) return "A decision can't supersede itself.";
        if (SupersededById is not null && Status != DecisionStatus.Superseded) return "Only a superseded decision has a replacement. Set the status to Superseded, or clear “Superseded by”.";
        return null;
    }

    public void ApplyTo(Decision d)
    {
        d.Title = Title.Trim();
        d.DecidedOn = DecidedOn;
        d.Status = Status;
        d.Context = DraftText.Clean(Context);
        d.DecisionText = DecisionText.Trim();
        d.Outcome = DraftText.Clean(Outcome);
        d.DecidedBy = DraftText.Clean(DecidedBy);
        d.SupersededById = SupersededById;
    }
}
