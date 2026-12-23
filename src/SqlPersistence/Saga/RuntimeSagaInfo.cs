using System;
using System.Data.Common;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;

class RuntimeSagaInfo
{
    public Type SagaType;
    SqlDialect sqlDialect;
    readonly NewtonsoftSagaDataSerializer newtonsoftSerializer;
    readonly SystemTextJsonSagaDataSerializer systemTextJsonSerializer;
    public readonly SagaDataFormat NewInstanceFormat;
    public readonly NewInstanceSerializerSource NewInstanceFormatSource;
    public readonly Version CurrentVersion;
    public readonly string CompleteCommand;
    public readonly Func<string, string> SelectFromCommandBuilder;
    public readonly string GetBySagaIdCommand;
    public readonly string SaveCommand;
    public readonly string UpdateCommand;
    public readonly string UpdateWithMetadataCommand;
    public readonly Func<IContainSagaData, object> TransitionalAccessor;
    public readonly bool HasCorrelationProperty;
    public readonly bool HasTransitionalCorrelationProperty;
    public readonly string CorrelationProperty;
    public readonly string TransitionalCorrelationProperty;
    public readonly string GetByCorrelationPropertyCommand;
    public readonly string TableName;

    public RuntimeSagaInfo(
        Type sagaDataType,
        RetrieveVersionSpecificJsonSettings versionSpecificSettings,
        SagaMetadata metadata,
        JsonSerializer jsonSerializer,
        Func<TextReader, JsonReader> readerCreator,
        Func<TextWriter, JsonWriter> writerCreator,
        string tablePrefix,
        SqlDialect sqlDialect,
        Func<string, string> nameFilter,
        Func<StringBuilder, JsonWriter> stringBuilderWriterCreator = null,
        SagaSerializationSettings serialization = null)
    {
        SagaType = metadata.SagaType;
        this.sqlDialect = sqlDialect;
        if (SagaSerializationSwitches.NewtonsoftJsonSupported)
        {
            newtonsoftSerializer = new NewtonsoftSagaDataSerializer(sagaDataType, versionSpecificSettings, jsonSerializer, readerCreator, writerCreator, stringBuilderWriterCreator, sqlDialect);
        }
        CurrentVersion = sagaDataType.Assembly.GetFileVersion();
        var sqlSagaAttributeData = SqlSagaTypeDataReader.GetTypeData(metadata);

        serialization ??= SagaSerializationSettings.Default;
        if (!Enum.IsDefined(sqlSagaAttributeData.NewInstanceSerializer))
        {
            throw new Exception($"Saga '{SagaType.FullName}' has an undefined SqlSagaAttribute.NewInstanceSerializer value '{sqlSagaAttributeData.NewInstanceSerializer}'.");
        }
        var (newInstanceSerializer, newInstanceSerializerSource) = NewInstanceSerializerResolver.Resolve(SagaType, serialization.PerSaga, sqlSagaAttributeData.NewInstanceSerializer, serialization.EndpointDefault);
        NewInstanceFormat = newInstanceSerializer == SagaDataSerializer.SystemTextJson ? SagaDataFormat.SystemTextJson : SagaDataFormat.NewtonsoftJson;
        NewInstanceFormatSource = newInstanceSerializerSource;
        systemTextJsonSerializer = new SystemTextJsonSagaDataSerializer(sagaDataType, serialization.SystemTextJsonOptions);

        var tableSuffix = nameFilter(sqlSagaAttributeData.TableSuffix);

        TableName = sqlDialect.GetSagaTableName(tablePrefix, tableSuffix);

        CompleteCommand = sqlDialect.BuildCompleteCommand(TableName);
        SelectFromCommandBuilder = sqlDialect.BuildSelectFromCommand(TableName);
        GetBySagaIdCommand = sqlDialect.BuildGetBySagaIdCommand(TableName);
        SaveCommand = sqlDialect.BuildSaveCommand(sqlSagaAttributeData.CorrelationProperty, sqlSagaAttributeData.TransitionalCorrelationProperty, TableName);
        UpdateCommand = sqlDialect.BuildUpdateCommand(sqlSagaAttributeData.TransitionalCorrelationProperty, TableName);
        UpdateWithMetadataCommand = sqlDialect.BuildUpdateWithMetadataCommand(sqlSagaAttributeData.TransitionalCorrelationProperty, TableName);

        CorrelationProperty = sqlSagaAttributeData.CorrelationProperty;
        HasCorrelationProperty = CorrelationProperty != null;
        if (HasCorrelationProperty)
        {
            GetByCorrelationPropertyCommand = sqlDialect.BuildGetByPropertyCommand(sqlSagaAttributeData.CorrelationProperty, TableName);
        }

        TransitionalCorrelationProperty = sqlSagaAttributeData.TransitionalCorrelationProperty;
        HasTransitionalCorrelationProperty = TransitionalCorrelationProperty != null;
        if (HasTransitionalCorrelationProperty)
        {
            TransitionalAccessor = sagaDataType.GetPropertyAccessor<IContainSagaData>(TransitionalCorrelationProperty);
        }
    }

    public bool NewtonsoftJsonSupported => newtonsoftSerializer != null;

    public CommandWrapper CreateCommand(DbConnection connection)
    {
        return sqlDialect.CreateCommand(connection);
    }

    public string ToJson(IContainSagaData sagaData)
    {
        var writer = new PooledCharTextWriter();
        try
        {
            ToJson(sagaData, writer);
            return writer.ToString();
        }
        finally
        {
            writer.ReturnBuffer();
        }
    }

    public void ToJson(IContainSagaData sagaData, TextWriter textWriter) => newtonsoftSerializer.Serialize(sagaData, textWriter);

    public string Serialize(IContainSagaData sagaData, SagaDataFormat format) =>
        format == SagaDataFormat.SystemTextJson ? systemTextJsonSerializer.Serialize(sagaData) : ToJson(sagaData);

    public SagaDataFormat ResolveRowFormat(string dataFormatMarker, int concurrency, Guid sagaId) =>
        SagaDataFormatMarker.Evaluate(dataFormatMarker, concurrency, out var formatName) switch
        {
            SagaDataFormatMarkerOutcome.NoMarker => SagaDataFormat.NewtonsoftJson,
            SagaDataFormatMarkerOutcome.Stale => SagaDataFormat.NewtonsoftJson,
            SagaDataFormatMarkerOutcome.SystemTextJson => SagaDataFormat.SystemTextJson,
            SagaDataFormatMarkerOutcome.UnknownFormat => throw new Exception($"The data of saga '{SagaType.FullName}' with Id '{sagaId}' is stored in the format '{formatName}', which this version of NServiceBus.Persistence.Sql cannot read. A newer version probably wrote it. Upgrade this endpoint instance."),
            SagaDataFormatMarkerOutcome.Malformed => throw UnrecognizedDataFormatMarker(dataFormatMarker, sagaId),
            _ => throw UnrecognizedDataFormatMarker(dataFormatMarker, sagaId)
        };

    Exception UnrecognizedDataFormatMarker(string dataFormatMarker, Guid sagaId) =>
        new($"The saga row of '{SagaType.FullName}' with Id '{sagaId}' has an unrecognized data format marker '{dataFormatMarker}' in its Metadata column.");

    public TSagaData Deserialize<TSagaData>(TextReader textReader, Version storedSagaTypeVersion, SagaDataFormat format, Guid sagaId)
        where TSagaData : IContainSagaData
    {
        if (format == SagaDataFormat.SystemTextJson)
        {
            if (!systemTextJsonSerializer.HasTypeInfo)
            {
                throw new Exception($"The data of saga '{SagaType.FullName}' with Id '{sagaId}' is stored with System.Text.Json, but the System.Text.Json options have no type information for '{systemTextJsonSerializer.SagaDataType.FullName}'. Add the type to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...).");
            }
            return (TSagaData)systemTextJsonSerializer.Deserialize(textReader);
        }
        if (newtonsoftSerializer is null)
        {
            throw new Exception($"The data of saga '{SagaType.FullName}' with Id '{sagaId}' is stored with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch '{SagaSerializationSwitches.NewtonsoftJsonSupportedName}'.");
        }
        return newtonsoftSerializer.Deserialize<TSagaData>(textReader, storedSagaTypeVersion);
    }

    public TSagaData FromString<TSagaData>(TextReader textReader, Version storedSagaTypeVersion)
        where TSagaData : IContainSagaData =>
        newtonsoftSerializer.Deserialize<TSagaData>(textReader, storedSagaTypeVersion);
}
