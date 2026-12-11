using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using JsonSerializer = Newtonsoft.Json.JsonSerializer;

class RuntimeSagaInfo
{
    RetrieveVersionSpecificJsonSettings versionSpecificSettings;
    public Type SagaType;
    public Type SagaDataType { get; }

    JsonSerializer jsonSerializer;
    Func<TextReader, JsonReader> readerCreator;
    Func<TextWriter, JsonWriter> writerCreator;
    Func<StringBuilder, JsonWriter> stringBuilderWriterCreator;
    SqlDialect sqlDialect;
    ConcurrentDictionary<Version, JsonSerializer> deserializers;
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
    public readonly string TableSuffix;
    public readonly string TimeoutsTableName;
    public readonly bool TimeoutsTableNameIsTooLong;
    public readonly SqlDialect.SagaTimeoutCommands TimeoutCommands;
    public readonly string GetBySagaIdWithTimeoutProbeCommand;
    public readonly string GetByCorrelationPropertyWithTimeoutProbeCommand;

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
        Func<StringBuilder, JsonWriter> stringBuilderWriterCreator = null)
    {
        SagaDataType = sagaDataType;
        if (versionSpecificSettings != null)
        {
            deserializers = new ConcurrentDictionary<Version, JsonSerializer>();
        }
        this.versionSpecificSettings = versionSpecificSettings;
        SagaType = metadata.SagaType;
        this.jsonSerializer = jsonSerializer;
        this.readerCreator = readerCreator;
        this.writerCreator = writerCreator;
        this.stringBuilderWriterCreator = stringBuilderWriterCreator;
        this.sqlDialect = sqlDialect;
        CurrentVersion = sagaDataType.Assembly.GetFileVersion();
        var sqlSagaAttributeData = SqlSagaTypeDataReader.GetTypeData(metadata);
        var tableSuffix = nameFilter(sqlSagaAttributeData.TableSuffix);

        TableSuffix = tableSuffix;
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

        TimeoutsTableName = sqlDialect.GetSagaTimeoutsTableName(tablePrefix, tableSuffix);
        TimeoutsTableNameIsTooLong = sqlDialect.TimeoutsTableNameIsTooLong(tablePrefix, tableSuffix);
        TimeoutCommands = sqlDialect.BuildSagaTimeoutCommands(TimeoutsTableName);
        if (sqlDialect.SupportsBatchedTimeoutProbe)
        {
            var parameter = sqlDialect.ParameterPrefix;
            GetBySagaIdWithTimeoutProbeCommand = $"{GetBySagaIdCommand};{Environment.NewLine}{sqlDialect.BuildTimeoutProbeStatement(TimeoutsTableName, TableName, $"{sqlDialect.Column("Id")} = {parameter}Id")}";
            if (HasCorrelationProperty)
            {
                GetByCorrelationPropertyWithTimeoutProbeCommand = $"{GetByCorrelationPropertyCommand};{Environment.NewLine}{sqlDialect.BuildTimeoutProbeStatement(TimeoutsTableName, TableName, $"{sqlDialect.Column($"Correlation_{CorrelationProperty}")} = {parameter}propertyValue")}";
            }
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

    public void ToJson(IContainSagaData sagaData, TextWriter textWriter)
    {
        if (stringBuilderWriterCreator is null)
        {
            Serialize(sagaData, writerCreator(textWriter));
            return;
        }

        // Buffered because the obsolete factory accepts a StringBuilder, not the dialect's TextWriter.
        var builder = new StringBuilder();
        Serialize(sagaData, stringBuilderWriterCreator(builder));
        textWriter.Write(builder);
    }

    void Serialize(IContainSagaData sagaData, JsonWriter jsonWriter)
    {
        var originalMessageId = sagaData.OriginalMessageId;
        var originator = sagaData.Originator;
        var id = sagaData.Id;
        sagaData.OriginalMessageId = null;
        sagaData.Originator = null;
        sagaData.Id = Guid.Empty;
        try
        {
            using (var writer = jsonWriter)
            {
                try
                {
                    jsonSerializer.Serialize(writer, sagaData);
                }
                catch (Exception exception)
                {
                    throw new SerializationException(exception);
                }

                writer.Flush();
            }
        }
        finally
        {
            sagaData.OriginalMessageId = originalMessageId;
            sagaData.Originator = originator;
            sagaData.Id = id;
        }
    }

    public TSagaData FromString<TSagaData>(TextReader textReader, Version storedSagaTypeVersion)
        where TSagaData : IContainSagaData
    {
        var serializer = GetDeserialize(storedSagaTypeVersion);
        using (var jsonReader = readerCreator(textReader))
        {
            try
            {
                return serializer.Deserialize<TSagaData>(jsonReader);
            }
            catch (Exception exception)
            {
                throw new SerializationException(exception);
            }
        }
    }

    JsonSerializer GetDeserialize(Version storedSagaTypeVersion)
    {
        if (versionSpecificSettings == null)
        {
            return jsonSerializer;
        }
        return deserializers.GetOrAdd(storedSagaTypeVersion, _ =>
        {
            var settings = versionSpecificSettings(SagaDataType, storedSagaTypeVersion);
            if (settings == null)
            {
                return jsonSerializer;
            }
            var serializer = JsonSerializer.Create(settings);
            sqlDialect.ValidateJsonSettings(serializer);
            return serializer;
        });
    }
}