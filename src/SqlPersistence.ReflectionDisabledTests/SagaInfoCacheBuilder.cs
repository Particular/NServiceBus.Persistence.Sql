namespace NServiceBus.Persistence.Sql.ReflectionDisabledTests;

using System;
using System.Text.Json;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

static class SagaInfoCacheBuilder
{
    public const string EndpointName = "ReflectionDisabled";
    const string TablePrefix = EndpointName + "_";

    public static SagaInfoCache Build(SqlDialect sqlDialect, Action<SagaSettings> configure, params Type[] sagaTypes)
    {
        var metadata = new SagaMetadataCollection();
        metadata.AddRange(SagaMetadata.CreateMany(sagaTypes));
        var settings = new SettingsHolder();
        settings.Set(metadata);
        configure(new SagaSettings(settings));
        return SqlSagaFeature.BuildSagaInfoCache(sqlDialect, settings, TablePrefix, sagaName => sagaName);
    }

    public static void UseSourceGeneratedContext(SagaSettings sagaSettings) =>
        sagaSettings.SystemTextJsonOptions(new JsonSerializerOptions { TypeInfoResolver = ReflectionDisabledSagaDataContext.Default });
}
