namespace UppaFederation.Builders.Licensing;

public sealed class BuilderLicensingOptions
{
    public const string SectionName = "Licensing";

    public bool Enabled { get; set; }
    public bool Enforce { get; set; } = true;
    public string LicenseFilePath { get; set; } = "license/uppa-license.json";
    public string PublicKeyPem { get; set; } = "";
    public string InstallationIdPath { get; set; } = "license/installation-id";
    public int GracePeriodDays { get; set; } = 30;
}

public static class BuilderDeploymentModes
{
    public const string SectionName = "Deployment";
    public const string Hosted = "Hosted";
    public const string OnPremise = "OnPremise";
}

