using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Logging;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using JsonSerializer = Newtonsoft.Json.JsonSerializer;

class SagaInfoCache
{
    static readonly ILog Log = LogManager.GetLogger<SagaInfoCache>();

    RetrieveVersionSpecificJsonSettings versionSpecificSettings;
    ConcurrentDictionary<Type, RuntimeSagaInfo> cache = new ConcurrentDictionary<Type, RuntimeSagaInfo>();
    JsonSerializer jsonSerializer;
    Func<TextReader, JsonReader> readerCreator;
    Func<TextWriter, JsonWriter> writerCreator;
    Func<StringBuilder, JsonWriter> stringBuilderWriterCreator;
    Func<string, string> nameFilter;
    string tablePrefix;
    SqlDialect sqlDialect;
    readonly List<string> startupWarnings = [];

    public SagaInfoCache(
        RetrieveVersionSpecificJsonSettings versionSpecificSettings,
        JsonSerializer jsonSerializer,
        Func<TextReader, JsonReader> readerCreator,
        Func<TextWriter, JsonWriter> writerCreator,
        string tablePrefix,
        SqlDialect sqlDialect,
        SagaMetadataCollection metadataCollection,
        Func<string, string> nameFilter,
        Func<StringBuilder, JsonWriter> stringBuilderWriterCreator = null,
        SagaSerializationSettings serialization = null)
    {
        this.versionSpecificSettings = versionSpecificSettings;
        this.writerCreator = writerCreator;
        this.stringBuilderWriterCreator = stringBuilderWriterCreator;
        this.readerCreator = readerCreator;
        this.jsonSerializer = jsonSerializer;
        this.tablePrefix = tablePrefix;
        this.sqlDialect = sqlDialect;
        this.nameFilter = nameFilter;
        Serialization = serialization ?? SagaSerializationSettings.Default;
        Initialize(metadataCollection);
    }

    void Initialize(SagaMetadataCollection metadataCollection)
    {
        foreach (var metadata in metadataCollection)
        {
            var sagaDataType = metadata.SagaEntityType;
            if (cache.TryGetValue(sagaDataType, out var existing))
            {
                throw new Exception($"The saga data '{sagaDataType.FullName}' is being used by both '{existing.SagaType}' and '{metadata.SagaType.FullName}'. Saga data can only be used by one saga.");
            }
            var sagaInfo = BuildSagaInfo(sagaDataType, metadata);
            cache[sagaDataType] = sagaInfo;
            if (sagaInfo.CorrelationProperty != null && !metadata.TryGetCorrelationProperty(out var _))
            {
                throw new Exception($"The saga '{metadata.SagaType.FullName}' defines a correlation property '{sagaInfo.CorrelationProperty}' which is not mapped to any message. Either map it or remove it from the saga definition.");
            }
            ValidateNewInstanceFormat(metadata, sagaInfo);
        }
        WarnAboutPerSagaSettingsOfSagasNotHosted(metadataCollection);
    }

    void ValidateNewInstanceFormat(SagaMetadata metadata, RuntimeSagaInfo sagaInfo)
    {
        if (sagaInfo.NewInstanceFormat == SagaDataFormat.NewtonsoftJson)
        {
            if (!SagaSerializationSwitches.NewtonsoftJsonSupported)
            {
                var sagaType = metadata.SagaType.FullName;
                throw new Exception($"Saga '{sagaType}' stores new instances with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch '{SagaSerializationSwitches.NewtonsoftJsonSupportedName}'. Store new instances with System.Text.Json, for example with SagaSettings().NewInstanceSerializer<{sagaType}>(SagaDataSerializer.SystemTextJson), or enable the switch.");
            }
            return;
        }

        var result = SagaDataContractValidator.Validate(metadata.SagaType, metadata.SagaEntityType, Serialization.SystemTextJsonOptions, Serialization.TypeInfoResolverSupplied);
        if (result.Errors.Count > 0)
        {
            throw result.Errors[0];
        }
        foreach (var warning in result.Warnings)
        {
            AddStartupWarning(warning);
        }
    }

    void WarnAboutPerSagaSettingsOfSagasNotHosted(SagaMetadataCollection metadataCollection)
    {
        if (Serialization.PerSaga is null)
        {
            return;
        }

        var hostedSagaTypes = new HashSet<Type>(metadataCollection.Select(metadata => metadata.SagaType));
        foreach (var sagaType in Serialization.PerSaga.Keys.Where(sagaType => !hostedSagaTypes.Contains(sagaType)))
        {
            AddStartupWarning($"SagaSettings().NewInstanceSerializer<{sagaType.FullName}>() is configured, but the endpoint does not host saga '{sagaType.FullName}'. The setting is ignored.");
        }
    }

    public SagaSerializationSettings Serialization { get; }

    public IReadOnlyList<string> StartupWarnings => startupWarnings;

    void AddStartupWarning(string warning)
    {
        startupWarnings.Add(warning);
        Log.Warn(warning);
    }

    public RuntimeSagaInfo GetInfo(Type sagaDataType)
    {
        if (cache.TryGetValue(sagaDataType, out var value))
        {
            return value;
        }
        throw new Exception($"Could not find RuntimeSagaInfo for {sagaDataType.FullName}.");
    }

    RuntimeSagaInfo BuildSagaInfo(Type sagaDataType, SagaMetadata metadata)
    {
        return new RuntimeSagaInfo(
            sagaDataType: sagaDataType,
            versionSpecificSettings: versionSpecificSettings,
            metadata: metadata,
            jsonSerializer: jsonSerializer,
            readerCreator: readerCreator,
            writerCreator: writerCreator,
            tablePrefix: tablePrefix,
            sqlDialect: sqlDialect,
            nameFilter: nameFilter,
            stringBuilderWriterCreator: stringBuilderWriterCreator,
            serialization: Serialization);
    }
}