
namespace SorteFederation.Builders.Data;

public static class DevelopmentSeed
{
    public static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> HrSeedLocks = new();
    private static readonly JsonSerializerOptions SeedJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record VacationTypeSeed(Guid Id, string Name, int? LeaveUnit, string? BackGroundColor,
        string? ForeGroundColor, bool? Payable, string? ResourceId, string? Descriptions, string? Icon);

    private sealed record VacationSettingSeed(Guid Id, string Name, int StartYear, int EndYear, int Unit, int UnitInMinutes);

    public static async Task SeedAsync(BuilderDbContext db, CancellationToken token = default)
    {
        if (await db.Applications.AnyAsync(x => x.TenantId == TenantId && x.Key == "sample-crm", token)) return;

        var application = new BuilderApplication
        {
            TenantId = TenantId,
            Key = "sample-crm",
            Name = "Sample CRM",
            Description = "Development-only sample application for Builders API testing."
        };
        var contact = new BuilderObject
        {
            TenantId = TenantId,
            ApplicationId = application.Id,
            Key = "contact",
            Name = "Contact"
        };
        foreach (var field in new[]
        {
            new BuilderField { TenantId = TenantId, ObjectId = contact.Id, Key = "firstName", Label = "First name", Type = BuilderFieldType.Text, Required = true, Searchable = true, SortOrder = 1 },
            new BuilderField { TenantId = TenantId, ObjectId = contact.Id, Key = "lastName", Label = "Last name", Type = BuilderFieldType.Text, Required = true, Searchable = true, SortOrder = 2 },
            new BuilderField { TenantId = TenantId, ObjectId = contact.Id, Key = "email", Label = "Email", Type = BuilderFieldType.Email, Required = true, Searchable = true, SortOrder = 3 },
            new BuilderField { TenantId = TenantId, ObjectId = contact.Id, Key = "status", Label = "Status", Type = BuilderFieldType.Choice, ConfigurationJson = "{\"options\":[\"lead\",\"customer\"]}", Searchable = true, SortOrder = 4 }
        }) contact.Fields.Add(field);
        contact.Forms.Add(new BuilderForm
        {
            TenantId = TenantId,
            ObjectId = contact.Id,
            Key = "default",
            Name = "Contact form",
            LayoutJson = "{\"columns\":2,\"fields\":[\"firstName\",\"lastName\",\"email\",\"status\"]}"
        });
        application.Objects.Add(contact);
        var workflow = new BuilderWorkflow
        {
            TenantId = TenantId,
            ApplicationId = application.Id,
            Key = "contact-review",
            Name = "Contact review",
            DefinitionJson = "{\"tasks\":[\"Review contact\",\"Approve contact\"]}"
        };
        var report = new BuilderReport
        {
            TenantId = TenantId,
            ApplicationId = application.Id,
            ObjectId = contact.Id,
            Key = "all-contacts",
            Name = "All contacts",
            DefinitionJson = "{\"columns\":[\"firstName\",\"lastName\",\"email\",\"status\"]}"
        };
        var dashboard = new BuilderDashboard
        {
            TenantId = TenantId,
            ApplicationId = application.Id,
            Key = "crm-overview",
            Name = "CRM overview"
        };
        dashboard.Widgets.Add(new BuilderDashboardWidget
        {
            TenantId = TenantId,
            DashboardId = dashboard.Id,
            Key = "contact-count",
            Type = "record-count",
            ConfigurationJson = $"{{\"objectId\":\"{contact.Id}\"}}",
            SortOrder = 1
        });
        var rule = new BuilderRule
        {
            TenantId = TenantId,
            ApplicationId = application.Id,
            Key = "lead-requires-email",
            Name = "Lead requires email",
            DefinitionJson = "{\"trigger\":\"record.created\",\"all\":[{\"field\":\"status\",\"operator\":\"eq\",\"value\":\"lead\"},{\"field\":\"email\",\"operator\":\"isnotnull\"}],\"actions\":[\"event.audit\"]}"
        };

        db.Applications.Add(application);
        db.Workflows.Add(workflow);
        db.Reports.Add(report);
        db.Dashboards.Add(dashboard);
        db.Rules.Add(rule);
        await db.SaveChangesAsync(token);
    }

    public static async Task SeedVacationSettingsData(BuilderDbContext db, Guid tenantId, CancellationToken token = default)
        => await WithHrSeedLock(tenantId, () => SeedVacationSettingsDataCore(db, tenantId, token), token);

    public static async Task SeedVacationTypesData(BuilderDbContext db, Guid tenantId, CancellationToken token = default)
        => await WithHrSeedLock(tenantId, () => SeedVacationTypesDataCore(db, tenantId, token), token);

    public static async Task SeedVacationDefaultsForTenant(BuilderDbContext db, Guid tenantId, CancellationToken token = default)
    {
        await WithHrSeedLock(tenantId, async () =>
        {
            await SeedVacationTypesDataCore(db, tenantId, token);
            await SeedVacationSettingsDataCore(db, tenantId, token);
        }, token);
    }

    private static async Task SeedVacationTypesDataCore(BuilderDbContext db, Guid tenantId, CancellationToken token)
    {
        var seed = ReadSeedData<VacationTypeSeed>("vacationtypes.json");
        var existingNames = await db.VacationsTypes.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.TenantId == tenantId).Select(item => item.Name).ToListAsync(token);
        var knownNames = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = seed.Where(item => !string.IsNullOrWhiteSpace(item.Name) && knownNames.Add(item.Name))
            .Select(item => new VacationsType
            {
                TenantId = tenantId,
                Name = item.Name,
                ResourceId = item.ResourceId ?? item.Id.ToString("D"),
                Payable = item.Name.StartsWith("Ücretsiz", StringComparison.OrdinalIgnoreCase) ? false : item.Payable ?? true,
                LeaveUnit = item.LeaveUnit,
                Descriptions = item.Descriptions ?? string.Empty,
                BackGroundColor = item.BackGroundColor ?? string.Empty,
                ForeGroundColor = item.ForeGroundColor ?? string.Empty,
                Icon = item.Icon ?? string.Empty,
                RecordState = RecordState.Active
            }).ToArray();

        if (missing.Length == 0) return;
        db.VacationsTypes.AddRange(missing);
        await db.SaveChangesAsync(token);
    }

    private static async Task SeedVacationSettingsDataCore(BuilderDbContext db, Guid tenantId, CancellationToken token)
    {
        var seed = ReadSeedData<VacationSettingSeed>("vacationtsettings.json");

        var existingNames = await db.VacationSettings.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.TenantId == tenantId).Select(item => item.Name).ToListAsync(token);

        var knownNames = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = seed.Where(item => !string.IsNullOrWhiteSpace(item.Name) && knownNames.Add(item.Name))
            .Select(item => new VacationSetting
            {
                TenantId = tenantId,
                Name = item.Name,
                StartYear = item.StartYear,
                EndYear = item.EndYear,
                Unit = item.Unit,
                UnitInMinutes = item.UnitInMinutes,
                RecordState = RecordState.Active
            }).ToArray();

        if (missing.Length == 0) return;
        db.VacationSettings.AddRange(missing);
        await db.SaveChangesAsync(token);
    }

    private static async Task WithHrSeedLock(Guid tenantId, Func<Task> seed, CancellationToken token)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("A tenant ID is required to seed HR defaults.", nameof(tenantId));
        var tenantLock = HrSeedLocks.GetOrAdd(tenantId, static _ => new SemaphoreSlim(1, 1));
        await tenantLock.WaitAsync(token);
        try { await seed(); }
        finally { tenantLock.Release(); }
    }

    private static List<T> ReadSeedData<T>(string fileName)
    {
        var resourceName = $"SorteFederation.Builders.Data.Seed.{fileName}";
    
        using var stream = typeof(DevelopmentSeed).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded HR seed resource '{resourceName}' was not found.");

        return JsonSerializer.Deserialize<List<T>>(stream, SeedJsonOptions)
            ?? throw new InvalidOperationException($"HR seed resource '{resourceName}' contains no valid data.");
    }

}
