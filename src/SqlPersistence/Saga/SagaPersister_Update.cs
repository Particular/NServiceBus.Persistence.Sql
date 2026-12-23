using System;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Persistence;

partial class SagaPersister
{
    public Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var concurrency = GetConcurrency(context);
        var sagaDataType = sagaData.GetType();
        var sagaInfo = sagaInfoCache.GetInfo(sagaDataType);
        var row = context.TryGet(StoredSagaRows.ContextKey, out StoredSagaRows storedRows) ? storedRows.Find(sagaDataType, sagaData.Id) : null;
        if (row is null && !sagaInfo.NewtonsoftJsonSupported)
        {
            throw new Exception($"Cannot update saga '{sagaInfo.SagaType.FullName}' with Id '{sagaData.Id}' because no load in this context read it as a System.Text.Json row, and Newtonsoft.Json saga serialization is disabled by the runtime switch '{SagaSerializationSwitches.NewtonsoftJsonSupportedName}'. Load the saga with the same context before updating it.");
        }
        return Update(sagaData, session, sagaInfo, concurrency, row ?? StoredSagaRow.Newtonsoft, cancellationToken);
    }

    internal Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, int concurrency, CancellationToken cancellationToken = default) =>
        Update(sagaData, session, concurrency, StoredSagaRow.Newtonsoft, cancellationToken);

    internal Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, int concurrency, StoredSagaRow row, CancellationToken cancellationToken = default) =>
        Update(sagaData, session, sagaInfoCache.GetInfo(sagaData.GetType()), concurrency, row, cancellationToken);

    async Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, RuntimeSagaInfo sagaInfo, int concurrency, StoredSagaRow row, CancellationToken cancellationToken)
    {
        var sqlSession = session.SqlPersistenceSession();

        using (var command = sagaInfo.CreateCommand(sqlSession.Connection))
        {
            var isSystemTextJsonRow = row.Format == SagaDataFormat.SystemTextJson;
            command.CommandText = isSystemTextJsonRow ? sagaInfo.UpdateWithMetadataCommand : sagaInfo.UpdateCommand;
            command.Transaction = sqlSession.Transaction;
            command.AddParameter("Id", sagaData.Id);
            command.AddParameter("PersistenceVersion", StaticVersions.PersistenceVersion);
            command.AddParameter("SagaTypeVersion", sagaInfo.CurrentVersion);
            command.AddJsonParameter("Data", sqlDialect.BuildSagaData(command, sagaInfo, sagaData, row.Format));
            command.AddParameter("Concurrency", concurrency);
            if (isSystemTextJsonRow)
            {
                // Metadata comes from the row as read, not from the saga data, and its stamp is the Concurrency this statement writes.
                var metadata = new StoredSagaMetadata(row.Originator, row.OriginalMessageId, SagaDataFormatMarker.Create(SagaDataFormat.SystemTextJson, concurrency + 1));
                command.AddParameter("Metadata", metadata.Serialize());
            }
            AddTransitionalParameter(sagaData, sagaInfo, command);
            var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected != 1)
            {
                throw new Exception($"Optimistic concurrency violation when trying to save saga {sagaInfo.SagaType.FullName} {sagaData.Id}. Expected version {concurrency}.");
            }
        }
    }
}