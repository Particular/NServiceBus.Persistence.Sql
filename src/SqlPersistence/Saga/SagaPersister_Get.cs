using System;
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
        return GetSagaData<TSagaData>(session, commandText, sagaInfo, appendParameters, cancellationToken);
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
        var commandText = sagaInfo.GetByCorrelationPropertyCommand;
        return GetSagaData<TSagaData>(session, commandText, sagaInfo,
            appendParameters: (parameterBuilder, append) =>
            {
                var parameter = parameterBuilder();
                sqlDialect.AddParameter(parameter, "propertyValue", propertyValue);
                append(parameter);
            }, cancellationToken);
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
        return GetSagaData<TSagaData>(session, sagaInfo.GetBySagaIdCommand, sagaInfo,
            appendParameters: (parameterBuilder, append) =>
            {
                var parameter = parameterBuilder();
                sqlDialect.AddParameter(parameter, "Id", sagaId);
                append(parameter);
            }, cancellationToken);
    }

    static async Task<Concurrency<TSagaData>> GetSagaData<TSagaData>(ISynchronizedStorageSession session, string commandText, RuntimeSagaInfo sagaInfo, ParameterAppender appendParameters, CancellationToken cancellationToken)
        where TSagaData : class, IContainSagaData
    {
        var sqlSession = session.SqlPersistenceSession();

        using (var command = sagaInfo.CreateCommand(sqlSession.Connection))
        {
            command.CommandText = commandText;
            command.Transaction = sqlSession.Transaction;
            var dbCommand = command.InnerCommand;
            appendParameters(dbCommand.CreateParameter, parameter => dbCommand.Parameters.Add(parameter));

            // to avoid loading into memory SequentialAccess is required which means each fields needs to be accessed
            using (var dataReader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow | CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false))
            {
                if (!await dataReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return default;
                }

                var id = await dataReader.GetGuidAsync(0, cancellationToken: cancellationToken).ConfigureAwait(false);
                var sagaTypeVersionString = await dataReader.GetFieldValueAsync<string>(1, cancellationToken).ConfigureAwait(false);
                var sagaTypeVersion = Version.Parse(sagaTypeVersionString);
                var concurrency = await dataReader.GetFieldValueAsync<int>(2, cancellationToken).ConfigureAwait(false);
                var metadata = ReadMetadata(dataReader);
                var format = sagaInfo.ResolveRowFormat(metadata.DataFormat, concurrency, id);
                using (var textReader = dataReader.GetTextReader(4))
                {
                    var sagaData = sagaInfo.Deserialize<TSagaData>(textReader, sagaTypeVersion, format, id);
                    sagaData.Id = id;
                    sagaData.Originator = metadata.Originator;
                    sagaData.OriginalMessageId = metadata.OriginalMessageId;
                    var row = format == SagaDataFormat.SystemTextJson
                        ? new StoredSagaRow(SagaDataFormat.SystemTextJson, metadata.Originator, metadata.OriginalMessageId)
                        : StoredSagaRow.Newtonsoft;
                    return new Concurrency<TSagaData>(sagaData, concurrency, row);
                }
            }
        }
    }

    static StoredSagaMetadata ReadMetadata(DbDataReader dataReader)
    {
        using (var textReader = dataReader.GetTextReader(3))
        {
            return StoredSagaMetadata.Deserialize(textReader);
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
        var hasStoredRows = context.TryGet(StoredSagaRows.ContextKey, out StoredSagaRows storedRows);
        if (hasStoredRows || result.Row.Format == SagaDataFormat.SystemTextJson)
        {
            context.Set(StoredSagaRows.ContextKey, new StoredSagaRows(typeof(TSagaData), result.Data.Id, result.Row, storedRows));
        }
        return result.Data;
    }
}