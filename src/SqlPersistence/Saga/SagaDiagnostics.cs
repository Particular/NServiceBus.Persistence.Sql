using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

// Serialized by Core's reflection-based startup diagnostics writer, so every member is a public property of a primitive, string, DTO or list.
sealed class SagaDiagnostics
{
    public const string SectionName = "NServiceBus.Persistence.Sql.Sagas";

    public bool CustomJsonSettings { get; init; }

    public bool VersionSpecificJsonSettings { get; init; }

    public bool CustomSagaWriter { get; init; }

    public bool CustomSagaReader { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SystemTextJsonDiagnostics SystemTextJson { get; init; }

    public static SagaDiagnostics Create(IReadOnlySettings settings, SagaInfoCache sagaInfoCache, SagaMetadataCollection sagaMetadata)
    {
        return new SagaDiagnostics
        {
            CustomJsonSettings = SagaSettings.GetJsonSerializerSettings(settings) != null,
            VersionSpecificJsonSettings = SagaSettings.GetVersionSettings(settings) != null,
            CustomSagaWriter = SagaSettings.GetTextWriterCreator(settings) != null || SagaSettings.GetWriterCreator(settings) != null,
            CustomSagaReader = SagaSettings.GetReaderCreator(settings) != null,
            SystemTextJson = SystemTextJsonDiagnostics.Create(sagaInfoCache, sagaMetadata)
        };
    }

    public sealed class SystemTextJsonDiagnostics
    {
        public bool CustomOptions { get; init; }

        public string TypeInfoResolver { get; init; }

        public bool ReflectionEnabledByDefault { get; init; }

        public bool NewtonsoftJsonSupported { get; init; }

        public string EndpointDefault { get; init; }

        public List<SagaEntry> Sagas { get; init; }

        public static SystemTextJsonDiagnostics Create(SagaInfoCache sagaInfoCache, SagaMetadataCollection sagaMetadata)
        {
            var serialization = sagaInfoCache.Serialization;
            var sagas = sagaMetadata
                .Select(metadata => (metadata, info: sagaInfoCache.GetInfo(metadata.SagaEntityType)))
                .ToList();

            var configured = serialization.CustomSystemTextJsonOptions
                             || serialization.EndpointDefault != SagaDataSerializer.Default
                             || serialization.PerSaga is { Count: > 0 }
                             || sagas.Any(saga => saga.info.NewInstanceFormatSource != NewInstanceSerializerSource.None)
                             || !SagaSerializationSwitches.NewtonsoftJsonSupported;
            if (!configured)
            {
                return null;
            }

            return new SystemTextJsonDiagnostics
            {
                CustomOptions = serialization.CustomSystemTextJsonOptions,
                TypeInfoResolver = serialization.TypeInfoResolverSupplied ? "Custom" : JsonSerializer.IsReflectionEnabledByDefault ? "Reflection" : "None",
                ReflectionEnabledByDefault = JsonSerializer.IsReflectionEnabledByDefault,
                NewtonsoftJsonSupported = SagaSerializationSwitches.NewtonsoftJsonSupported,
                EndpointDefault = serialization.EndpointDefault.ToString(),
                Sagas = sagas
                    .Select(saga => new SagaEntry
                    {
                        Saga = saga.metadata.SagaType.FullName,
                        NewInstances = saga.info.NewInstanceFormat.ToString(),
                        Source = saga.info.NewInstanceFormatSource.ToString()
                    })
                    .ToList()
            };
        }
    }

    public sealed class SagaEntry
    {
        public string Saga { get; init; }

        public string NewInstances { get; init; }

        public string Source { get; init; }
    }
}
