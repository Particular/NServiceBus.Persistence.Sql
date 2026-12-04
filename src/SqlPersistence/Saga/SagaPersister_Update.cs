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
        var row = context.TryGet(StoredSagaRow.ContextKey, out StoredSagaRow storedRow) ? storedRow : StoredSagaRow.Newtonsoft;
        return Update(sagaData, session, GetConcurrency(context), row, cancellationToken);
    }

    internal Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, int concurrency, CancellationToken cancellationToken = default) =>
        Update(sagaData, session, concurrency, StoredSagaRow.Newtonsoft, cancellationToken);

    internal async Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, int concurrency, StoredSagaRow row, CancellationToken cancellationToken = default)
    {
        var sqlSession = session.SqlPersistenceSession();
        var sagaInfo = sagaInfoCache.GetInfo(sagaData.GetType());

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