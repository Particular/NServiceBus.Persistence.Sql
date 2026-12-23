namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Text.Json;
using NUnit.Framework;
using static ReflectionDisabledSagas;

[TestFixture]
public class ReflectionDisabledStartupTests
{
    [Test]
    public void ReflectionIsDisabledByDefault() => Assert.That(JsonSerializer.IsReflectionEnabledByDefault, Is.False);

    [Test]
    public void SagaInSourceGeneratedContextStartsWithoutWarnings()
    {
        var infoCache = SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(infoCache.GetInfo(typeof(ContextSaga.SagaData)).NewInstanceFormat, Is.EqualTo(SagaDataFormat.SystemTextJson));
            Assert.That(infoCache.StartupWarnings, Is.Empty);
        }
    }

    [Test]
    public void SagaMissingFromSourceGeneratedContextFailsStartup()
    {
        var exception = Assert.Throws<Exception>(() => SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(ContextSaga), typeof(MissingFromContextSaga)));

        Assert.That(exception.Message, Is.EqualTo("Saga 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga+SagaData'. Add [JsonSerializable(typeof(NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga+SagaData))] to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."));
    }

    [Test]
    public void SagaWithoutOptionsFailsStartup()
    {
        var exception = Assert.Throws<Exception>(() => SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), _ => { }, typeof(MissingFromContextSaga)));

        Assert.That(exception.Message, Is.EqualTo("Saga 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type 'NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga+SagaData'. Reflection-based serialization is disabled, which is the default for trimmed and Native AOT applications. Add [JsonSerializable(typeof(NServiceBus.Persistence.Sql.ReflectionDisabledTests.ReflectionDisabledSagas+MissingFromContextSaga+SagaData))] to a JsonSerializerContext and pass options that use it to SagaSettings().SystemTextJsonOptions(...)."));
    }

    [Test]
    public void NewtonsoftJsonSagaWithoutTypeInformationStarts()
    {
        var infoCache = SagaInfoCacheBuilder.Build(new SqlDialect.PostgreSql(), SagaInfoCacheBuilder.UseSourceGeneratedContext, typeof(NewtonsoftJsonSaga));

        Assert.That(infoCache.GetInfo(typeof(NewtonsoftJsonSaga.SagaData)).NewInstanceFormat, Is.EqualTo(SagaDataFormat.NewtonsoftJson));
    }
}
