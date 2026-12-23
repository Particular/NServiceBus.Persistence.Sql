using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Persistence.Sql;

[RequiresUnreferencedCode(RequiresUnreferencedCodeMessage)]
[RequiresDynamicCode(RequiresDynamicCodeMessage)]
sealed class NewtonsoftSagaDataSerializer
{
    public const string RequiresUnreferencedCodeMessage = "Newtonsoft.Json saga serialization relies on reflection over saga data types that may be removed when trimming.";
    public const string RequiresDynamicCodeMessage = "Newtonsoft.Json saga serialization relies on dynamically creating types that may not be available with Ahead of Time compilation.";

    readonly Type sagaDataType;
    readonly RetrieveVersionSpecificJsonSettings versionSpecificSettings;
    readonly JsonSerializer jsonSerializer;
    readonly Func<TextReader, JsonReader> readerCreator;
    readonly Func<TextWriter, JsonWriter> writerCreator;
    readonly Func<StringBuilder, JsonWriter> stringBuilderWriterCreator;
    readonly SqlDialect sqlDialect;
    readonly ConcurrentDictionary<Version, JsonSerializer> deserializers;

    public NewtonsoftSagaDataSerializer(
        Type sagaDataType,
        RetrieveVersionSpecificJsonSettings versionSpecificSettings,
        JsonSerializer jsonSerializer,
        Func<TextReader, JsonReader> readerCreator,
        Func<TextWriter, JsonWriter> writerCreator,
        Func<StringBuilder, JsonWriter> stringBuilderWriterCreator,
        SqlDialect sqlDialect)
    {
        this.sagaDataType = sagaDataType;
        if (versionSpecificSettings != null)
        {
            deserializers = new ConcurrentDictionary<Version, JsonSerializer>();
        }
        this.versionSpecificSettings = versionSpecificSettings;
        this.jsonSerializer = jsonSerializer;
        this.readerCreator = readerCreator;
        this.writerCreator = writerCreator;
        this.stringBuilderWriterCreator = stringBuilderWriterCreator;
        this.sqlDialect = sqlDialect;
    }

    public void Serialize(IContainSagaData sagaData, TextWriter textWriter)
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

    public TSagaData Deserialize<TSagaData>(TextReader textReader, Version storedSagaTypeVersion)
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
            var settings = versionSpecificSettings(sagaDataType, storedSagaTypeVersion);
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
