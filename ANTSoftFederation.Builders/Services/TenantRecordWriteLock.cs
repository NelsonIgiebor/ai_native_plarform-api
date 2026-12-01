using Microsoft.EntityFrameworkCore.Storage;
using SorteFederation.Builders.Data;

namespace SorteFederation.Builders.Services;

/// <summary>Serializes writes to one tenant data object while aggregate rules are evaluated.</summary>
public static class TenantRecordWriteLock
{
    public static async Task AcquireAsync(TenantRuntimeDbContext runtime, Guid tenantId, Guid objectId,
        CancellationToken token)
    {
        var transaction = runtime.Database.CurrentTransaction
            ?? throw new InvalidOperationException("A record write transaction is required before acquiring the object lock.");
        var connection = runtime.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0));";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "lock_key";
        parameter.Value = $"{tenantId:N}:{objectId:N}";
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(token);
    }
}
