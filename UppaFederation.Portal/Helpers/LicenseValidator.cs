
namespace UppaFederation.ANTApplications.Helpers;

/// <summary>
/// Validates the active license for a company application.
/// </summary>
public class LicenseValidator
{
    /// <summary>
    /// Validates the active application license for a company.
    /// </summary>
    /// <remarks>The license is invalid when no active record exists, the installed license does not match, or
    /// the license or expiration data is malformed or expired.</remarks>
    /// <param name="companyId">The identifier of the company.</param>
    /// <param name="applicationId">The identifier of the application.</param>
    /// <param name="db">The database context used to retrieve the active license.</param>
    /// <returns>A tuple containing whether the license is valid, the endpoint response, license type, module name, and allowed
    /// user or device count.</returns>
    public static async Task<(bool IsValid, EndPointRespondDto Response, string LicenseType, string ModuleName, int? UserDeviceCount)> ValidateLicenseAsync(
        Guid companyId,
        Guid applicationId,
        UppaPortalDbContext db)
    {
        var uuid = AppLiceseService.Get();
        
        var checkForLicence = await db.CompanyApplicationLicences.AsNoTracking().Include(c => c.Company)
                                      .Where(p => p.ApplicationId == applicationId && p.CompanyId == companyId && p.RecordState == RecordState.Active)
                                      .OrderBy(p => p.ApplicationId)
                                      .LastOrDefaultAsync();

        if (checkForLicence == null)
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_violations",
                Success = false,
                Token = null
            }, null, null, null);
        }

        if (uuid != null && checkForLicence.AppLicense != uuid)
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_violations",
                Success = false,
                Token = null
            }, null, null, null);
        }

        if (checkForLicence.LicenseType == LicenseTypeEnum.expired)
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_expired",
                Success = false,
                Token = null,
                Type = nameof(LicenseTypeEnum.expired)
            }, null, null, null);
        }

        var expire = string.Empty; 
        var licenceType = string.Empty;
        var moduleName = string.Empty;
        var userDeviceCount = string.Empty;
        var expiresInSeconds = 0;

        var _expirationDate = checkForLicence.AppLicense;
        string[] parts = _expirationDate.Split(new char[] { '@' }, 5);

        if (parts.Length < 5)
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_expired",
                Success = false,
                Token = null
            }, null, null, null);
        }

        var company = checkForLicence.Company.Name;
        licenceType = parts[1];
        expire = parts[2];
        moduleName = parts[3];
        userDeviceCount = parts[4];

        if (string.IsNullOrWhiteSpace(expire))
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_violations",
                Success = false,
                Token = null
            }, null, null, null);
        }

        DateTime? dateTime = null;
        int? parsedUserDeviceCount = null;
        try
        {
            dateTime = DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(expire)).DateTime;
            int.TryParse(userDeviceCount, out int deviceCount);
            parsedUserDeviceCount = deviceCount;
        }
        catch
        {
            return (false, new EndPointRespondDto()
            {
                MessageCode = "licence_expired",
                Success = false,
                Token = null
            }, null, null, null);
        }

        var licType = checkForLicence.LicenseKey.ToString();

        if (checkForLicence.LicenseType == LicenseTypeEnum.yearly || checkForLicence.LicenseType == LicenseTypeEnum.demo)
        {
            if (DateTime.UtcNow.Date >= dateTime.Value.Date)
            {
                return (false, new EndPointRespondDto()
                {
                    MessageCode = "licence_expired",
                    Success = false,
                    Token = null
                }, null, null, null);
            }
        }
        else if (checkForLicence.LicenseType == LicenseTypeEnum.users)
        {
            //var currentUser = await db.Users.CountAsync(f => f.RecordState == RecordState.Active);

            //if (currentUser > parsedUserDeviceCount)
            //{
            //    return (true, new EndPointRespondDto()
            //    {
            //        Success = false,
            //        Token = null,
            //        MessageCode = "licence_violations",
            //        Type = checkForLicence.LicenceType.ToString()
            //    }, licType, company, moduleName, parsedUserDeviceCount);
            //}
        }
        else if (checkForLicence.LicenseType == LicenseTypeEnum.devices)
        {
             
        }

        return (true, new EndPointRespondDto()
        {
            Success = true,
            Token = null,
            MessageCode = "licence_active",
            ExpiresInSeconds = expiresInSeconds,
            Type = checkForLicence.LicenseType.ToString()
        }, licType, moduleName, parsedUserDeviceCount);

    }
}
