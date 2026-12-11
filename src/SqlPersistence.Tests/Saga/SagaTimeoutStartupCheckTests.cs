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

        static SagaTimeoutStartupCheck CreateCheck(SagaTimeoutState state, bool multiTenantOptedIn)
        {
            var metadata = new SagaMetadataCollection();
            metadata.AddRange(SagaMetadata.CreateMany([typeof(Saga1)]));
            var dialect = new SqlDialect.MsSqlServer();
            var cache = new SagaInfoCache(null, Serializer.JsonSerializer, reader => new JsonTextReader(reader), writer => new JsonTextWriter(writer), "Endpoint_", dialect, metadata, name => name);
            return new SagaTimeoutStartupCheck(cache, dialect, state, "Endpoint_", new SagaTimeoutStartupCheck.Inputs { MultiTenantOptedIn = multiTenantOptedIn });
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
