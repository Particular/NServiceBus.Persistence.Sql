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
    public readonly SagaDataFormat NewInstanceFormat;
    public readonly NewInstanceSerializerSource NewInstanceFormatSource;
    public readonly Version CurrentVersion;
    public readonly string CompleteCommand;
    public readonly Func<string, string> SelectFromCommandBuilder;
    public readonly string GetBySagaIdCommand;
    public readonly string SaveCommand;
    public readonly string UpdateCommand;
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

        var tableSuffix = nameFilter(sqlSagaAttributeData.TableSuffix);

        TableName = sqlDialect.GetSagaTableName(tablePrefix, tableSuffix);

        CompleteCommand = sqlDialect.BuildCompleteCommand(TableName);
        SelectFromCommandBuilder = sqlDialect.BuildSelectFromCommand(TableName);
        GetBySagaIdCommand = sqlDialect.BuildGetBySagaIdCommand(TableName);
        SaveCommand = sqlDialect.BuildSaveCommand(sqlSagaAttributeData.CorrelationProperty, sqlSagaAttributeData.TransitionalCorrelationProperty, TableName);
        UpdateCommand = sqlDialect.BuildUpdateCommand(sqlSagaAttributeData.TransitionalCorrelationProperty, TableName);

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

    public TSagaData Deserialize<TSagaData>(TextReader textReader, Version storedSagaTypeVersion, Guid sagaId)
        where TSagaData : IContainSagaData
    {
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
