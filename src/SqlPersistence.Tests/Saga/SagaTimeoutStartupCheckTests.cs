namespace NServiceBus.Persistence.Sql.Tests
{
    using System;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using NServiceBus.Sagas;
    using NUnit.Framework;

    [TestFixture]
    public class SagaTimeoutStartupCheckTests
    {
        [Test]
        public async Task Multi_tenant_endpoints_opt_every_saga_out_until_they_opt_in()
        {
            var state = new SagaTimeoutState();
            var check = CreateCheck(state, multiTenantOptedIn: false);

            var result = await check.FindUnmanageableSagas([typeof(SagaData)]);

            Assert.Multiple(() =>
            {
                Assert.That(result, Does.ContainKey(typeof(SagaData)));
                Assert.That(result[typeof(SagaData)], Does.Contain("EnableSagaTimeoutManagementForMultiTenancy"));
                Assert.That(state.IsEnabled(typeof(SagaData)), Is.False);
            });
        }

        [Test]
        public async Task Multi_tenant_endpoints_that_opted_in_keep_timeout_management()
        {
            var state = new SagaTimeoutState();
            var check = CreateCheck(state, multiTenantOptedIn: true);

            var result = await check.FindUnmanageableSagas([typeof(SagaData)]);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.Empty);
                Assert.That(state.IsEnabled(typeof(SagaData)), Is.True);
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Multi_tenant_endpoints_opt_out_a_saga_whose_timeouts_table_name_is_too_long_without_reading_a_database(bool multiTenantOptedIn)
        {
            var state = new SagaTimeoutState();
            var check = CreateCheck(state, multiTenantOptedIn, tablePrefix: "Endpoint_", tableSuffix: new string('s', 111));

            var result = await check.FindUnmanageableSagas([typeof(SagaData)]);

            Assert.Multiple(() =>
            {
                Assert.That(result[typeof(SagaData)], Does.Contain("identifier length limit"));
                Assert.That(state.IsEnabled(typeof(SagaData)), Is.False);
            });
        }

        [Test]
        public async Task A_long_table_prefix_makes_the_timeouts_table_name_too_long()
        {
            var state = new SagaTimeoutState();
            var check = CreateCheck(state, multiTenantOptedIn: true, tablePrefix: new string('p', 120) + "_", tableSuffix: "Saga");

            var result = await check.FindUnmanageableSagas([typeof(SagaData)]);

            Assert.That(result, Does.ContainKey(typeof(SagaData)));
        }

        [Test]
        public async Task Multi_tenant_endpoints_keep_timeout_management_for_a_timeouts_table_name_of_128_characters()
        {
            var state = new SagaTimeoutState();
            var check = CreateCheck(state, multiTenantOptedIn: true, tablePrefix: "Endpoint_", tableSuffix: new string('s', 110));

            var result = await check.FindUnmanageableSagas([typeof(SagaData)]);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.Empty);
                Assert.That(state.IsEnabled(typeof(SagaData)), Is.True);
            });
        }

        [TestCase(110, false)]
        [TestCase(111, true)]
        public void SQL_Server_limits_the_timeouts_table_name_to_128_characters(int suffixLength, bool expectedTooLong)
        {
            var dialect = new SqlDialect.MsSqlServer();

            Assert.That(dialect.TimeoutsTableNameIsTooLong("Endpoint_", new string('s', suffixLength)), Is.EqualTo(expectedTooLong));
        }

        static SagaTimeoutStartupCheck CreateCheck(SagaTimeoutState state, bool multiTenantOptedIn, string tablePrefix = "Endpoint_", string tableSuffix = null)
        {
            var metadata = new SagaMetadataCollection();
            metadata.AddRange(SagaMetadata.CreateMany([typeof(Saga1)]));
            var dialect = new SqlDialect.MsSqlServer();
            var cache = new SagaInfoCache(null, Serializer.JsonSerializer, reader => new JsonTextReader(reader), writer => new JsonTextWriter(writer), tablePrefix, dialect, metadata, name => tableSuffix ?? name);
            return new SagaTimeoutStartupCheck(cache, dialect, state, tablePrefix, new SagaTimeoutStartupCheck.Inputs { MultiTenantOptedIn = multiTenantOptedIn });
        }

        public class Saga1 : Saga<SagaData>, IAmStartedByMessages<StartMessage>
        {
            public System.Threading.Tasks.Task Handle(StartMessage message, IMessageHandlerContext context) => throw new NotImplementedException();

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Id2).ToMessage<StartMessage>(m => m.Id2);
        }

        public class SagaData : ContainSagaData
        {
            public string Id2 { get; set; }
        }

        public class StartMessage
        {
            public string Id2 { get; set; }
        }
    }
}
