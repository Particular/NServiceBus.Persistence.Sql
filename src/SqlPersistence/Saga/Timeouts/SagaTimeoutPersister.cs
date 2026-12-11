using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Persistence;
using NServiceBus.Sagas;

sealed class SagaTimeoutPersister(SagaInfoCache sagaInfoCache, SqlDialect sqlDialect, SagaTimeoutState state) : ISagaTimeoutPersister
{
    public async ValueTask<bool> HasTimeouts(Type sagaDataType, Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var loaded = GetLoadedSaga(sagaDataType, sagaId, context);
        if (!state.IsEnabled(loaded.SagaDataType))
        {
            return false;
        }

        if (loaded.HasTimeouts is { } known)
        {
            return known;
        }

        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.Probe;
        command.Transaction = sqlSession.Transaction;
        command.AddParameter("SagaId", sagaId);

        var result = await command.InnerCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        loaded.HasTimeouts = Convert.ToBoolean(result);
        return loaded.HasTimeouts.Value;
    }

    public async ValueTask<SagaTimeoutRecord> Get(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var loaded = GetLoadedSaga(sagaDataType, sagaId, context);
        if (!state.IsEnabled(loaded.SagaDataType))
        {
            return null;
        }

        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.Get;
        command.Transaction = sqlSession.Transaction;
        command.AddParameter("SagaId", sagaId);
        command.AddParameter("TimeoutId", timeoutId);

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRecord(reader, sagaDataType, sagaId) : null;
    }

    public async IAsyncEnumerable<SagaTimeoutRecord> Enumerate(Type sagaDataType, Guid sagaId, SagaTimeoutFilter filter, ISynchronizedStorageSession session, ContextBag context, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var loaded = GetLoadedSaga(sagaDataType, sagaId, context);
        if (!state.IsEnabled(loaded.SagaDataType) || loaded.HasTimeouts == false)
        {
            yield break;
        }

        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.BuildEnumerate(filter.TypeName is not null, filter.DueFrom is not null, filter.DueTo is not null);
        command.Transaction = sqlSession.Transaction;
        command.AddParameter("SagaId", sagaId);
        if (filter.TypeName is not null)
        {
            command.AddParameter("TypeName", filter.TypeName);
        }
        if (filter.DueFrom is { } dueFrom)
        {
            AddDueParameter(command, "DueFrom", dueFrom);
        }
        if (filter.DueTo is { } dueTo)
        {
            AddDueParameter(command, "DueTo", dueTo);
        }

        // The reader is not buffered, so a saga with many timeouts is never materialized here.
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return ReadRecord(reader, sagaDataType, sagaId);
        }
    }

    public async Task Request(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeout);

        var loaded = GetLoadedSaga(timeout.SagaDataType, timeout.SagaId, context);
        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.Insert;
        command.Transaction = sqlSession.Transaction;
        AddRecordParameters(command, timeout, includeTypeName: true);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        loaded.HasTimeouts = true;
    }

    public async Task Reschedule(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeout);

        var loaded = GetLoadedSaga(timeout.SagaDataType, timeout.SagaId, context);
        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.Update;
        command.Transaction = sqlSession.Transaction;
        AddRecordParameters(command, timeout, includeTypeName: false);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected != 1)
        {
            throw new InvalidOperationException($"Cannot reschedule timeout '{timeout.TimeoutId}' of saga {sagaInfo.SagaType.FullName} {timeout.SagaId} because it does not exist.");
        }
    }

    public Task Cancel(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default) =>
        Delete(sagaDataType, sagaId, timeoutId, session, context, cancellationToken);

    public Task MarkFired(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default) =>
        Delete(sagaDataType, sagaId, timeoutId, session, context, cancellationToken);

    async Task Delete(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken)
    {
        var loaded = GetLoadedSaga(sagaDataType, sagaId, context);
        var sagaInfo = sagaInfoCache.GetInfo(loaded.SagaDataType);
        var sqlSession = session.SqlPersistenceSession();

        using var command = sagaInfo.CreateCommand(sqlSession.Connection);
        command.CommandText = sagaInfo.TimeoutCommands.Delete;
        command.Transaction = sqlSession.Transaction;
        command.AddParameter("SagaId", sagaId);
        command.AddParameter("TimeoutId", timeoutId);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        // Another timeout may remain, so the next probe has to ask the database again.
        loaded.HasTimeouts = null;
    }

    void AddRecordParameters(CommandWrapper command, SagaTimeoutRecord timeout, bool includeTypeName)
    {
        command.AddParameter("SagaId", timeout.SagaId);
        command.AddParameter("TimeoutId", timeout.TimeoutId);
        command.AddParameter("MessageId", timeout.MessageId);
        command.AddParameter("Version", timeout.Version);
        if (includeTypeName)
        {
            command.AddParameter("TypeName", timeout.TypeName);
        }
        AddDueParameter(command, "DueUtc", timeout.DueAt);
        command.AddParameter("ContentType", timeout.ContentType);
        // A byte array is always bound, so an empty payload is not typed as a string by the provider.
        AddTypedParameter(command, "Payload", timeout.Payload.ToArray(), SqlDialect.TimeoutParameter.Payload);
        AddTypedParameter(command, "Headers", JsonSerializer.Serialize(timeout.Headers), SqlDialect.TimeoutParameter.LongText);
    }

    void AddDueParameter(CommandWrapper command, string name, DateTimeOffset value) =>
        AddTypedParameter(command, name, value.UtcDateTime, SqlDialect.TimeoutParameter.DueUtc);

    void AddTypedParameter(CommandWrapper command, string name, object value, SqlDialect.TimeoutParameter kind)
    {
        var parameter = command.InnerCommand.CreateParameter();
        sqlDialect.AddParameter(parameter, name, value);
        sqlDialect.ConfigureTimeoutParameter(parameter, kind);
        command.InnerCommand.Parameters.Add(parameter);
    }

    static SagaTimeoutRecord ReadRecord(DbDataReader reader, Type sagaDataType, Guid sagaId)
    {
        var due = DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        var contentType = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(6)) ?? [];
        // Providers differ in how they surface BLOB and empty values.
        var payload = reader.IsDBNull(7) ? [] : (byte[])reader.GetValue(7);

        return new SagaTimeoutRecord(
            reader.GetString(0),
            sagaId,
            sagaDataType,
            reader.GetString(1),
            Convert.ToInt64(reader.GetValue(2)),
            reader.GetString(3),
            new DateTimeOffset(due),
            contentType,
            payload,
            headers);
    }

    // The load cache only saves a query. It is dropped when it belongs to another saga type, and created when the saga was not loaded through this persister.
    static SagaTimeoutState.LoadedSaga GetLoadedSaga(Type sagaDataType, Guid sagaId, ContextBag context)
    {
        if (context is not null && context.TryGet(SagaTimeoutState.ContextKey(sagaId), out SagaTimeoutState.LoadedSaga loaded) && loaded.SagaDataType == sagaDataType)
        {
            return loaded;
        }

        loaded = new SagaTimeoutState.LoadedSaga(sagaDataType, null);
        context?.Set(SagaTimeoutState.ContextKey(sagaId), loaded);
        return loaded;
    }
}
