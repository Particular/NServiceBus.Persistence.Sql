namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Data.Common;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NpgsqlTypes;
using NServiceBus.Extensibility;
using NServiceBus.Persistence.Sql.ScriptBuilder;
using NServiceBus.Sagas;
using NServiceBus.Transport;
using static ReflectionDisabledSagas;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

sealed class PostgreSqlSagaStore
{
    static readonly SqlDialect Dialect = new SqlDialect.PostgreSql
    {
        JsonBParameterModifier = parameter => ((Npgsql.NpgsqlParameter)parameter).NpgsqlDbType = NpgsqlDbType.Jsonb
    };

    readonly SagaInfoCache infoCache;
    readonly SagaPersister persister;

    PostgreSqlSagaStore(SagaInfoCache infoCache)
    {
        this.infoCache = infoCache;
        persister = new SagaPersister(infoCache, Dialect);
    }

    public static PostgreSqlSagaStore Create(Action<SagaSettings> configure, params Type[] sagaTypes) =>
        new(SagaInfoCacheBuilder.Build(Dialect, configure, sagaTypes));

    public static void RecreateTable(Type sagaType)
    {
        var definition = new SagaDefinition(
            tableSuffix: sagaType.Name,
            name: sagaType.Name,
            correlationProperty: new CorrelationProperty(name: nameof(ContextSaga.SagaData.CorrelationProperty), type: CorrelationPropertyType.String));
        using var connection = PostgreSqlConnectionBuilder.Build();
        connection.Open();
        connection.ExecuteCommand(SagaScriptBuilder.BuildDropScript(definition, BuildSqlDialect.PostgreSql), SagaInfoCacheBuilder.EndpointName);
        connection.ExecuteCommand(SagaScriptBuilder.BuildCreateScript(definition, BuildSqlDialect.PostgreSql), SagaInfoCacheBuilder.EndpointName);
    }

    public async Task Save(IContainSagaData sagaData, string correlationValue, CancellationToken cancellationToken = default)
    {
        await using var connection = PostgreSqlConnectionBuilder.Build();
        using var session = new StorageSession(new SingleConnectionManager(connection), infoCache, Dialect);
        await session.Open(null, cancellationToken);
        await persister.Save(sagaData, new SagaCorrelationProperty(nameof(ContextSaga.SagaData.CorrelationProperty), correlationValue), session, new ContextBag(), cancellationToken);
        await session.CompleteAsync(cancellationToken);
    }

    public async Task<TSagaData> Get<TSagaData>(Guid id, CancellationToken cancellationToken = default) where TSagaData : class, IContainSagaData
    {
        await using var connection = PostgreSqlConnectionBuilder.Build();
        using var session = new StorageSession(new SingleConnectionManager(connection), infoCache, Dialect);
        await session.Open(null, cancellationToken);
        var sagaData = await persister.Get<TSagaData>(id, session, new ContextBag(), cancellationToken);
        await session.CompleteAsync(cancellationToken);
        return sagaData;
    }

    public async Task GetAndUpdate<TSagaData>(Guid id, Action<TSagaData> change, CancellationToken cancellationToken = default) where TSagaData : class, IContainSagaData
    {
        await using var connection = PostgreSqlConnectionBuilder.Build();
        using var session = new StorageSession(new SingleConnectionManager(connection), infoCache, Dialect);
        await session.Open(null, cancellationToken);
        var context = new ContextBag();
        var sagaData = await persister.Get<TSagaData>(id, session, context, cancellationToken);
        change(sagaData);
        await persister.Update(sagaData, session, context, cancellationToken);
        await session.CompleteAsync(cancellationToken);
    }

    public async Task InsertRow(Type sagaDataType, Guid id, string metadata, string data, CancellationToken cancellationToken = default)
    {
        var sagaInfo = infoCache.GetInfo(sagaDataType);
        await using var connection = PostgreSqlConnectionBuilder.Build();
        await connection.OpenAsync(cancellationToken);
        using var command = sagaInfo.CreateCommand(connection);
        command.CommandText = sagaInfo.SaveCommand;
        command.AddParameter("Id", id);
        command.AddParameter("Metadata", metadata);
        command.AddJsonParameter("Data", data);
        command.AddParameter("PersistenceVersion", new Version(9, 1, 1));
        command.AddParameter("SagaTypeVersion", sagaInfo.CurrentVersion);
        command.AddParameter("CorrelationId", id.ToString());
        await command.ExecuteNonQueryEx(cancellationToken);
    }

    public async Task<(string DataFormat, int Concurrency)> ReadRow(Type sagaDataType, Guid id, CancellationToken cancellationToken = default)
    {
        var sagaInfo = infoCache.GetInfo(sagaDataType);
        await using var connection = PostgreSqlConnectionBuilder.Build();
        await connection.OpenAsync(cancellationToken);
        using var command = sagaInfo.CreateCommand(connection);
        command.CommandText = $"select \"Metadata\", \"Concurrency\" from {sagaInfo.TableName} where \"Id\" = @Id";
        command.AddParameter("Id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        using var metadata = JsonDocument.Parse(reader.GetString(0));
        return (metadata.RootElement.GetProperty("DataFormat").GetString(), reader.GetInt32(1));
    }

    sealed class SingleConnectionManager(DbConnection connection) : IConnectionManager
    {
        public DbConnection BuildNonContextual() => connection;

        public DbConnection Build(IncomingMessage incomingMessage) => connection;
    }
}
