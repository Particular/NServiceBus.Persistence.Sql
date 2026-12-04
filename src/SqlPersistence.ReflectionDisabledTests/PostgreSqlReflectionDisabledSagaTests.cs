namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Threading.Tasks;
using NUnit.Framework;
using static ReflectionDisabledSagas;

[PostgreSqlTest]
public class PostgreSqlReflectionDisabledSagaTests
{
    [SetUp]
    public void RecreateTables()
    {
        PostgreSqlSagaStore.RecreateTable(typeof(ContextSaga));
        PostgreSqlSagaStore.RecreateTable(typeof(NewtonsoftJsonSaga));
    }

    [Test]
    public Task SagaInSourceGeneratedContextIsSavedLoadedAndUpdated() =>
        SourceGeneratedSagaRoundTrip.Run(PostgreSqlSagaStore.Create(SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga), typeof(NewtonsoftJsonSaga)));

    [Test]
    public async Task SystemTextJsonRowOfSagaMissingFromContextFailsToLoad()
    {
        var store = PostgreSqlSagaStore.Create(SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga), typeof(NewtonsoftJsonSaga));
        var id = Guid.NewGuid();
        await store.InsertRow(typeof(NewtonsoftJsonSaga.SagaData), id, "{\"DataFormat\":\"SystemTextJson:1\"}", $"{{\"CorrelationProperty\":\"{id}\",\"Name\":\"theName\"}}");

        var exception = Assert.ThrowsAsync<Exception>(() => store.Get<NewtonsoftJsonSaga.SagaData>(id));

        Assert.That(exception.Message, Is.EqualTo($"The data of saga 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+NewtonsoftJsonSaga' with Id '{id}' is stored with System.Text.Json, but the System.Text.Json options have no type information for 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+NewtonsoftJsonSaga+SagaData'. Add the type to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."));
    }
}
