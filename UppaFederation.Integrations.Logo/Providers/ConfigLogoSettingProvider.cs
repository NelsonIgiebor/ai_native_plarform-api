using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Providers;

/// <summary>
/// Resolves firm and period settings from configuration and obtains Logo REST access tokens, cached per firm
/// (a Logo REST token is issued for one firm).
/// </summary>
public partial class ConfigLogoSettingProvider : ILogoSettingProvider
{
    public const string HttpClientName = "logo-token";

    private readonly LogoOptions fallbackOptions;
    private readonly LogoSettingsStore settingsStore;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly ILogger<ConfigLogoSettingProvider> logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new();
    private readonly ConcurrentDictionary<string, GetTokenLogoResponse> tokens = new();

    /// <summary>
    /// Initializes a new instance of the ConfigLogoSettingProvider class.
    /// </summary>
    /// <param name="options">The Logo configuration options.</param>
    /// <param name="httpClientFactory">The factory used to create HTTP clients.</param>
    /// <param name="logger">The logger used for diagnostic messages.</param>
    public ConfigLogoSettingProvider(IOptions<LogoOptions> options, LogoSettingsStore settingsStore, IHttpClientFactory httpClientFactory, ILogger<ConfigLogoSettingProvider> logger)
    {
        fallbackOptions = options.Value;
        this.settingsStore = settingsStore;
        this.httpClientFactory = httpClientFactory;
        this.logger = logger;
    }

    public bool SkipCertificateValidation => fallbackOptions.SkipCertificateValidation;

    /// <summary>
    /// Gets the resolved Logo firm settings.
    /// </summary>
    /// <returns>An empty read-only list or a read-only list containing the resolved firm settings.</returns>
    public IReadOnlyList<GetTokenLogoResponse> GetFirms()
    {
        var list = new List<GetTokenLogoResponse>();
        var options = CurrentOptions();
        foreach (var number in FirmNumbers(options))
            if (TryResolve(options, number, null, out var settings, out _)) list.Add(settings);
        return list;
    }

    /// <summary>
    /// Gets the Logo database settings for the specified firm and period.
    /// </summary>
    /// <remarks>When both parameters are omitted, the method uses the default firm and period
    /// settings.</remarks>
    /// <param name="firmNumber">The optional firm number used to resolve the settings.</param>
    /// <param name="periodNumber">The optional period number used to resolve the settings.</param>
    /// <returns>A response containing the resolved Logo database settings, or an error message when resolution fails.</returns>
    public BaseLogoResponse<GetTokenLogoResponse> GetDbSetting(int? firmNumber = null, int? periodNumber = null)
    {
        var response = new BaseLogoResponse<GetTokenLogoResponse>();
        var options = CurrentOptions();
        if (TryResolve(options, firmNumber, periodNumber, out var settings, out var error))
        {
            response.Data = settings;
            response.IsSuccessful = true;
        }
        else
        {
            response.Message = error;
        }
        return response;
    }

    /// <summary>
    /// Retrieves the Logo settings for the requested firm and period, and obtains and applies the associated
    /// authentication token.
    /// </summary>
    /// <param name="firmNumber">The optional firm number used to identify the Logo configuration.</param>
    /// <param name="periodNumber">The optional period number used to select the Logo configuration.</param>
    /// <returns>A response containing the Logo settings and authentication data, or an unsuccessful response when configuration
    /// retrieval or token acquisition fails.</returns>
    public async Task<BaseLogoResponse<GetTokenLogoResponse>> GetLogoSettingAsync(int? firmNumber = null, int? periodNumber = null)
    {
        var response = GetDbSetting(firmNumber, periodNumber);
        if (!response.IsSuccessful) return response;

        var settings = response.Data;
        try
        {
            var token = await GetTokenAsync(settings.FirmNumber, CurrentOptions());
            settings.access_token = token.access_token;
            settings.token_type = token.token_type;
            settings.expires_in = token.expires_in;
            settings.refresh_token = token.refresh_token;
            settings.asclient_id = token.asclient_id;
            settings.userName = token.userName;
            settings.firmNo = token.firmNo;
            settings.sessionId = token.sessionId;
            settings.dbName = token.dbName;
            settings.logoDB = token.logoDB;
            settings.isLoginEx = token.isLoginEx;
            settings.isLogoPlugin = token.isLogoPlugin;
            settings.idmToken = token.idmToken;
            settings.issued = token.issued;
            settings.expires = token.expires;
            settings.ExpiresDate = token.ExpiresDate;
        }
        catch (Exception e)
        {
            response.IsSuccessful = false;
            response.Data = null!;
            response.Message = e.Message;
        }
        return response;
    }

    /// <summary>
    /// Obtains a valid access token for the specified firm, reusing a cached token when available.
    /// </summary>
    /// <remarks>A cached token is reused while it remains valid for more than one minute. Concurrent requests
    /// for the same firm are serialized.</remarks>
    /// <param name="firmNumber">The firm number for which to obtain an access token.</param>
    /// <returns>The access token response for the specified firm.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the Logo API URL is not configured, the token request fails, or the response does not contain an
    /// access token.</exception>
    private async Task<GetTokenLogoResponse> GetTokenAsync(int firmNumber, LogoOptions options)
    {
        var tokenKey = $"{RequestScope()}:{firmNumber}";
        if (tokens.TryGetValue(tokenKey, out var cached) && cached.ExpiresDate > DateTime.UtcNow.AddMinutes(1))
            return cached;

        var gate = gates.GetOrAdd(tokenKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            if (tokens.TryGetValue(tokenKey, out cached) && cached.ExpiresDate > DateTime.UtcNow.AddMinutes(1))
                return cached;

            if (string.IsNullOrWhiteSpace(options.ApiUrl))
                throw new InvalidOperationException("Logo:ApiUrl is not configured.");

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, options.ApiUrl.TrimEnd('/') + "/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "password",
                    ["username"] = options.ApiUserName,
                    ["firmno"] = firmNumber.ToString(),
                    ["password"] = options.ApiPassword
                })
            };
            if (!string.IsNullOrEmpty(options.ClientBasicAuth))
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", options.ClientBasicAuth);

            using var httpResponse = await client.SendAsync(request);
            var body = await httpResponse.Content.ReadAsStringAsync();
            if (!httpResponse.IsSuccessStatusCode)
            {
                // The body may echo the request; keep it short and never log it.
                logger.LogWarning("Logo token request for firm {Firm} failed with HTTP {Status}", firmNumber, (int)httpResponse.StatusCode);
                throw new InvalidOperationException(
                    $"Logo token request failed ({(int)httpResponse.StatusCode}): {Truncate(body, 300)}");
            }

            // Newtonsoft on purpose: GetTokenLogoResponse has both "dbName" and "DbName",
            // which System.Text.Json rejects when matching names case-insensitively.
            var token = JsonConvert.DeserializeObject<GetTokenLogoResponse>(body) ?? new GetTokenLogoResponse();
            if (string.IsNullOrEmpty(token.access_token))
                throw new InvalidOperationException("Logo token response has no access_token.");

            token.ExpiresDate = DateTime.UtcNow.AddSeconds(token.expires_in > 0 ? token.expires_in : 300);
            tokens[tokenKey] = token;
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Enumerates the configured firm numbers.
    /// </summary>
    /// <returns>An enumerable containing positive firm numbers, with the primary firm first and duplicate and non-positive
    /// numbers omitted.</returns>
    private IEnumerable<int> FirmNumbers(LogoOptions options)
    {
        if (options.FirmNumber > 0) yield return options.FirmNumber;
        foreach (var firm in options.Firms)
            if (firm.Number > 0 && firm.Number != options.FirmNumber) yield return firm.Number;
    }

    /// <summary>
    /// Attempts to resolve and validate the Logo configuration for a firm and period.
    /// </summary>
    /// <param name="firmNumber">The optional firm number. Falls back to the configured default firm when not provided.</param>
    /// <param name="periodNumber">The optional period number. Falls back to the firm's configured default period when not provided.</param>
    /// <param name="settings">When resolution succeeds, the resolved Logo connection and configuration settings.</param>
    /// <param name="error">When resolution fails, the validation or configuration error; otherwise an empty string.</param>
    /// <returns><see langword="true"/> when the firm, period, and warehouse configuration are valid; otherwise <see
    /// langword="false"/>.</returns>
    private bool TryResolve(LogoOptions options, int? firmNumber, int? periodNumber, out GetTokenLogoResponse settings, out string error)
    {
        settings = null!;
        var firm = firmNumber ?? options.FirmNumber;
        if (firm is < 1 or > 999)
        {
            error = firmNumber is null
                ? "Logo:FirmNumber is not configured."
                : $"firmNumber must be between 1 and 999 (got {firm}).";
            return false;
        }

        int defaultPeriod;
        string? warehouses;
        if (firm == options.FirmNumber)
        {
            defaultPeriod = options.PeriodNumber;
            warehouses = options.WareHouseNumber;
        }
        else
        {
            var extra = options.Firms.FirstOrDefault(f => f.Number == firm);
            if (extra is null)
            {
                error = $"Logo firm {firm} is not served by this adapter (add it to Logo:Firms).";
                return false;
            }
            defaultPeriod = extra.PeriodNumber;
            warehouses = extra.WareHouseNumber;
        }

        var period = periodNumber ?? defaultPeriod;
        if (period is < 1 or > 99)
        {
            error = periodNumber is null
                ? $"No period is configured for Logo firm {firm}."
                : $"periodNumber must be between 1 and 99 (got {period}).";
            return false;
        }

        warehouses = string.IsNullOrWhiteSpace(warehouses) ? "0" : warehouses.Replace(" ", "");
        // Warehouse numbers are written into SQL text (IN (...)), so only a list of integers is accepted.
        if (!WarehouseList().IsMatch(warehouses))
        {
            error = $"Warehouse setting '{warehouses}' of Logo firm {firm} must be a comma-separated list of numbers.";
            return false;
        }

        settings = new GetTokenLogoResponse
        {
            ApiUrl = options.ApiUrl.TrimEnd('/'),
            ApiUserName = options.ApiUserName,
            ApiPassword = options.ApiPassword,
            DbUrl = options.DbUrl,
            DbName = options.DbName,
            DbUserName = options.DbUserName,
            DbPassword = options.DbPassword,
            FirmNumber = firm,
            PeriodNumber = period,
            WareHouseNumber = warehouses,
            IsDefaultFirm = firm == options.FirmNumber,
            CommandTimeoutSeconds = options.DbCommandTimeoutSeconds > 0 ? options.DbCommandTimeoutSeconds : 60,
            ConnectionString = BuildConnectionString(options)
        };
        error = "";
        return true;
    }

    /// <summary>
    /// Builds a SQL Server connection string from the configured Logo database options.
    /// </summary>
    /// <remarks>Uses integrated security when no database username is specified; otherwise, uses the
    /// configured username and password.</remarks>
    /// <param name="options">The Logo database configuration used to build the connection string.</param>
    /// <returns>The SQL Server connection string.</returns>
    private static string BuildConnectionString(LogoOptions options)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = options.DbUrl,
            InitialCatalog = options.DbName,
            Encrypt = options.DbEncrypt ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
            TrustServerCertificate = options.DbTrustServerCertificate,
            ApplicationName = "Uppa Logo Adapter"
        };
        if (string.IsNullOrWhiteSpace(options.DbUserName))
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.UserID = options.DbUserName;
            builder.Password = options.DbPassword;
        }
        return builder.ConnectionString;
    }

    private static string Truncate(string text, int length) =>
        text.Length <= length ? text : text[..length] + "…";

    private LogoOptions CurrentOptions() => settingsStore.GetCurrent(fallbackOptions);

    private string RequestScope()
    {
        var request = settingsStore.RequestScope;
        return request;
    }

    [GeneratedRegex(@"^-?\d{1,4}(,-?\d{1,4})*$")]
    private static partial Regex WarehouseList();
}
