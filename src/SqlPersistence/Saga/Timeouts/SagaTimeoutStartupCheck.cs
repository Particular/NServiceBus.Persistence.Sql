using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Logging;
using NServiceBus.Sagas;

sealed class SagaTimeoutStartupCheck(
    SagaInfoCache sagaInfoCache,
    SqlDialect sqlDialect,
    SagaTimeoutState state,
    string tablePrefix,
    SagaTimeoutStartupCheck.Inputs environment) : ISagaTimeoutStartupCheck
{
    internal sealed class Inputs
    {
        // Null when the connection depends on the message, as with multi-tenancy.
        public IConnectionManager ConnectionManager { get; init; }
        public bool MultiTenantOptedIn { get; init; }
        // Null when installers are disabled.
        public Func<CancellationToken, Task> InstallMissingTables { get; init; }
    }

    public async Task<IReadOnlyDictionary<Type, string>> FindUnmanageableSagas(IReadOnlyCollection<Type> sagaDataTypes, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Type, string>();

        if (environment.ConnectionManager is null)
        {
            if (!environment.MultiTenantOptedIn)
            {
                foreach (var type in sagaDataTypes)
                {
                    result[type] = "SQL Persistence cannot check which tenant databases have the saga timeouts tables. Deploy the saga scripts to every tenant database and call EnableSagaTimeoutManagementForMultiTenancy().";
                }
            }

            return Publish(result);
        }

        var missing = await FindMissing(sagaDataTypes, result, cancellationToken).ConfigureAwait(false);

        if (missing.Count > 0 && environment.InstallMissingTables is not null)
        {
            try
            {
                await environment.InstallMissingTables(cancellationToken).ConfigureAwait(false);
                missing = await FindMissing(sagaDataTypes, result, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ex.IsCausedBy(cancellationToken))
            {
                log.Warn("Creating the saga timeouts tables with the installer failed.", ex);
            }
        }

        foreach (var (type, tableName) in missing)
        {
            result[type] = $"The timeouts table {tableName} does not exist. Run the saga creation scripts that SQL Persistence generates at build time, or enable installers.";
        }

        return Publish(result);
    }

    async Task<List<(Type, string)>> FindMissing(IReadOnlyCollection<Type> sagaDataTypes, Dictionary<Type, string> result, CancellationToken cancellationToken)
    {
        var missing = new List<(Type, string)>();

        using var connection = await environment.ConnectionManager.OpenNonContextualConnection(cancellationToken).ConfigureAwait(false);

        foreach (var type in sagaDataTypes)
        {
            var sagaInfo = sagaInfoCache.GetInfo(type);
            if (sagaInfo.TimeoutsTableNameIsTooLong)
            {
                result[type] = $"The timeouts table name {sagaInfo.TimeoutsTableName} exceeds the identifier length limit of {sqlDialect.Name}. Shorten the saga table name with the table suffix or the endpoint table prefix.";
                continue;
            }

            if (!await TableExists(connection, sagaInfo, cancellationToken).ConfigureAwait(false))
            {
                missing.Add((type, sagaInfo.TimeoutsTableName));
            }
        }

        return missing;
    }

    async Task<bool> TableExists(System.Data.Common.DbConnection connection, RuntimeSagaInfo sagaInfo, CancellationToken cancellationToken)
    {
        var (commandText, tableName) = sqlDialect.BuildTimeoutsTableExistsCommand(tablePrefix, sagaInfo.TableSuffix);

        using var command = sqlDialect.CreateCommand(connection);
        command.CommandText = commandText;
        command.AddParameter("name", tableName);
        var result = await command.InnerCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToBoolean(result);
    }

    Dictionary<Type, string> Publish(Dictionary<Type, string> result)
    {
        foreach (var (type, reason) in result)
        {
            state.Disable(type, reason);
        }

        return result;
    }

    static readonly ILog log = LogManager.GetLogger<SagaTimeoutStartupCheck>();
}
