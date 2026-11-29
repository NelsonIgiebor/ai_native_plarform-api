namespace SorteFederation.Builders.Endpoints.Hr;

public sealed record HrSaveRequest(Guid TenantId, JsonElement Values);
public sealed record HrDataRow(Guid Id, Guid TenantId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version, IReadOnlyDictionary<string, object?> Values);
public sealed record HrLookupItem(Guid Id, string Label);
public sealed record HrLookups(IReadOnlyList<HrLookupItem> Departments, IReadOnlyList<HrLookupItem> Personnel,
    IReadOnlyList<HrLookupItem> JobTitles, IReadOnlyList<HrLookupItem> Schedules,
    IReadOnlyList<HrLookupItem> VacationTypes, IReadOnlyList<HrLookupItem> Vacations);

public sealed class HrManagementEndpoints : IAppEndPoints
{
    private sealed record Field(string Key, string Type, bool Required = false, int MaxLength = 0);

    private static readonly JsonSerializerOptions InputJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/hr").RequireAuthorization().WithTags("HR data entry");

        group.MapGet("/lookups", async (Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!CanManage(user, tenantId)) return Results.Forbid();

            // The authenticated tenant gets the standard vacation catalog the first
            // time HR data is requested. Seeding is tenant-scoped and idempotent.
            await DevelopmentSeed.SeedVacationDefaultsForTenant(db, tenantId, token);

            var departments = await db.Departments.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderBy(x => x.Name).Select(x => new HrLookupItem(x.Id, x.Name)).Take(500).ToListAsync(token);

            var personnel = await db.Personnels.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderBy(x => x.Name).Select(x => new HrLookupItem(x.Id, x.Name)).Take(1000).ToListAsync(token);

            var jobTitles = await db.JobTitles.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderBy(x => x.Name).Select(x => new HrLookupItem(x.Id, x.Name)).Take(500).ToListAsync(token);

            var schedules = await db.Schedules.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderBy(x => x.Title).Select(x => new HrLookupItem(x.Id, x.Title)).Take(500).ToListAsync(token);

            var vacationTypes = await db.VacationsTypes.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderBy(x => x.Name).Select(x => new HrLookupItem(x.Id, x.Name)).Take(500).ToListAsync(token);

            var vacations = await db.Vacations.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active)
                .OrderByDescending(x => x.CreatedAt).Select(x => new HrLookupItem(x.Id, x.Descriptions ?? x.Id.ToString())).Take(1000).ToListAsync(token);

            return Results.Ok(new HrLookups(departments, personnel, jobTitles, schedules, vacationTypes, vacations));
        });

        MapResource<Department>(group, "departments",
            [new("code", "text", true, 80), new("name", "text", true, 160), new("managerId", "reference"),
             new("emailAddress", "stringArray"), new("excludeFromTracking", "boolean"), new("sendDailyDurationEmail", "boolean"),
             new("parentId", "reference"), new("managerName", "text", false, 160), new("shiftMethodology", "enum")],
            async (db, tenantId, item, _, token) =>
            {
                if (item.ParentId == item.Id && item.Id != Guid.Empty) return "A department cannot be its own parent.";
                if (item.ParentId is Guid parent && !await db.Departments.AnyAsync(x => x.Id == parent && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected parent department was not found.";
                if (item.ManagerId is Guid manager && !await db.Personnels.AnyAsync(x => x.Id == manager && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected manager was not found.";
                return await db.Departments.AnyAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.Code == item.Code && x.Id != item.Id, token) ? "A department with this code already exists." : null;
            });

        MapResource<DepartmentShift>(group, "department-shifts",
            [new("departmentId", "reference", true), new("staffCollarType", "enum"), new("scheduleId", "reference"),
             new("monday", "boolean"), new("tuesday", "boolean"), new("wednesday", "boolean"), new("thursday", "boolean"),
             new("friday", "boolean"), new("saturday", "boolean"), new("sunday", "boolean")],
            async (db, tenantId, item, _, token) =>
            {
                if (item.DepartmentId is not Guid department || !await db.Departments.AnyAsync(x => x.Id == department && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "Choose an active department.";
                if (item.ScheduleId is Guid schedule && !await db.Schedules.AnyAsync(x => x.Id == schedule && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected schedule was not found.";
                return null;
            });

        MapResource<JobTitle>(group, "job-titles",
            [new("name", "text", true, 160), new("code", "text", true, 80), new("shortName", "text", false, 80),
             new("departmentId", "reference"), new("jobSpecifications", "textarea", false, 4000),
             new("excludeFromTracking", "boolean"), new("excludeFromDailyMail", "boolean"), new("applyPenalty", "boolean"), new("applyScore", "boolean")],
            async (db, tenantId, item, _, token) =>
            {
                if (item.DepartmentId is Guid department && !await db.Departments.AnyAsync(x => x.Id == department && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected department was not found.";
                return await db.JobTitles.AnyAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.Code == item.Code && x.Id != item.Id, token) ? "A job title with this code already exists." : null;
            });

        MapResource<Personnel>(group, "personnel",
            [new("name", "text", true, 200), new("code", "text", false, 120), new("personnelCode", "text", true, 80),
             new("hiredDate", "date"), new("alwaysAllowAccess", "boolean"), new("dateOfBirth", "date"),
             new("departmentId", "reference"), new("jobTitleId", "reference"), new("blackListedDate", "date"),
             new("managerId", "reference"), new("emailAddress", "text", false, 320), new("allowMobileAccess", "boolean"),
             new("photoUrl", "text", false, 2048), new("jobTerminationNote", "textarea", false, 2000),
             new("vacationApprovalList", "stringArray"), new("advanceApprovalList", "stringArray"),
             new("telephoneNo", "text", false, 80), new("staffCollarType", "enum"), new("placeOfBirth", "text", false, 160),
             new("homeAddress", "textarea", false, 2000)],
            async (db, tenantId, item, _, token) =>
            {
                if (item.DepartmentId is Guid department && !await db.Departments.AnyAsync(x => x.Id == department && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected department was not found.";
                if (item.JobTitleId is Guid title && !await db.JobTitles.AnyAsync(x => x.Id == title && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected job title was not found.";
                if (item.ManagerId is Guid manager && !await db.Personnels.AnyAsync(x => x.Id == manager && x.TenantId == tenantId && x.RecordState == RecordState.Active && x.Id != item.Id, token)) return "The selected manager was not found.";
                return await db.Personnels.AnyAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.PersonnelCode == item.PersonnelCode && x.Id != item.Id, token) ? "A personnel record with this personnel code already exists." : null;
            });

        MapResource<Schedule>(group, "schedules",
            [new("title", "text", true, 160), new("start", "date", true), new("startTime", "time", true), new("endTime", "time", true),
             new("end", "date"), new("lunchStart", "time"), new("lunchEnd", "time"), new("latenessPenalty", "number"),
             new("latenessTolerance", "number"), new("description", "textarea", false, 2000), new("color", "text", false, 32),
             new("icon", "text", false, 100), new("allDay", "boolean"), new("repeat", "boolean"),
             new("forParticipantsGenerateQrCode", "boolean"), new("repeatType", "enum"), new("repeatEvery", "number"),
             new("repeatOn", "stringArray"), new("repeatEnd", "number"), new("repeatEndType", "enum"),
             new("repeatEndOnDate", "date"), new("repeatEndAfter", "number"), new("isOnline", "boolean"),
             new("onlineAddress", "text", false, 500), new("onlineLink", "text", false, 2048),
             new("sendMailToAllParticipants", "boolean"), new("sendRegistrationLinkToParticipants", "boolean"),
             new("isSecret", "boolean"), new("allowParticipantsNote", "boolean"), new("meetingStatus", "enum")],
            async (_, _, item, _, _) =>
            {
                if (item.End is DateTime end && end.Date < item.Start.Date) return "The schedule end date cannot be before its start date.";
                if (item.LunchStart is TimeSpan lunchStart && item.LunchEnd is TimeSpan lunchEnd && lunchEnd <= lunchStart) return "Lunch end time must be after lunch start time.";
                if (item.Repeat == true && item.RepeatType is null) return "Choose a repeat interval for a repeating schedule.";
                return null;
            });

        MapResource<VacationsType>(group, "vacation-types",
            [new("name", "text", true, 160), new("resourceId", "text", false, 120), new("payable", "boolean"),
             new("leaveUnit", "number"), new("descriptions", "textarea", false, 2000), new("backGroundColor", "text", false, 32),
             new("foreGroundColor", "text", false, 32), new("icon", "text", false, 100)],
            async (db, tenantId, item, _, token) => await db.VacationsTypes.AnyAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.Name == item.Name && x.Id != item.Id, token)
                ? "A vacation type with this name already exists." : null);

        MapResource<Vacation>(group, "vacations",
            [new("startDate", "date", true), new("startTime", "time"), new("endTime", "time"), new("endDate", "date", true),
             new("descriptions", "textarea", true, 2000), new("duration", "number"), new("durationInDays", "number"),
             new("durationInMinutes", "number"), new("vacationTypeId", "reference", true), new("departmentId", "reference"),
             new("personnelId", "reference", true), new("jobAssignToPersonnelId", "reference")],
            async (db, tenantId, item, _, token) =>
            {
                if (item.EndDate < item.StartDate) return "Vacation end date cannot be before its start date.";
                if (!await db.Personnels.AnyAsync(x => x.Id == item.PersonnelId && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "Choose an active personnel record.";
                if (item.DepartmentId is Guid department && !await db.Departments.AnyAsync(x => x.Id == department && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected department was not found.";
                if (item.VacationTypeId is Guid type && !await db.VacationsTypes.AnyAsync(x => x.Id == type && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected vacation type was not found.";
                if (item.JobAssignToPersonnelId is Guid substitute && !await db.Personnels.AnyAsync(x => x.Id == substitute && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "The selected substitute personnel was not found.";
                return null;
            });

        MapResource<VacationSetting>(group, "vacation-settings",
            [new("name", "text", true, 160), new("startYear", "number", true), new("endYear", "number", true),
             new("unit", "number", true), new("unitInMinutes", "number", true)],
            async (db, tenantId, item, _, token) =>
            {
                if (item.StartYear < 0 || item.EndYear < item.StartYear || item.EndYear > 100) return "Enter a valid service-year range.";
                if (item.Unit < 0 || item.UnitInMinutes < 0) return "Vacation units cannot be negative.";
                return await db.VacationSettings.AnyAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.Name == item.Name && x.Id != item.Id, token) ? "A vacation setting with this name already exists." : null;
            });

        MapResource<VacationApprovalStep>(group, "vacation-approval-steps",
            [new("vacationId", "reference", true), new("approverId", "reference", true), new("status", "enum", true),
             new("actionDate", "date"), new("comments", "textarea", false, 2000), new("stepOrder", "number", true)],
            async (db, tenantId, item, _, token) =>
            {
                if (!await db.Vacations.AnyAsync(x => x.Id == item.VacationId && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "Choose an active vacation request.";
                if (!await db.Personnels.AnyAsync(x => x.Id == item.ApproverId && x.TenantId == tenantId && x.RecordState == RecordState.Active, token)) return "Choose an active approver.";
                if (item.StepOrder < 1 || item.StepOrder > 100) return "Approval step order must be between 1 and 100.";
                return null;
            });
    }

    private static void MapResource<TEntity>(RouteGroupBuilder group, string route, IReadOnlyList<Field> fields,
        Func<BuilderDbContext, Guid, TEntity, bool, CancellationToken, Task<string?>> validate)
        where TEntity : BuilderEntity, new()
    {
        var fieldProperties = fields.ToDictionary(field => field.Key,
            field => typeof(TEntity).GetProperty(field.Key, System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)
                ?? throw new InvalidOperationException($"HR field '{field.Key}' does not exist on {typeof(TEntity).Name}."),
            StringComparer.OrdinalIgnoreCase);

        group.MapGet($"/{route}", async (Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!CanManage(user, tenantId)) return Results.Forbid();
            var items = await db.Set<TEntity>().AsNoTracking().Where(item => item.TenantId == tenantId && item.RecordState == RecordState.Active)
                .OrderByDescending(item => item.UpdatedAt).Take(500).ToListAsync(token);
            return Results.Ok(items.Select(item => Project(item, tenantId, fields, fieldProperties)).ToArray());
        });

        group.MapGet($"/{route}/{{id:guid}}", async (Guid id, Guid tenantId, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!CanManage(user, tenantId)) return Results.Forbid();
            var item = await db.Set<TEntity>().AsNoTracking().SingleOrDefaultAsync(value =>
                value.Id == id && value.TenantId == tenantId && value.RecordState == RecordState.Active, token);
            return item is null ? Results.NotFound() : Results.Ok(Project(item, tenantId, fields, fieldProperties));
        });

        group.MapPost($"/{route}", async (HrSaveRequest request, ClaimsPrincipal user, BuilderDbContext db,
            CancellationToken token) =>
        {
            if (!CanManage(user, request.TenantId)) return Results.Forbid();
            var item = new TEntity { TenantId = request.TenantId };
            if (!TryApplyValues(item, request.Values, fields, fieldProperties, out var error)) return Results.BadRequest(error);
            var validation = await validate(db, request.TenantId, item, true, token);
            if (validation is not null) return Results.UnprocessableEntity(new { error = validation });
            var annotationResults = new List<ValidationResult>();
            if (!Validator.TryValidateObject(item, new ValidationContext(item), annotationResults, validateAllProperties: true))
                return Results.UnprocessableEntity(new { errors = annotationResults.Select(result => result.ErrorMessage).ToArray() });
            var actor = ApplicationEditingPolicy.UserId(user);
            item.CreatedByUserId = actor; item.UpdatedByUserId = actor;
            db.Set<TEntity>().Add(item);
            AddAudit(db, request.TenantId, item.Id, typeof(TEntity).Name, "created", actor, user, request.Values);
            await db.SaveChangesAsync(token);
            return Results.Created($"/hr/{route}/{item.Id}", Project(item, request.TenantId, fields, fieldProperties));
        });

        group.MapPut($"/{route}/{{id:guid}}", async (Guid id, HrSaveRequest request, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!CanManage(user, request.TenantId)) return Results.Forbid();
            var item = await db.Set<TEntity>().SingleOrDefaultAsync(value => value.Id == id &&
                value.TenantId == request.TenantId && value.RecordState == RecordState.Active, token);
            if (item is null) return Results.NotFound();
            if (!TryApplyValues(item, request.Values, fields, fieldProperties, out var error)) return Results.BadRequest(error);
            var validation = await validate(db, request.TenantId, item, false, token);
            if (validation is not null) return Results.UnprocessableEntity(new { error = validation });
            var annotationResults = new List<ValidationResult>();
            if (!Validator.TryValidateObject(item, new ValidationContext(item), annotationResults, validateAllProperties: true))
                return Results.UnprocessableEntity(new { errors = annotationResults.Select(result => result.ErrorMessage).ToArray() });
            var actor = ApplicationEditingPolicy.UserId(user);
            item.Version++; item.UpdatedAt = DateTimeOffset.UtcNow; item.UpdatedByUserId = actor;
            AddAudit(db, request.TenantId, item.Id, typeof(TEntity).Name, "updated", actor, user, request.Values);
            await db.SaveChangesAsync(token);
            return Results.Ok(Project(item, request.TenantId, fields, fieldProperties));
        });

        group.MapDelete($"/{route}/{{id:guid}}", async (Guid id, Guid tenantId, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!CanManage(user, tenantId)) return Results.Forbid();
            var item = await db.Set<TEntity>().SingleOrDefaultAsync(value => value.Id == id &&
                value.TenantId == tenantId && value.RecordState == RecordState.Active, token);
            if (item is null) return Results.NotFound();
            item.RecordState = RecordState.Deleted; item.Version++; item.UpdatedAt = DateTimeOffset.UtcNow;
            item.UpdatedByUserId = ApplicationEditingPolicy.UserId(user);
            AddAudit(db, tenantId, item.Id, typeof(TEntity).Name, "deleted", item.UpdatedByUserId, user, default);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }

    private static bool TryApplyValues<TEntity>(TEntity item, JsonElement values, IReadOnlyList<Field> fields,
        IReadOnlyDictionary<string, System.Reflection.PropertyInfo> properties, out string? error)
    {
        error = null;
        if (values.ValueKind != JsonValueKind.Object || Encoding.UTF8.GetByteCount(values.GetRawText()) > 64_000)
        {
            error = "HR field values must be a JSON object no larger than 64 KB.";
            return false;
        }
        var fieldSpecifications = fields.ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
        var suppliedValues = values.EnumerateObject().ToArray();
        foreach (var specification in fields.Where(field => field.Required))
            if (!suppliedValues.Any(value => string.Equals(value.Name, specification.Key, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"Field '{specification.Key}' is required.";
                return false;
            }
        foreach (var value in suppliedValues)
        {
            if (!properties.TryGetValue(value.Name, out var property))
            {
                error = $"Field '{value.Name}' is not editable for this HR resource.";
                return false;
            }
            var specification = fieldSpecifications[value.Name];
            var targetType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (value.Value.ValueKind == JsonValueKind.Null)
            {
                var nonNullableReference = !property.PropertyType.IsValueType &&
                    new System.Reflection.NullabilityInfoContext().Create(property).WriteState == System.Reflection.NullabilityState.NotNull;
                if (specification.Required || nonNullableReference)
                {
                    error = $"Field '{specification.Key}' is required.";
                    return false;
                }
                if (Nullable.GetUnderlyingType(property.PropertyType) is null && property.PropertyType.IsValueType)
                {
                    error = $"Field '{specification.Key}' cannot be null.";
                    return false;
                }
                property.SetValue(item, null);
                continue;
            }
            try
            {
                var converted = value.Value.Deserialize(targetType, InputJson);
                if (converted is not null && targetType.IsEnum && !Enum.IsDefined(targetType, converted))
                    throw new JsonException("Unknown enum value.");
                if (converted is string text && specification.MaxLength > 0 && text.Length > specification.MaxLength)
                    throw new JsonException($"Text values cannot exceed {specification.MaxLength} characters.");
                property.SetValue(item, converted);
            }
            catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException or ArgumentException)
            {
                error = $"Field '{specification.Key}' has an invalid value.";
                return false;
            }
        }
        foreach (var specification in fields)
        {
            var property = properties[specification.Key];
            var current = property.GetValue(item);
            if (specification.Required && (current is null || current is string requiredText && string.IsNullOrWhiteSpace(requiredText)))
            {
                error = $"Field '{specification.Key}' is required.";
                return false;
            }
            if (specification.MaxLength > 0 && current is string text && text.Length > specification.MaxLength)
            {
                error = $"Field '{specification.Key}' cannot exceed {specification.MaxLength} characters.";
                return false;
            }
            if (current is string[] array && array.Length > 100)
            {
                error = $"Field '{specification.Key}' cannot contain more than 100 values.";
                return false;
            }
        }
        return true;
    }

    private static HrDataRow Project<TEntity>(TEntity item, Guid tenantId, IReadOnlyList<Field> fields,
        IReadOnlyDictionary<string, System.Reflection.PropertyInfo> properties) where TEntity : BuilderEntity =>
        new(item.Id, tenantId, item.CreatedAt, item.UpdatedAt, item.Version,
            fields.ToDictionary(field => JsonNamingPolicy.CamelCase.ConvertName(field.Key),
                field => properties[field.Key].GetValue(item) is Enum enumValue
                    ? enumValue.ToString()
                    : properties[field.Key].GetValue(item), StringComparer.Ordinal));

    private static bool CanManage(ClaimsPrincipal user, Guid tenantId)
    {
        if (tenantId == Guid.Empty || user.Identity?.IsAuthenticated != true) return false;
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        return user.IsInRole(BuilderRoleNames.TenantAdmin) &&
            Guid.TryParse(user.FindFirstValue("tenant_id") ?? user.FindFirstValue("company_id") ?? user.FindFirstValue("companyId"), out var claim) && claim == tenantId;
    }

    private static void AddAudit(BuilderDbContext db, Guid tenantId, Guid id, string resource, string operation,
        string? actor, ClaimsPrincipal user, JsonElement values)
    {
        db.AuditEvents.Add(new BuilderAuditEvent
        {
            TenantId = tenantId,
            ResourceId = id,
            ResourceType = "hr." + resource,
            EventType = "hr." + operation,
            ActorId = actor,
            CorrelationId = user.FindFirstValue("trace_id"),
            DataJson = values.ValueKind == JsonValueKind.Object
                ? JsonSerializer.Serialize(new { fields = values.EnumerateObject().Select(property => property.Name).ToArray() })
                : null
        });
    }
}
