namespace UppaFederation.Builders.Data.Domain;

public class TenantTableMapping : BuilderEntity
{
    public string DestinationFieldName { get; set; } = string.Empty;
    public string SourceFieldName { get; set; } = string.Empty;
    public string? SourceFieldDescription { get; set; }
    public string? CanonicalEntityKey { get; set; }
    public string? CanonicalFieldKey { get; set; }
    public int? CanonicalModelVersion { get; set; }
    public string? TransformationJson { get; set; }
    public Guid TenantIntegrationConfigurationId { get; set; }
    public TenantIntegrationConfiguration TenantIntegrationConfiguration { get; set; } = null!;
}
 
