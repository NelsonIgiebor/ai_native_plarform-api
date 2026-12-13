using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;

namespace UppaFederation.Builders.Services;

public sealed class ApplicationSourceExportService(BuilderDbContext db)
{
    private const int MaxSnapshotBytes = 10 * 1024 * 1024;
    private static readonly string[] SecretFragments = [
        "password", "token", "secret", "connectionstring", "apikey", "credential",
        "privatekey", "signingkey", "encryptionkey", "authorization", "cookie"
    ];

    public static string? NormalizeFramework(string? framework) => framework?.Trim().ToLowerInvariant() switch
    {
        "angular" => "angular",
        "vue" => "vue",
        "react" => "react",
        _ => null
    };

    public async Task<(byte[] Content, string FileName, string Version)> ExportAsync(
        Guid tenantId, Guid applicationId, string? actorId, string framework, CancellationToken token)
    {
        framework = NormalizeFramework(framework) ?? throw new ArgumentException("Choose Angular, Vue, or React for source export.", nameof(framework));
        var app = await db.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == applicationId && x.TenantId == tenantId && x.RecordState == RecordState.Active &&
            x.Status == DefinitionStatus.Published, token);
        if (app is null) throw new KeyNotFoundException("A published application was not found for this workspace.");

        var version = await db.ApplicationVersions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId &&
                x.State == GovernanceState.Published && x.VersionNumber == app.PublishedVersion)
            .OrderByDescending(x => x.PublishedAt)
            .FirstOrDefaultAsync(token);
        if (version is null) throw new InvalidOperationException("The application has no published source snapshot to export.");
        if (System.Text.Encoding.UTF8.GetByteCount(version.SnapshotJson) > MaxSnapshotBytes)
            throw new InvalidOperationException("The published application is too large to export (10 MB snapshot limit).");

        using var snapshotDocument = JsonDocument.Parse(version.SnapshotJson);
        using var safeSnapshot = new MemoryStream();
        using (var writer = new Utf8JsonWriter(safeSnapshot))
            WriteSafeJson(writer, snapshotDocument.RootElement, null);

        var slug = Slug(app.Key, app.Name);
        using var safeDocument = JsonDocument.Parse(safeSnapshot.ToArray());
        var sourceScreens = safeDocument.RootElement.TryGetProperty("Screens", out var screenArray) ? screenArray : default;
        object[] standaloneScreens = sourceScreens.ValueKind == JsonValueKind.Array
            ? sourceScreens.EnumerateArray().Select(screen => (object)new
            {
                Id = ReadString(screen, "Id"),
                Key = ReadString(screen, "Key"),
                Title = ReadString(screen, "Title"),
                Description = ReadString(screen, "Description"),
                HtmlContent = ReadString(screen, "HtmlContent"),
                ObjectId = ReadString(screen, "ObjectId"),
                FormKey = ReadString(screen, "FormKey"),
                FormId = ReadString(screen, "FormId"),
                DefinitionJson = ReadString(screen, "DefinitionJson")
            }).ToArray()
            : Array.Empty<object>();
        using var manifestBytes = new MemoryStream();
        using (var manifestWriter = new Utf8JsonWriter(manifestBytes))
        {
            manifestWriter.WriteStartObject();
            manifestWriter.WriteString("TenantId", tenantId);
            manifestWriter.WriteString("ApplicationId", app.Id);
            manifestWriter.WriteString("PublishedVersion", version.VersionNumber);
            manifestWriter.WritePropertyName("Screens");
            JsonSerializer.Serialize(manifestWriter, standaloneScreens);
            foreach (var property in safeDocument.RootElement.EnumerateObject().Where(property => property.Name is not ("Screens" or "Workflows")))
            {
                manifestWriter.WritePropertyName(property.Name);
                property.Value.WriteTo(manifestWriter);
            }
            manifestWriter.WriteEndObject();
        }
        var safeWrapper = manifestBytes.ToArray();

        var templateDirectory = framework switch
        {
            "angular" => "SourceExportTemplate",
            "vue" => "SourceExportTemplateVue",
            "react" => "SourceExportTemplateReact",
            _ => throw new InvalidOperationException("Unsupported source export framework.")
        };
        var templatePath = Path.Combine(AppContext.BaseDirectory, templateDirectory);
        if (!Directory.Exists(templatePath))
            templatePath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", templateDirectory);
        if (!Directory.Exists(templatePath)) throw new DirectoryNotFoundException($"The {framework} source export template is missing from the Builder deployment.");

        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.EnumerateFiles(templatePath, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(templatePath, file).Replace('\\', '/');
                if (relative.Equals("public/application.json", StringComparison.OrdinalIgnoreCase)) continue;
                var entry = zip.CreateEntry(relative, CompressionLevel.Optimal);
                await using var output = entry.Open();
                var source = await File.ReadAllTextAsync(file, token);
                source = source.Replace("@@APP_SLUG@@", slug, StringComparison.Ordinal)
                    .Replace("@@PUBLISHED_VERSION@@", SafeMarkdownText(version.VersionNumber), StringComparison.Ordinal)
                    .Replace("@@PUBLISHED_VERSION_JSON@@", JsonSerializer.Serialize(version.VersionNumber), StringComparison.Ordinal)
                    .Replace("@@APP_NAME_JSON@@", JsonSerializer.Serialize(app.Name), StringComparison.Ordinal);
                var safeName = relative.Equals("src/index.html", StringComparison.OrdinalIgnoreCase)
                    ? HtmlEncoder.Default.Encode(app.Name)
                    : relative.Equals("README.md", StringComparison.OrdinalIgnoreCase)
                        ? SafeMarkdownText(app.Name)
                        : app.Name;
                source = source.Replace("@@APP_NAME@@", safeName, StringComparison.Ordinal);
                await using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(source));
                await input.CopyToAsync(output, token);
            }

            var manifestEntry = zip.CreateEntry("public/application.json", CompressionLevel.Optimal);
            await using var manifestEntryStream = manifestEntry.Open();
            await manifestEntryStream.WriteAsync(safeWrapper, token);
        }

        db.AuditEvents.Add(new BuilderAuditEvent
        {
            TenantId = tenantId,
            EventType = "ApplicationSourceExported",
            ResourceType = "BuilderApplication",
            ResourceId = applicationId,
            ActorId = actorId,
            DataJson = JsonSerializer.Serialize(new { version = version.VersionNumber, format = $"{framework}-source-zip" })
        });
        await db.SaveChangesAsync(token);
        return (archive.ToArray(), $"{slug}-{framework}-source.zip", version.VersionNumber);
    }

    private static string Slug(string key, string name)
    {
        var basis = string.IsNullOrWhiteSpace(key) ? name : key;
        var slug = Regex.Replace(basis.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrEmpty(slug) ? "sorte-application" : slug[..Math.Min(slug.Length, 60)];
    }

    private static string SafeMarkdownText(string value)
    {
        var safe = System.Net.WebUtility.HtmlEncode(value).Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        foreach (var character in new[] { '\\', '`', '*', '_', '{', '}', '[', ']', '(', ')', '#', '+', '-', '.', '!', '|', '>' })
            safe = safe.Replace(character.ToString(), $"\\{character}", StringComparison.Ordinal);
        return safe;
    }

    private static string? ReadString(JsonElement value, string propertyName) =>
        value.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private static void WriteSafeJson(Utf8JsonWriter writer, JsonElement element, string? propertyName)
    {
        if (propertyName is not null && IsSecretProperty(propertyName))
            return;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    if (IsSecretProperty(property.Name)) continue;
                    writer.WritePropertyName(property.Name);
                    WriteSafeJson(writer, property.Value, property.Name);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteSafeJson(writer, item, null);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool IsSecretProperty(string propertyName)
    {
        var normalized = new string(propertyName.Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant).ToArray());
        return SecretFragments.Any(fragment => normalized.Contains(fragment, StringComparison.Ordinal));
    }
}
