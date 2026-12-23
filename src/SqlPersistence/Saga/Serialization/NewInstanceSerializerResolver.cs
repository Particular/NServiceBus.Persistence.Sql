using System;
using System.Collections.Generic;
using NServiceBus.Persistence.Sql;

enum NewInstanceSerializerSource
{
    None,
    EndpointDefault,
    Attribute,
    SagaSettings
}

static class NewInstanceSerializerResolver
{
    public static (SagaDataSerializer Serializer, NewInstanceSerializerSource Source) Resolve(
        Type sagaType,
        IReadOnlyDictionary<Type, SagaDataSerializer> perSaga,
        SagaDataSerializer attributeValue,
        SagaDataSerializer endpointDefault)
    {
        if (perSaga != null && perSaga.TryGetValue(sagaType, out var perSagaValue) && perSagaValue != SagaDataSerializer.Default)
        {
            return (perSagaValue, NewInstanceSerializerSource.SagaSettings);
        }

        if (attributeValue != SagaDataSerializer.Default)
        {
            return (attributeValue, NewInstanceSerializerSource.Attribute);
        }

        if (endpointDefault != SagaDataSerializer.Default)
        {
            return (endpointDefault, NewInstanceSerializerSource.EndpointDefault);
        }

        return (SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.None);
    }
}
