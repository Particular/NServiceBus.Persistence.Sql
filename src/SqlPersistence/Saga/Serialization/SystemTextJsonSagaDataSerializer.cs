using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NServiceBus;
using NServiceBus.Persistence.Sql;

sealed class SystemTextJsonSagaDataSerializer(Type sagaDataType, JsonSerializerOptions options)
{
    JsonTypeInfo typeInfo;

    public Type SagaDataType => sagaDataType;

    // Resolved on first use, so a saga that only reads System.Text.Json rows does not fail at startup when the options lack its type.
    public bool HasTypeInfo => GetTypeInfoOrNull() != null;

    public string Serialize(IContainSagaData sagaData)
    {
        var resolvedTypeInfo = GetTypeInfo();
        var originalMessageId = sagaData.OriginalMessageId;
        var originator = sagaData.Originator;
        var id = sagaData.Id;
        sagaData.OriginalMessageId = null;
        sagaData.Originator = null;
        sagaData.Id = Guid.Empty;
        try
        {
            return JsonPersistenceSerializer.Serialize(sagaData, resolvedTypeInfo);
        }
        finally
        {
            sagaData.OriginalMessageId = originalMessageId;
            sagaData.Originator = originator;
            sagaData.Id = id;
        }
    }

    public object Deserialize(TextReader reader)
    {
        var resolvedTypeInfo = GetTypeInfo();
        return JsonPersistenceSerializer.Deserialize(reader, resolvedTypeInfo)
            ?? throw new SerializationException($"The data document of saga data '{sagaDataType.FullName}' is null.");
    }

    JsonTypeInfo GetTypeInfo() =>
        GetTypeInfoOrNull() ?? throw new InvalidOperationException($"The System.Text.Json options have no type information for the saga data type '{sagaDataType.FullName}'.");

    JsonTypeInfo GetTypeInfoOrNull()
    {
        if (typeInfo == null && options.TryGetTypeInfo(sagaDataType, out var resolved))
        {
            typeInfo = resolved;
        }
        return typeInfo;
    }
}
