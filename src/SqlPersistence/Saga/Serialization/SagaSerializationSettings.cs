using System;
using System.Collections.Generic;
using System.Text.Json;
using NServiceBus.Persistence.Sql;

sealed class SagaSerializationSettings
{
    SagaSerializationSettings(
        JsonSerializerOptions systemTextJsonOptions,
        bool customSystemTextJsonOptions,
        bool typeInfoResolverSupplied,
        SagaDataSerializer endpointDefault,
        IReadOnlyDictionary<Type, SagaDataSerializer> perSaga)
    {
        SystemTextJsonOptions = systemTextJsonOptions;
        CustomSystemTextJsonOptions = customSystemTextJsonOptions;
        TypeInfoResolverSupplied = typeInfoResolverSupplied;
        EndpointDefault = endpointDefault;
        PerSaga = perSaga;
    }

    public static SagaSerializationSettings Default { get; } = Create(null, SagaDataSerializer.Default, null);

    public JsonSerializerOptions SystemTextJsonOptions { get; }

    public bool CustomSystemTextJsonOptions { get; }

    public bool TypeInfoResolverSupplied { get; }

    public SagaDataSerializer EndpointDefault { get; }

    public IReadOnlyDictionary<Type, SagaDataSerializer> PerSaga { get; }

    public static SagaSerializationSettings Create(
        JsonSerializerOptions userSystemTextJsonOptions,
        SagaDataSerializer endpointDefault,
        IReadOnlyDictionary<Type, SagaDataSerializer> perSaga)
    {
        if (userSystemTextJsonOptions is null)
        {
            return new SagaSerializationSettings(SagaJsonOptions.CreateDefault(), false, false, endpointDefault, perSaga);
        }

        return new SagaSerializationSettings(
            SagaJsonOptions.Create(userSystemTextJsonOptions),
            true,
            userSystemTextJsonOptions.TypeInfoResolver is not null,
            endpointDefault,
            perSaga);
    }
}
