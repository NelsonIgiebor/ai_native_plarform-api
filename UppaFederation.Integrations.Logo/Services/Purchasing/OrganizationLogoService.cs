using Dapper;
using Microsoft.Data.SqlClient;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Base;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Purchasing;

namespace UppaFederation.Integrations.Logo.Services.Purchasing;

/// <summary>Firms, periods, divisions, departments and warehouses (Logo system tables L_CAPI*).</summary>
public class OrganizationLogoService : PurchasingLogoServiceBase
{
    /// <summary>Raise on every change of routes, fields or the envelope that callers can see.</summary>
    public const string ContractVersion = "1.1";

    public OrganizationLogoService(ILogoSettingProvider logoSettingProvider, ILogger<OrganizationLogoService> logger)
        : base(logoSettingProvider, logger)
    {
    }

    public BaseLogoResponse<AdapterInfoLogoResponse> GetInfo()
    {
        var firms = logoSettingProvider.GetFirms();
        return new BaseLogoResponse<AdapterInfoLogoResponse>
        {
            IsSuccessful = true,
            Data = new AdapterInfoLogoResponse
            {
                Name = "Uppa Logo Adapter",
                ContractVersion = ContractVersion,
                AssemblyVersion = typeof(OrganizationLogoService).Assembly.GetName().Version?.ToString(),
                DefaultFirmNumber = firms.FirstOrDefault(f => f.IsDefaultFirm)?.FirmNumber ?? 0,
                FirmNumbers = firms.Select(f => f.FirmNumber).ToList()
            }
        };
    }

    /// <summary>The firms this adapter serves, with details from L_CAPIFIRM, L_CAPIPERIOD, L_CAPIDIV and L_CAPIDEPT.</summary>
    public async Task<BaseLogoResponse<CompanyLogoResponse>> GetCompaniesAsync()
    {
        var response = new BaseLogoResponse<CompanyLogoResponse>();
        var firms = logoSettingProvider.GetFirms();
        if (firms.Count == 0)
        {
            response.Message = "No Logo firm is configured (Logo:FirmNumber).";
            return response;
        }

        var first = firms[0];
        try
        {
            var numbers = LogoSql.IntList(firms.Select(f => f.FirmNumber));
            await using var connection = new SqlConnection(first.ConnectionString);
            await connection.OpenAsync();
            var timeout = first.CommandTimeoutSeconds;

            var details = (await connection.QueryAsync<CapiFirmRow>(
                $"SELECT * FROM L_CAPIFIRM WITH (NOLOCK) WHERE NR IN ({numbers})", commandTimeout: timeout))
                .GroupBy(r => r.NR).ToDictionary(g => g.Key, g => g.First());

            // Periods, divisions and departments are extras: a failure there is reported, not fatal.
            var periods = await TryQueryAsync<CapiPeriodRow>(connection, response,
                $"SELECT * FROM L_CAPIPERIOD WITH (NOLOCK) WHERE FIRMNR IN ({numbers}) ORDER BY FIRMNR, NR", timeout);
            var divisions = await TryQueryAsync<CapiNamedRow>(connection, response,
                $"SELECT * FROM L_CAPIDIV WITH (NOLOCK) WHERE FIRMNR IN ({numbers}) ORDER BY FIRMNR, NR", timeout);
            var departments = await TryQueryAsync<CapiNamedRow>(connection, response,
                $"SELECT * FROM L_CAPIDEPT WITH (NOLOCK) WHERE FIRMNR IN ({numbers}) ORDER BY FIRMNR, NR", timeout);

            response.DataList = firms.Select(firm =>
            {
                details.TryGetValue(firm.FirmNumber, out var detail);
                return new CompanyLogoResponse
                {
                    FirmNumber = firm.FirmNumber,
                    Name = detail?.NAME,
                    Title = detail?.TITLE,
                    TaxNumber = detail?.TAXNR,
                    TaxOffice = detail?.TAXOFF,
                    IsDefault = firm.IsDefaultFirm,
                    ConfiguredPeriodNumber = firm.PeriodNumber,
                    StockWarehouseNumbers = firm.WarehouseNumbers.ToList(),
                    Periods = periods.Where(p => p.FIRMNR == firm.FirmNumber)
                        .Select(p => new PeriodLogoResponse { Number = p.NR, BeginDate = p.BEGDATE, EndDate = p.ENDDATE }).ToList(),
                    Divisions = divisions.Where(d => d.FIRMNR == firm.FirmNumber)
                        .Select(d => new DivisionLogoResponse { Number = d.NR, Name = d.NAME }).ToList(),
                    Departments = departments.Where(d => d.FIRMNR == firm.FirmNumber)
                        .Select(d => new DepartmentLogoResponse { Number = d.NR, Name = d.NAME }).ToList()
                };
            }).ToList();

            foreach (var firm in firms.Where(f => !details.ContainsKey(f.FirmNumber)))
                response.AddError($"Firm {firm.FirmNumber} is configured but not found in L_CAPIFIRM.");

            response.Total = response.FilteredTotal = firms.Count;
            response.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Reading Logo firms failed");
            response.Message = e.Message;
        }
        return response;
    }

    /// <summary>Warehouses of one firm (L_CAPIWHOUSE).</summary>
    public async Task<BaseLogoResponse<WarehouseLogoResponse>> GetWarehousesAsync(BaseLogoRequest request)
    {
        var response = new BaseLogoResponse<WarehouseLogoResponse>();
        var setting = GetDbSetting(request);
        if (!setting.IsSuccessful)
        {
            response.Message = setting.Message;
            return response;
        }

        var settings = setting.Data;
        try
        {
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            var rows = await connection.QueryAsync<CapiWarehouseRow>(
                "SELECT * FROM L_CAPIWHOUSE WITH (NOLOCK) WHERE FIRMNR = @Firm ORDER BY NR",
                new { Firm = settings.FirmNumber }, commandTimeout: settings.CommandTimeoutSeconds);
            response.DataList = rows.Select(r => new WarehouseLogoResponse
            {
                FirmNumber = settings.FirmNumber,
                Number = r.NR,
                Name = r.NAME,
                DivisionNumber = r.DIVISNR,
                FactoryNumber = r.FACTNR,
                CostGroup = r.COSTGRP
            }).ToList();
            response.Total = response.FilteredTotal = response.DataList.Count();
            response.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Reading Logo warehouses failed (firm {Firm})", settings.FirmNumber);
            response.Message = e.Message;
        }
        return response;
    }

    private async Task<List<T>> TryQueryAsync<T>(SqlConnection connection, BaseLogoResponse<CompanyLogoResponse> response, string sql, int timeout)
    {
        try
        {
            return (await connection.QueryAsync<T>(sql, commandTimeout: timeout)).ToList();
        }
        catch (SqlException e)
        {
            logger.LogWarning(e, "Optional Logo organization query failed: {Sql}", sql);
            response.AddError(e.Message);
            return new List<T>();
        }
    }
}
