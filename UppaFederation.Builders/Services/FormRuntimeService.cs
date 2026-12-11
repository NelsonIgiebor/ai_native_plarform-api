namespace UppaFederation.Builders.Services;

public sealed class FormRuntimeService
{
    private readonly BuilderDbContext metadata;
    private readonly TenantRuntimeContextFactory? runtimeFactory;

    public FormRuntimeService(BuilderDbContext metadata, TenantRuntimeContextFactory runtimeFactory)
    {
        this.metadata = metadata;
        this.runtimeFactory = runtimeFactory;
    }

    /// <summary>
    /// Initializes a new instance of the FormRuntimeService class.
    /// </summary>
    /// <param name="metadata">The builder database context used for form metadata operations.</param>
    public FormRuntimeService(BuilderDbContext metadata) => this.metadata = metadata;

    /// <summary>
    /// Determines whether the user can read a specified field.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the field.</param>
    /// <param name="objectId">The identifier of the object that contains the field.</param>
    /// <param name="fieldKey">The key identifying the field.</param>
    /// <param name="user">The principal requesting access to the field.</param>
    /// <param name="token">A cancellation token that can cancel the operation.</param>
    /// <returns><see langword="true"/> when the field exists and the user has read access; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> CanReadFieldAsync(Guid tenantId, Guid objectId, string fieldKey,
        ClaimsPrincipal? user, CancellationToken token)
    {
        if (IsElevated(user)) return true;
        var field = await metadata.Fields.AsNoTracking().SingleOrDefaultAsync(x =>
            x.TenantId == tenantId && x.ObjectId == objectId && x.Key == fieldKey, token);
        if (field is null) return false;
        var claims = user?.Claims.Where(x => x.Type == "builder_field_read").Select(x => x.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var hasClaimAllowList = claims.Any(x => x.StartsWith(objectId + ":", StringComparison.OrdinalIgnoreCase));
        return (!hasClaimAllowList || claims.Contains($"{objectId}:{field.Key}")) &&
            HasFieldRoleAccess(field, "readRoles", UserRoles(user));
    }

    /// <summary>
    /// Validates record data and prepared field values for writing, including lookup references and calculated decimal
    /// fields.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the record.</param>
    /// <param name="objectId">The identifier of the object type for the record.</param>
    /// <param name="dataJson">A JSON object containing the record field values.</param>
    /// <param name="token">A cancellation token that can be used to cancel the operation.</param>
    /// <returns>The validated record data serialized as JSON.</returns>
    /// <exception cref="ArgumentException">Record data is not a JSON object; a lookup reference is invalid or does not identify an existing record; a
    /// calculated field lacks valid numeric operands; or a calculation has an invalid operator, division by zero, or
    /// overflow.</exception>
    /// <exception cref="InvalidOperationException">A tenant runtime context factory is required but is not available.</exception>
    public async Task<string> PrepareForWrite(Guid tenantId, Guid objectId, string dataJson, CancellationToken token)
    {
        using var document = JsonDocument.Parse(dataJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Record data must be a JSON object.");
        var values = document.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => (object?)x.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        var fields = await metadata.Fields.AsNoTracking().Where(x => x.TenantId == tenantId && x.ObjectId == objectId).ToListAsync(token);
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.ConfigurationJson)) continue;
            using var config = JsonDocument.Parse(field.ConfigurationJson);
            if (field.Type == BuilderFieldType.Lookup && config.RootElement.TryGetProperty("lookup", out var lookup))
            {
                if (!values.TryGetValue(field.Key, out var raw) || raw is not JsonElement value || value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())) continue;
                var applicationId = await metadata.Objects.AsNoTracking()
                    .Where(x => x.TenantId == tenantId && x.Id == objectId)
                    .Select(x => (Guid?)x.ApplicationId).SingleOrDefaultAsync(token);
                Guid? configuredTargetObjectId = null;
                if (lookup.TryGetProperty("targetObjectId", out var targetId) && targetId.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(targetId.GetString(), out var parsedTargetId))
                    configuredTargetObjectId = parsedTargetId;
                else if (lookup.TryGetProperty("targetObjectKey", out var targetKey) && targetKey.ValueKind == JsonValueKind.String &&
                         !string.IsNullOrWhiteSpace(targetKey.GetString()))
                {
                    if (applicationId is not null)
                        configuredTargetObjectId = await metadata.Objects.AsNoTracking()
                            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.Key == targetKey.GetString())
                            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(token);
                }
                var targetObjectId = applicationId is null || configuredTargetObjectId is null
                    ? null
                    : await metadata.Objects.AsNoTracking().Where(x => x.Id == configuredTargetObjectId &&
                            x.TenantId == tenantId && x.ApplicationId == applicationId)
                        .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(token);
                if (value.ValueKind != JsonValueKind.String || !Guid.TryParse(value.GetString(), out var recordId) || targetObjectId is null)
                    throw new ArgumentException($"Field '{field.Key}' must reference a record in its configured lookup table.");
                var runtimeFactory = this.runtimeFactory ??
                    throw new InvalidOperationException("Runtime record validation requires a tenant runtime context factory.");
                await using var runtime = await runtimeFactory.CreateAsync(tenantId, token);
                if (!await runtime.Records.AsNoTracking().AnyAsync(x =>
                        x.Id == recordId && x.TenantId == tenantId && x.ObjectId == targetObjectId.Value, token))
                    throw new ArgumentException($"Field '{field.Key}' must reference a record in its configured lookup table.");
            }
            if (field.Type == BuilderFieldType.Decimal && config.RootElement.TryGetProperty("formula", out var formula))
            {
                var left = formula.GetProperty("left").GetString()!;
                var right = formula.GetProperty("right").GetString()!;
                var op = formula.GetProperty("operator").GetString();
                if (!values.TryGetValue(left, out var leftValue) || leftValue is not JsonElement leftJson || leftJson.ValueKind != JsonValueKind.Number || !leftJson.TryGetDecimal(out var a) ||
                    !values.TryGetValue(right, out var rightValue) || rightValue is not JsonElement rightJson || rightJson.ValueKind != JsonValueKind.Number || !rightJson.TryGetDecimal(out var b))
                    throw new ArgumentException($"Calculated field '{field.Key}' needs numeric values for '{left}' and '{right}'.");
                try { values[field.Key] = op switch {
                    "+" => checked(a + b), "-" => checked(a - b), "*" => checked(a * b),
                    "/" when b != 0 => a / b,
                    _ => throw new ArgumentException($"Invalid operator or division by zero in calculated field '{field.Key}'.")
                }; }
                catch (OverflowException) { throw new ArgumentException($"Calculated field '{field.Key}' exceeds the supported decimal range."); }
            }
        }
        return JsonSerializer.Serialize(values);
    }

    /// <summary>
    /// Filters JSON field values according to the user's read permissions.
    /// </summary>
    /// <param name="tenantId">The tenant identifier used to locate field metadata.</param>
    /// <param name="objectId">The object identifier used to locate field metadata and filter the JSON data.</param>
    /// <param name="dataJson">The JSON data to filter.</param>
    /// <param name="user">The principal whose field read permissions determine the returned data.</param>
    /// <param name="token">A token to cancel the metadata query.</param>
    /// <returns>The filtered JSON data, or the original JSON data when the user is elevated.</returns>
    public async Task<string> FilterReadableAsync(Guid tenantId, Guid objectId, string dataJson, System.Security.Claims.ClaimsPrincipal? user, CancellationToken token)
    {
        if (IsElevated(user)) return dataJson;
        var fields = await metadata.Fields.AsNoTracking().Where(x => x.TenantId == tenantId && x.ObjectId == objectId).ToListAsync(token);
        return FilterReadableData(objectId, dataJson, user, fields);
    }

    /// <summary>
    /// Filters record data to fields readable by the specified user.
    /// </summary>
    /// <param name="records">The records whose data to filter.</param>
    /// <param name="tenantId">The tenant identifier used to retrieve field metadata.</param>
    /// <param name="user">The user whose read permissions determine the visible fields.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>A task that completes when all record data has been filtered.</returns>
    public async Task FilterReadableRecordsAsync(IReadOnlyList<BuilderRecord> records, Guid tenantId,
        System.Security.Claims.ClaimsPrincipal? user, CancellationToken token)
    {
        if (records.Count == 0 || IsElevated(user)) return;
        var fields = await metadata.Fields.AsNoTracking()
            .Where(field => field.TenantId == tenantId && field.ObjectId == records[0].ObjectId)
            .ToListAsync(token);
        foreach (var record in records)
            record.DataJson = FilterReadableData(record.ObjectId, record.DataJson, user, fields);
    }

    /// <summary>
    /// Filters JSON data to fields readable by the current user.
    /// </summary>
    /// <param name="objectId">The identifier of the object whose field access is evaluated.</param>
    /// <param name="dataJson">The JSON object containing the data to filter.</param>
    /// <param name="user">The principal whose field claims and roles determine readable fields.</param>
    /// <param name="fields">The field definitions used to evaluate role-based read access.</param>
    /// <returns>A JSON object containing only the fields readable by the current user.</returns>
    private static string FilterReadableData(Guid objectId, string dataJson,
        ClaimsPrincipal? user, IReadOnlyCollection<BuilderField> fields)
    {
        var fieldsByKey = fields.ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
        var claims = user?.Claims.Where(claim => claim.Type == "builder_field_read")
            .Select(claim => claim.Value).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var hasClaimAllowList = claims.Any(value => value.StartsWith(objectId + ":", StringComparison.OrdinalIgnoreCase));
        var roles = UserRoles(user);
        using var source = JsonDocument.Parse(dataJson);
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in source.RootElement.EnumerateObject())
        {
            if (hasClaimAllowList && !claims.Contains($"{objectId}:{property.Name}")) continue;
            if (fieldsByKey.TryGetValue(property.Name, out var field) && !HasFieldRoleAccess(field, "readRoles", roles)) continue;
            result[property.Name] = property.Value.Clone();
        }
        return JsonSerializer.Serialize(result);
    }

    /// <summary>
    /// Preserves values for fields that the user is not permitted to write.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the form.</param>
    /// <param name="objectId">The identifier of the object containing the fields.</param>
    /// <param name="originalJson">The original form data.</param>
    /// <param name="incomingJson">The incoming form data.</param>
    /// <param name="user">The principal requesting the update.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>A JSON object containing the incoming values with unwritable fields restored from the original data.</returns>
    /// <exception cref="ArgumentException">Thrown when the original or incoming form data is not a JSON object.</exception>
    public async Task<string> PreserveUnwritableFieldsAsync(Guid tenantId, Guid objectId, string originalJson,
        string incomingJson, System.Security.Claims.ClaimsPrincipal? user, CancellationToken token)
    {
        if (IsElevated(user)) return incomingJson;
        using var original = JsonDocument.Parse(originalJson);
        using var incoming = JsonDocument.Parse(incomingJson);
        if (original.RootElement.ValueKind != JsonValueKind.Object || incoming.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Form data must be a JSON object.");

        var values = incoming.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        var fields = await metadata.Fields.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ObjectId == objectId).ToListAsync(token);
        var roles = UserRoles(user);
        var claims = user?.Claims.Where(x => x.Type == "builder_field_write").Select(x => x.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var hasClaimAllowList = claims.Any(value => value.StartsWith(objectId + ":", StringComparison.OrdinalIgnoreCase));

        foreach (var field in fields)
        {
            var roleAllowsWrite = HasFieldRoleAccess(field, "writeRoles", roles);
            var claimAllowsWrite = !hasClaimAllowList || claims.Contains($"{objectId}:{field.Key}");
            if (roleAllowsWrite && claimAllowsWrite) continue;

            var previous = original.RootElement.EnumerateObject()
                .FirstOrDefault(property => property.Name.Equals(field.Key, StringComparison.OrdinalIgnoreCase));
            values.Remove(field.Key);
            if (previous.Name is not null) values[field.Key] = previous.Value.Clone();
        }

        return JsonSerializer.Serialize(values);
    }

    /// <summary>
    /// Validates form data against the object's published fields and access rules.
    /// </summary>
    /// <param name="request">The form validation request.</param>
    /// <param name="user">The user whose claims and roles determine field access.</param>
    /// <param name="token">The cancellation token.</param>
    /// <param name="originalDataJson">The original form data used to detect changed fields during write validation.</param>
    /// <returns>A response indicating whether the form data is valid and containing any validation errors.</returns>
    public async Task<FormValidationResponse> Validate(ValidateFormRequest request, System.Security.Claims.ClaimsPrincipal? user, CancellationToken token, string? originalDataJson = null)
    {
        var fields = await metadata.Fields.AsNoTracking().Where(x => x.TenantId == request.TenantId && x.ObjectId == request.ObjectId).ToListAsync(token);
        if (fields.Count == 0) return new(false, ["The object has no published fields or does not belong to this tenant."]);
        using var document = JsonDocument.Parse(request.DataJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return new(false, ["Form data must be a JSON object."]);
        var errors = new List<string>();
        var fieldClaims = user?.Claims.Where(x => x.Type == "builder_field_write").Select(x => x.Value).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var elevated = IsElevated(user);
        var restricted = !elevated && fieldClaims.Any(x => x.StartsWith(request.ObjectId + ":", StringComparison.OrdinalIgnoreCase));
        var roles = UserRoles(user);
        using var originalDocument = originalDataJson is null ? null : JsonDocument.Parse(originalDataJson);
        foreach (var field in fields)
        {
            var present = document.RootElement.TryGetProperty(field.Key, out var value);
            var changed = present && IsChanged(value, originalDocument?.RootElement, field.Key);
            var fieldAllowedByClaim = !restricted || fieldClaims.Contains($"{request.ObjectId}:{field.Key}");
            var fieldAllowedByRole = elevated || HasFieldRoleAccess(field, "writeRoles", roles);
            var calculated = IsCalculated(field);
            var canSupplyField = !field.ReadOnly && fieldAllowedByClaim && fieldAllowedByRole;
            if (request.ForWrite && !calculated && present && changed && (!fieldAllowedByClaim || !fieldAllowedByRole))
                errors.Add($"You do not have write permission for field '{field.Key}'.");
            if (request.ForWrite && field.ReadOnly && !calculated && present && changed) errors.Add($"Field '{field.Key}' is read-only.");
            var exists = present && value.ValueKind != JsonValueKind.Null && (value.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(value.GetString()));
            // A caller cannot satisfy a required input that they are not allowed to
            // provide. Keep it required for writable fields (and full validation),
            // while allowing server-managed/read-only fields to be omitted on writes.
            if (field.Required && !exists && (!request.ForWrite || canSupplyField || calculated))
                errors.Add($"Field '{field.Key}' is required.");
            if (exists && !IsCompatible(field.Type, value)) errors.Add($"Field '{field.Key}' has an invalid value for type '{field.Type}'.");
            if (exists) ApplyRules(field, value, errors);
        }
        if (request.ForWrite)
        {
            var declared = fields.Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!declared.Contains(property.Name)) errors.Add($"Field '{property.Name}' is not defined for this object.");
        }
        return new(errors.Count == 0, errors);
    }


    private static bool IsElevated(ClaimsPrincipal? user) =>
        BuilderRoleNames.IsSystemAdmin(user) || user?.IsInRole(BuilderRoleNames.TenantAdmin) == true;

    public static bool CanReadField(BuilderField field, ClaimsPrincipal? user) =>
        IsElevated(user) || HasFieldRoleAccess(field, "readRoles", UserRoles(user));

    public static bool CanWriteField(BuilderField field, ClaimsPrincipal? user) =>
        IsElevated(user) || HasFieldRoleAccess(field, "writeRoles", UserRoles(user));

    public static bool IsCalculated(BuilderField field) =>
        field.Type == BuilderFieldType.Decimal && field.ConfigurationJson is not null &&
        field.ConfigurationJson.Contains("\"formula\"", StringComparison.Ordinal);

    private static HashSet<string> UserRoles(ClaimsPrincipal? user) =>
        user?.Claims.Where(x => x.Type is ClaimTypes.Role or "role" or "builder_app_role")
            .Select(x => x.Value).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

    /// <summary>
    /// Determines whether any assigned role permits access to a field for the specified access key.
    /// </summary>
    /// <remarks>Returns <see langword="true"/> when configuration is missing or no matching permission array
    /// exists. Invalid JSON denies access.</remarks>
    /// <param name="field">The field whose configuration permissions are evaluated.</param>
    /// <param name="accessKey">The permission key identifying the requested field access.</param>
    /// <param name="roles">The roles assigned to the current user.</param>
    /// <returns><see langword="true"/> if access is allowed; otherwise, <see langword="false"/>.</returns>
    private static bool HasFieldRoleAccess(BuilderField field, string accessKey, HashSet<string> roles)
    {
        if (string.IsNullOrWhiteSpace(field.ConfigurationJson)) return true;
        try
        {
            using var config = JsonDocument.Parse(field.ConfigurationJson);
            if (!config.RootElement.TryGetProperty("permissions", out var permissions) ||
                !permissions.TryGetProperty(accessKey, out var allowedRoles) || allowedRoles.ValueKind != JsonValueKind.Array)
                return true;
            var allowed = allowedRoles.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return allowed.Count == 0 || roles.Overlaps(allowed);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// Determines whether a JSON property value differs from its original value.
    /// </summary>
    /// <param name="value">The current JSON property value.</param>
    /// <param name="original">The original JSON object, or null.</param>
    /// <param name="key">The property name to compare, matched case-insensitively.</param>
    /// <returns><see langword="true"/> when the property is missing or differs from the original value; otherwise, <see
    /// langword="false"/>.</returns>
    private static bool IsChanged(JsonElement value, JsonElement? original, string key)
    {
        if (original is not JsonElement originalValue || originalValue.ValueKind != JsonValueKind.Object) return true;
        var previousProperty = originalValue.EnumerateObject()
            .FirstOrDefault(property => property.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (previousProperty.Name is null) return true;
        var previous = previousProperty.Value;
        return !JsonElement.DeepEquals(value, previous);
    }

    /// <summary>
    /// Determines whether a JSON value is compatible with the specified builder field type.
    /// </summary>
    /// <param name="type">The builder field type to evaluate.</param>
    /// <param name="value">The JSON value to evaluate.</param>
    /// <returns><see langword="true"/> when the JSON value is compatible with the field type; otherwise, <see
    /// langword="false"/>.</returns>
    private static bool IsCompatible(BuilderFieldType type, JsonElement value) => type switch
    {
        BuilderFieldType.Integer => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        BuilderFieldType.Decimal => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
        BuilderFieldType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Email or BuilderFieldType.Phone or BuilderFieldType.Url or BuilderFieldType.Choice or BuilderFieldType.MultiChoice or BuilderFieldType.User or BuilderFieldType.Lookup or BuilderFieldType.File => value.ValueKind is JsonValueKind.String or JsonValueKind.Array,
        _ => value.ValueKind != JsonValueKind.Undefined
    };

    /// <summary>
    /// Applies configured validation rules to a field value and collects validation errors.
    /// </summary>
    /// <remarks>String values are checked for minimum length, maximum length, and pattern. Number values are
    /// checked for minimum and maximum decimal values.</remarks>
    /// <param name="field">The field whose configuration and key identify the validation rules.</param>
    /// <param name="value">The JSON value to validate.</param>
    /// <param name="errors">The collection that receives validation error messages.</param>
    private static void ApplyRules(BuilderField field, JsonElement value, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(field.ConfigurationJson)) return;
        using var config = JsonDocument.Parse(field.ConfigurationJson);
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            if (config.RootElement.TryGetProperty("minLength", out var min) && text.Length < min.GetInt32()) errors.Add($"Field '{field.Key}' is shorter than the minimum length.");
            if (config.RootElement.TryGetProperty("maxLength", out var max) && text.Length > max.GetInt32()) errors.Add($"Field '{field.Key}' exceeds the maximum length.");
            if (config.RootElement.TryGetProperty("pattern", out var pattern) && !System.Text.RegularExpressions.Regex.IsMatch(text, pattern.GetString() ?? string.Empty)) errors.Add($"Field '{field.Key}' has an invalid format.");
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            if (config.RootElement.TryGetProperty("min", out var min) && number < min.GetDecimal()) errors.Add($"Field '{field.Key}' is below the minimum.");
            if (config.RootElement.TryGetProperty("max", out var max) && number > max.GetDecimal()) errors.Add($"Field '{field.Key}' exceeds the maximum.");
        }
    }
}
