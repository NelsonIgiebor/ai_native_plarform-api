namespace SorteFederation.BlobApi.Services;

public sealed record ApplicationFileUploadResult(Guid Id, string FileName, long Size);
public sealed record StoredApplicationFile(Guid Id, string FileName, long Size, string Path);

public sealed class ApplicationFileService(IWebHostEnvironment environment, IConfiguration configuration)
{
    public const long MaximumFileSize = 10_000_000;

    public async Task<ApplicationFileUploadResult> SaveAsync(Guid tenantId, Guid applicationId,
        IFormFile file, CancellationToken token)
    {
        if (tenantId == Guid.Empty || applicationId == Guid.Empty)
            throw new ArgumentException("A tenant and application are required for a file upload.");
        if (file.Length is <= 0 or > MaximumFileSize)
            throw new ArgumentException("Choose a non-empty file no larger than 10 MB.");

        var originalName = Path.GetFileName(file.FileName).Trim();
        if (string.IsNullOrWhiteSpace(originalName) || originalName.Length > 200 || originalName.Any(char.IsControl))
            throw new ArgumentException("The file name is invalid or too long.");

        var extension = Path.GetExtension(originalName).ToLowerInvariant();
        if (extension.Length > 16 || extension.Skip(1).Any(character => !char.IsAsciiLetterOrDigit(character)))
            throw new ArgumentException("The file extension is invalid.");

        var id = Guid.CreateVersion7();
        var folder = Path.Combine(GetApplicationsRoot(), tenantId.ToString("N"), applicationId.ToString("N"), "Files");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{id:N}{extension}");
        var metadataPath = Path.Combine(folder, $"{id:N}.metadata.json");

        try
        {
            await using var input = file.OpenReadStream();
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, useAsync: true);
            await input.CopyToAsync(output, token);
            await File.WriteAllTextAsync(metadataPath, originalName, token);
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(metadataPath)) File.Delete(metadataPath);
            throw;
        }

        return new ApplicationFileUploadResult(id, originalName, file.Length);
    }

    public async Task<StoredApplicationFile?> FindAsync(Guid tenantId, Guid applicationId, Guid fileId,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var folder = Path.Combine(GetApplicationsRoot(), tenantId.ToString("N"), applicationId.ToString("N"), "Files");
        if (!Directory.Exists(folder)) return null;
        var path = Directory.EnumerateFiles(folder, $"{fileId:N}.*", SearchOption.TopDirectoryOnly)
            .Where(candidate => !candidate.EndsWith(".metadata.json", StringComparison.OrdinalIgnoreCase))
            .SingleOrDefault();
        if (path is null) return null;
        var metadataPath = Path.Combine(folder, $"{fileId:N}.metadata.json");
        var fileName = File.Exists(metadataPath)
            ? await File.ReadAllTextAsync(metadataPath, token)
            : Path.GetFileName(path);
        return new StoredApplicationFile(fileId, fileName, new FileInfo(path).Length, path);
    }

    private string GetApplicationsRoot()
    {
        var dataPath = configuration["DATA_PATH"];
        return string.IsNullOrWhiteSpace(dataPath)
            ? Path.Combine(environment.ContentRootPath, "Contents", "Applications")
            : Path.Combine(dataPath, "Applications");
    }
}
