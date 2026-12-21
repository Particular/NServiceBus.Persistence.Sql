using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Persistence;

partial class SagaPersister
{
    internal static async Task<TSagaData> GetByWhereClause<TSagaData>(string whereClause, ISynchronizedStorageSession session, ContextBag context, ParameterAppender appendParameters, SagaInfoCache sagaInfoCache, CancellationToken cancellationToken = default)
        where TSagaData : class, IContainSagaData
    {
        var result = await GetByWhereClause<TSagaData>(whereClause, session, appendParameters, sagaInfoCache, cancellationToken).ConfigureAwait(false);
        return SetConcurrency(result, context);
    }

    static Task<Concurrency<TSagaData>> GetByWhereClause<TSagaData>(string whereClause, ISynchronizedStorageSession session, ParameterAppender appendParameters, SagaInfoCache sagaInfoCache, CancellationToken cancellationToken)
        where TSagaData : class, IContainSagaData
    {
        var sagaInfo = sagaInfoCache.GetInfo(typeof(TSagaData));
        var commandText = sagaInfo.SelectFromCommandBuilder(whereClause);
        return GetSagaData<TSagaData>(session, commandText, sagaInfo, appendParameters, probesTimeouts: false, cancellationToken);
    }

    public async Task<TSagaData> Get<TSagaData>(string propertyName, object propertyValue, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
        where TSagaData : class, IContainSagaData
    {
        var result = await Get<TSagaData>(propertyName, propertyValue, session, cancellationToken).ConfigureAwait(false);
        return SetConcurrency(result, context);
    }

    internal Task<Concurrency<TSagaData>> Get<TSagaData>(string propertyName, object propertyValue, ISynchronizedStorageSession session, CancellationToken cancellationToken = default)
        where TSagaData : class, IContainSagaData
    {
        var sagaInfo = sagaInfoCache.GetInfo(typeof(TSagaData));

        ValidatePropertyName<TSagaData>(propertyName, sagaInfo);
        var probesTimeouts = ProbesTimeouts(sagaInfo, sagaInfo.GetByCorrelationPropertyWithTimeoutProbeCommand);
        var commandText = probesTimeouts ? sagaInfo.GetByCorrelationPropertyWithTimeoutProbeCommand : sagaInfo.GetByCorrelationPropertyCommand;
        return GetSagaData<TSagaData>(session, commandText, sagaInfo,
            appendParameters: (parameterBuilder, append) =>
            {
                var parameter = parameterBuilder();
                sqlDialect.AddParameter(parameter, "propertyValue", propertyValue);
                append(parameter);
            }, probesTimeouts, cancellationToken);
    }

    public async Task<TSagaData> Get<TSagaData>(Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
        where TSagaData : class, IContainSagaData
    {
        var result = await Get<TSagaData>(sagaId, session, cancellationToken).ConfigureAwait(false);
        return SetConcurrency(result, context);
    }

    internal Task<Concurrency<TSagaData>> Get<TSagaData>(Guid sagaId, ISynchronizedStorageSession session, CancellationToken cancellationToken = default)
        where TSagaData : class, IContainSagaData
    {
        var sagaInfo = sagaInfoCache.GetInfo(typeof(TSagaData));
        var probesTimeouts = ProbesTimeouts(sagaInfo, sagaInfo.GetBySagaIdWithTimeoutProbeCommand);
        return GetSagaData<TSagaData>(session, probesTimeouts ? sagaInfo.GetBySagaIdWithTimeoutProbeCommand : sagaInfo.GetBySagaIdCommand, sagaInfo,
            appendParameters: (parameterBuilder, append) =>
            {
                var parameter = parameterBuilder();
                sqlDialect.AddParameter(parameter, "Id", sagaId);
                append(parameter);
            }, probesTimeouts, cancellationToken);
    }

    // The probe rides along with the saga load, so it only runs for sagas whose timeouts table is known to be deployed.
    bool ProbesTimeouts(RuntimeSagaInfo sagaInfo, string probeCommand) =>
        timeoutState is not null && probeCommand is not null && timeoutState.IsEnabled(sagaInfo.SagaDataType);

    static async Task<Concurrency<TSagaData>> GetSagaData<TSagaData>(ISynchronizedStorageSession session, string commandText, RuntimeSagaInfo sagaInfo, ParameterAppender appendParameters, bool probesTimeouts, CancellationToken cancellationToken)
        where TSagaData : class, IContainSagaData
    {
        var sqlSession = session.SqlPersistenceSession();

        using (var command = sagaInfo.CreateCommand(sqlSession.Connection))
        {
            command.CommandText = commandText;
            command.Transaction = sqlSession.Transaction;
            var dbCommand = command.InnerCommand;
            appendParameters(dbCommand.CreateParameter, parameter => dbCommand.Parameters.Add(parameter));

            // SingleRow stops SqlClient from advancing to the timeout probe result set
            // to avoid loading into memory SequentialAccess is required which means each fields needs to be accessed
            using (var dataReader = await command.ExecuteReaderAsync(probesTimeouts ? CommandBehavior.SequentialAccess : CommandBehavior.SingleRow | CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false))
            {
                if (!await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return default;
                }

                var id = await dataReader.GetGuidAsync(0, cancellationToken: cancellationToken).ConfigureAwait(false);
                var sagaTypeVersionString = await dataReader.GetFieldValueAsync<string>(1, cancellationToken).ConfigureAwait(false);
                var sagaTypeVersion = Version.Parse(sagaTypeVersionString);
                var concurrency = await dataReader.GetFieldValueAsync<int>(2, cancellationToken).ConfigureAwait(false);
                ReadMetadata(dataReader, out var originator, out var originalMessageId);
                TSagaData sagaData;
                using (var textReader = dataReader.GetTextReader(4))
                {
                    sagaData = sagaInfo.FromString<TSagaData>(textReader, sagaTypeVersion);
                }

                sagaData.Id = id;
                sagaData.Originator = originator;
                sagaData.OriginalMessageId = originalMessageId;

                bool? hasTimeouts = null;
                if (probesTimeouts && await dataReader.NextResultAsync(cancellationToken).ConfigureAwait(false) && await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    hasTimeouts = Convert.ToBoolean(dataReader.GetValue(0));
                }

                return new Concurrency<TSagaData>(sagaData, concurrency, hasTimeouts);
            }
        }
    }

    static void ReadMetadata(DbDataReader dataReader, out string originator, out string originalMessageId)
    {
        using (var textReader = dataReader.GetTextReader(3))
        {
            var metadata = Serializer.Deserialize<Dictionary<string, string>>(textReader);
            metadata.TryGetValue("Originator", out originator);
            metadata.TryGetValue("OriginalMessageId", out originalMessageId);
        }
    }

    static void ValidatePropertyName<TSagaData>(string propertyName, RuntimeSagaInfo sagaInfo)
        where TSagaData : IContainSagaData
    {
        if (!sagaInfo.HasCorrelationProperty)
        {
            throw new Exception($"Cannot retrieve a {typeof(TSagaData).FullName} using property \'{propertyName}\'. The saga has no correlation property.");
        }
        if (propertyName != sagaInfo.CorrelationProperty)
        {
            throw new Exception($"Cannot retrieve a {typeof(TSagaData).FullName} using property \'{propertyName}\'. Can only be retrieve using the correlation property '{sagaInfo.CorrelationProperty}'");
        }
    }

    static TSagaData SetConcurrency<TSagaData>(Concurrency<TSagaData> result, ContextBag context)
        where TSagaData : class, IContainSagaData
    {
        if (result.Data == null)
        {
            return null;
        }
        context.Set("NServiceBus.Persistence.Sql.Concurrency", result.Version);
        SagaTimeoutState.Record(context, result.Data.Id, result.Data.GetType(), result.HasTimeouts);
        return result.Data;
    }
}