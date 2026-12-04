namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Threading.Tasks;
using NUnit.Framework;
using static ReflectionDisabledSagas;

[PostgreSqlTest]
public class PostgreSqlNewtonsoftJsonSwitchOffSagaTests
{
    [SetUp]
    public void DisableNewtonsoftJsonAndRecreateTable()
    {
        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);
        PostgreSqlSagaStore.RecreateTable(typeof(ContextSaga));
    }

    [TearDown]
    public void EnableNewtonsoftJson() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);

    [Test]
    public Task SagaInSourceGeneratedContextIsSavedLoadedAndUpdated() =>
        SourceGeneratedSagaRoundTrip.Run(PostgreSqlSagaStore.Create(SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga)));

    [Test]
    public async Task NewtonsoftJsonRowFailsToLoad()
    {
        var store = PostgreSqlSagaStore.Create(SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga));
        var id = Guid.NewGuid();
        await store.InsertRow(typeof(ContextSaga.SagaData), id, "{}", $"{{\"CorrelationProperty\":\"{id}\",\"Name\":\"theName\"}}");

        var exception = Assert.ThrowsAsync<Exception>(() => store.Get<ContextSaga.SagaData>(id));

        Assert.That(exception.Message, Is.EqualTo($"The data of saga 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+ContextSaga' with Id '{id}' is stored with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'."));
    }
}
