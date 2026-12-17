namespace SqlServerMicrosoftData
{
    using System;
    using System.Collections.Generic;
    using System.Data.Common;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Data.SqlClient;
    using Newtonsoft.Json;
    using NServiceBus;
    using NServiceBus.Persistence.Sql;
    using NServiceBus.Persistence.Sql.ScriptBuilder;
    using NServiceBus.Sagas;
    using NServiceBus.Transport;
    using NUnit.Framework;

    // SQL Server limits an identifier to 128 characters. The timeouts table name is <prefix><suffix>_Timeouts.
    [TestFixture, SqlServerTest]
    public class SqlServerSagaTimeoutsTableNameTests
    {
        const int IdentifierLimit = 128;
        const string TimeoutsSuffix = "_Timeouts";
        const string SagaName = "SagaWithCorrelation";

        [TestCase(false)]
        [TestCase(true)]
        public void The_timeouts_table_is_skipped_when_its_name_exceeds_128_characters(bool exceedsLimit)
        {
            var tableNameLength = IdentifierLimit - TimeoutsSuffix.Length + (exceedsLimit ? 1 : 0);

            AssertCreateAndDrop("Endpoint", tableNameLength, expectedTimeoutsTable: !exceedsLimit);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void The_table_prefix_counts_towards_the_limit(bool exceedsLimit)
        {
            var endpointName = new string('e', 100);
            var tableNameLength = IdentifierLimit - TimeoutsSuffix.Length + (exceedsLimit ? 1 : 0);

            AssertCreateAndDrop(endpointName, tableNameLength, expectedTimeoutsTable: !exceedsLimit);
        }

        [Test]
        public async Task Startup_check_and_persister_use_a_timeouts_table_of_exactly_128_characters()
        {
            var endpointName = "Endpoint";
            var suffix = SuffixFor(endpointName, IdentifierLimit - TimeoutsSuffix.Length);
            CreateTables(endpointName, suffix);
            try
            {
                var (state, result) = await RunStartupCheck(endpointName, suffix, optedInMultiTenant: false, probeDatabase: true, TestContext.CurrentContext.CancellationToken);

                Assert.Multiple(() =>
                {
                    Assert.That(result, Is.Empty);
                    Assert.That(state.IsEnabled(typeof(SagaPersisterTests.SagaWithCorrelation.SagaData)), Is.True);
                });
                await SaveAndGetSaga(endpointName, suffix, state, TestContext.CurrentContext.CancellationToken);
            }
            finally
            {
                DropTables(endpointName, suffix);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task A_saga_with_a_129_character_timeouts_table_name_is_opted_out_and_loads_without_the_probe(bool multiTenant)
        {
            var endpointName = "Endpoint";
            var suffix = SuffixFor(endpointName, IdentifierLimit - TimeoutsSuffix.Length + 1);
            CreateTables(endpointName, suffix);
            try
            {
                var (state, result) = await RunStartupCheck(endpointName, suffix, optedInMultiTenant: multiTenant, probeDatabase: !multiTenant, TestContext.CurrentContext.CancellationToken);

                Assert.Multiple(() =>
                {
                    Assert.That(result, Does.ContainKey(typeof(SagaPersisterTests.SagaWithCorrelation.SagaData)));
                    Assert.That(result[typeof(SagaPersisterTests.SagaWithCorrelation.SagaData)], Does.Contain("identifier length limit"));
                    Assert.That(state.IsEnabled(typeof(SagaPersisterTests.SagaWithCorrelation.SagaData)), Is.False);
                });
                await SaveAndGetSaga(endpointName, suffix, state, TestContext.CurrentContext.CancellationToken);
            }
            finally
            {
                DropTables(endpointName, suffix);
            }
        }

        static void AssertCreateAndDrop(string endpointName, int tableNameLength, bool expectedTimeoutsTable)
        {
            var suffix = SuffixFor(endpointName, tableNameLength);
            var tablePrefix = $"{endpointName}_";
            var tableName = tablePrefix + suffix;
            var timeoutsTableName = tableName + TimeoutsSuffix;
            var definition = new SagaDefinition(tableSuffix: suffix, name: SagaName);
            var dropScript = SagaScriptBuilder.BuildDropScript(definition, BuildSqlDialect.MsSqlServer);
            var createScript = SagaScriptBuilder.BuildCreateScript(definition, BuildSqlDialect.MsSqlServer);

            using var connection = MsSqlMicrosoftDataClientConnectionBuilder.Build();
            connection.Open();
            try
            {
                connection.ExecuteCommand(dropScript, endpointName);
                connection.ExecuteCommand(createScript, endpointName);
                connection.ExecuteCommand(createScript, endpointName);

                Assert.Multiple(() =>
                {
                    Assert.That(timeoutsTableName.Length > IdentifierLimit, Is.EqualTo(!expectedTimeoutsTable), "test data is at the boundary");
                    Assert.That(TableExists(connection, tableName), Is.True, "saga table");
                    Assert.That(TimeoutsTableExists(connection, tableName), Is.EqualTo(expectedTimeoutsTable), "timeouts table");
                    Assert.That(new SqlDialect.MsSqlServer().TimeoutsTableNameIsTooLong(tablePrefix, suffix), Is.EqualTo(!expectedTimeoutsTable), "runtime flag");
                });

                connection.ExecuteCommand(dropScript, endpointName);
                connection.ExecuteCommand(dropScript, endpointName);

                Assert.Multiple(() =>
                {
                    Assert.That(TableExists(connection, tableName), Is.False, "saga table after drop");
                    Assert.That(TimeoutsTableExists(connection, tableName), Is.False, "timeouts table after drop");
                });
            }
            finally
            {
                connection.ExecuteCommand(dropScript, endpointName);
            }
        }

        static string SuffixFor(string endpointName, int tableNameLength) => new('s', tableNameLength - endpointName.Length - 1);

        static void CreateTables(string endpointName, string suffix)
        {
            var definition = new SagaDefinition(
                tableSuffix: suffix,
                name: SagaName,
                correlationProperty: new CorrelationProperty("CorrelationProperty", CorrelationPropertyType.String));
            using var connection = MsSqlMicrosoftDataClientConnectionBuilder.Build();
            connection.Open();
            connection.ExecuteCommand(SagaScriptBuilder.BuildDropScript(definition, BuildSqlDialect.MsSqlServer), endpointName);
            connection.ExecuteCommand(SagaScriptBuilder.BuildCreateScript(definition, BuildSqlDialect.MsSqlServer), endpointName);
        }

        static void DropTables(string endpointName, string suffix)
        {
            var definition = new SagaDefinition(tableSuffix: suffix, name: SagaName);
            using var connection = MsSqlMicrosoftDataClientConnectionBuilder.Build();
            connection.Open();
            connection.ExecuteCommand(SagaScriptBuilder.BuildDropScript(definition, BuildSqlDialect.MsSqlServer), endpointName);
        }

        static bool TableExists(SqlConnection connection, string name)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "select count(*) from sys.tables where schema_id = schema_id('dbo') and name = @name";
            command.Parameters.AddWithValue("name", name);
            return (int)command.ExecuteScalar() > 0;
        }

        static bool TimeoutsTableExists(SqlConnection connection, string tableName)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "select count(*) from sys.tables where schema_id = schema_id('dbo') and name like @name";
            command.Parameters.AddWithValue("name", tableName + "[_]Timeouts%");
            return (int)command.ExecuteScalar() > 0;
        }

        static (SagaInfoCache, SagaTimeoutState, SqlDialect) CreateRuntime(string endpointName, string suffix)
        {
            var dialect = new SqlDialect.MsSqlServer();
            var metadata = new SagaMetadataCollection();
            metadata.AddRange(SagaMetadata.CreateMany([typeof(SagaPersisterTests.SagaWithCorrelation)]));
            var cache = new SagaInfoCache(null, Serializer.JsonSerializer, reader => new JsonTextReader(reader), writer => new JsonTextWriter(writer), $"{endpointName}_", dialect, metadata, _ => suffix);
            return (cache, new SagaTimeoutState(), dialect);
        }

        static async Task<(SagaTimeoutState, IReadOnlyDictionary<Type, string>)> RunStartupCheck(string endpointName, string suffix, bool optedInMultiTenant, bool probeDatabase, CancellationToken cancellationToken = default)
        {
            var (cache, state, dialect) = CreateRuntime(endpointName, suffix);
            var check = new SagaTimeoutStartupCheck(cache, dialect, state, $"{endpointName}_", new SagaTimeoutStartupCheck.Inputs
            {
                ConnectionManager = probeDatabase ? new ConnectionManager(MsSqlMicrosoftDataClientConnectionBuilder.Build) : null,
                MultiTenantOptedIn = optedInMultiTenant
            });
            var result = await check.FindUnmanageableSagas([typeof(SagaPersisterTests.SagaWithCorrelation.SagaData)], cancellationToken);
            return (state, result);
        }

        static async Task SaveAndGetSaga(string endpointName, string suffix, SagaTimeoutState state, CancellationToken cancellationToken = default)
        {
            var (cache, _, dialect) = CreateRuntime(endpointName, suffix);
            var persister = new SagaPersister(cache, dialect, state);
            var id = Guid.NewGuid();
            var sagaData = new SagaPersisterTests.SagaWithCorrelation.SagaData
            {
                Id = id,
                OriginalMessageId = "theOriginalMessageId",
                Originator = "theOriginator",
                SimpleProperty = "PropertyValue",
                CorrelationProperty = "theCorrelationProperty"
            };

            using var connection = MsSqlMicrosoftDataClientConnectionBuilder.Build();
            using var storageSession = new StorageSession(new ConnectionManager(() => connection), cache, dialect);
            await storageSession.Open(null, cancellationToken);

            await persister.Save(sagaData, storageSession, "theProperty", cancellationToken);
            var loaded = (await persister.Get<SagaPersisterTests.SagaWithCorrelation.SagaData>(id, storageSession, cancellationToken)).Data;

            Assert.That(loaded.SimpleProperty, Is.EqualTo("PropertyValue"));
        }

        sealed class ConnectionManager(Func<DbConnection> build) : IConnectionManager
        {
            public DbConnection BuildNonContextual() => build();

            public DbConnection Build(IncomingMessage incomingMessage, NServiceBus.Extensibility.ContextBag context) => build();
        }
    }
}
