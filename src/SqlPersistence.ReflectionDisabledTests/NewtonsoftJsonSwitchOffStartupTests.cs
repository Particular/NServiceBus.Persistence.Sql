namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using NUnit.Framework;
using static ReflectionDisabledSagas;

[TestFixture]
public class NewtonsoftJsonSwitchOffStartupTests
{
    [SetUp]
    public void DisableNewtonsoftJson() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);

    [TearDown]
    public void EnableNewtonsoftJson() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);

    [Test]
    public void NewtonsoftJsonSagaFailsStartup()
    {
        var exception = Assert.Throws<Exception>(() => SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga), typeof(NewtonsoftJsonSaga)));

        Assert.That(exception.Message, Is.EqualTo("Saga 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+NewtonsoftJsonSaga' stores new instances with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'. Store new instances with System.Text.Json, for example with SagaSettings().NewInstanceSerializer<NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+NewtonsoftJsonSaga>(SagaDataSerializer.SystemTextJson), or enable the switch."));
    }

    [Test]
    public void SystemTextJsonSagaStarts()
    {
        var infoCache = SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga));

        Assert.That(infoCache.GetInfo(typeof(ContextSaga.SagaData)).NewInstanceFormat, Is.EqualTo(SagaDataFormat.SystemTextJson));
    }
}
