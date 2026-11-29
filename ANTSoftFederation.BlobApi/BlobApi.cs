
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

public static class BlobApiExtensions
{
    public static void MapBlobApi(this WebApplication app)
    {
        var applicationFilePolicy = new AuthorizationPolicyBuilder(
                JwtBearerDefaults.AuthenticationScheme, "BuilderAppUser")
            .RequireAuthenticatedUser()
            .Build();

        var documents = app.MapGroup("/api/v1/applications/{applicationId:guid}/documents")
            .WithTags("Application documents")
            .RequireAuthorization();

        documents.MapPost("", async (Guid applicationId, Guid tenantId, IFormFile file,
            ApplicationDocumentService service, HttpContext context, CancellationToken token) =>
        {
            if (!CanAccessTenant(context, tenantId)) return Results.Forbid();
            var document = await service.SaveAsync(tenantId, applicationId, file, token);
            return Results.Created($"/api/v1/applications/{applicationId}/documents/{document.Id}?tenantId={tenantId}", document);
        }).DisableAntiforgery()
          .RequireAuthorization(policy => policy.RequireRole("SystemAdmin", "TenantAdmin", "Developer"))
          .WithName("UploadApplicationDocument");

        documents.MapGet("/{documentId:guid}", async (Guid applicationId, Guid documentId, Guid tenantId,
            ApplicationDocumentService service, HttpContext context, CancellationToken token) =>
        {
            if (!CanAccessTenant(context, tenantId)) return Results.Forbid();
            var document = await service.FindAsync(tenantId, applicationId, documentId, token);
            return document is null
                ? (IResult)Results.NotFound()
                : Results.File(document.Path, "application/pdf", enableRangeProcessing: true);
        }).WithName("GetApplicationDocument");

        var files = app.MapGroup("/api/v1/applications/{applicationId:guid}/files")
            .WithTags("Application files")
            .RequireAuthorization(applicationFilePolicy);

        files.MapPost("", async (Guid applicationId, Guid tenantId, IFormFile file,
            ApplicationFileService service, HttpContext context, CancellationToken token) =>
        {
            if (!CanAccessApplication(context, tenantId, applicationId)) return Results.Forbid();
            try
            {
                var stored = await service.SaveAsync(tenantId, applicationId, file, token);
                var url = $"/applications/{applicationId:D}/files/{stored.Id:D}?tenantId={tenantId:D}";
                return Results.Created(url, new { id = stored.Id, fileName = stored.FileName, size = stored.Size, url });
            }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        }).DisableAntiforgery()
          .WithMetadata(new RequestFormLimitsAttribute
          {
              MultipartBodyLengthLimit = ApplicationFileService.MaximumFileSize + 65_536,
              MemoryBufferThreshold = 65_536
          })
          .WithName("UploadApplicationFile");

        files.MapGet("/{fileId:guid}", async (Guid applicationId, Guid fileId, Guid tenantId,
            ApplicationFileService service, HttpContext context, CancellationToken token) =>
        {
            if (!CanAccessApplication(context, tenantId, applicationId)) return Results.Forbid();
            var file = await service.FindAsync(tenantId, applicationId, fileId, token);
            return file is null
                ? (IResult)Results.NotFound()
                : Results.File(file.Path, "application/octet-stream", fileDownloadName: file.FileName,
                    enableRangeProcessing: true);
        }).WithName("DownloadApplicationFile");
    }

    private static bool CanAccessTenant(HttpContext context, Guid tenantId) =>
        context.User.IsInRole("SystemAdmin") ||
        new[] {
            "tenant_id",
            "tenantId",
            "company_id",
            "companyId"
        }.Any(claimType => Guid.TryParse(context.User.FindFirst(claimType)?.Value, out var claimTenant) && claimTenant == tenantId);

    private static bool CanAccessApplication(HttpContext context, Guid tenantId, Guid applicationId)
    {
        var user = context.User;
        if (user.IsInRole("SystemAdmin") || user.IsInRole("sysAdmin")) return true;
        return user.HasClaim("builder_user", "true") &&
            Guid.TryParse(user.FindFirst("tenant_id")?.Value, out var claimTenant) && claimTenant == tenantId &&
            Guid.TryParse(user.FindFirst("builder_application_id")?.Value, out var claimApplication) && claimApplication == applicationId;
    }

}
