namespace NServiceBus.Persistence.Sql
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using Settings;

    public partial class SagaSettings
    {
        const string SystemTextJsonOptionsKey = "SqlPersistence.Saga.SystemTextJsonOptions";
        const string NewInstanceSerializerKey = "SqlPersistence.Saga.NewInstanceSerializer";
        const string NewInstanceSerializerPerSagaKey = "SqlPersistence.Saga.NewInstanceSerializerPerSaga";

        /// <summary>
        /// The <see cref="JsonSerializerOptions"/> used to read and write saga data stored with System.Text.Json.
        /// </summary>
        /// <remarks>
        /// The persister copies the options at endpoint startup, so later changes to <paramref name="options"/> have no effect.
        /// In the copy, it sets <see cref="JsonSerializerOptions.AllowOutOfOrderMetadataProperties"/> to <c>true</c>,
        /// because PostgreSQL <c>jsonb</c> and MySQL <c>json</c> reorder object keys.
        /// When <see cref="JsonSerializerOptions.Encoder"/> is <c>null</c>, it uses an encoder that writes non-ASCII characters
        /// unescaped, as Newtonsoft.Json does.
        /// When <see cref="JsonSerializerOptions.TypeInfoResolver"/> is set, it is the only source of type information.
        /// When it is <c>null</c> and reflection-based serialization is enabled, the reflection-based resolver is used.
        /// When it is <c>null</c> and reflection-based serialization is disabled, which is the default for trimmed and Native AOT applications,
        /// every saga that stores new instances with System.Text.Json fails at startup.
        /// When this method is not called, the persister uses its own defaults, which avoid known causes of silent data loss.
        /// When it is called, the persister does not apply these defaults to <paramref name="options"/>:
        /// <see cref="JsonSerializerOptions.PreferredObjectCreationHandling"/> set to <see cref="JsonObjectCreationHandling.Populate"/>,
        /// <see cref="JsonSerializerOptions.IncludeFields"/>, <see cref="JsonSerializerOptions.PropertyNameCaseInsensitive"/>,
        /// and <see cref="JsonNumberHandling.AllowNamedFloatingPointLiterals"/> in <see cref="JsonSerializerOptions.NumberHandling"/>.
        /// Without them, collections and objects in members without a setter are not read back, public fields are not stored,
        /// property names in the stored data must match the member names including case, and a NaN or infinite floating-point value
        /// makes the saga fail to save or load.
        /// The settings of <see cref="JsonSourceGenerationOptionsAttribute"/> apply to the options of the source-generated context,
        /// such as <c>MyContext.Default.Options</c>, and not to new options whose <see cref="JsonSerializerOptions.TypeInfoResolver"/> is the context.
        /// These options also read instances stored with System.Text.Json by sagas that no longer store new instances with it.
        /// Every instance of a scaled-out endpoint must use equivalent options.
        /// </remarks>
        public void SystemTextJsonOptions(JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            settings.Set(SystemTextJsonOptionsKey, options);
        }

        /// <summary>
        /// The serializer that stores the data of new instances of sagas that have no per-saga setting
        /// and no <see cref="SqlSagaAttribute.NewInstanceSerializer"/> value.
        /// <see cref="SagaDataSerializer.Default"/> means Newtonsoft.Json.
        /// </summary>
        public void NewInstanceSerializer(SagaDataSerializer serializer)
        {
            ThrowIfUndefined(serializer);
            settings.Set(NewInstanceSerializerKey, serializer);
        }

        /// <summary>
        /// The serializer that stores the data of new instances of <typeparamref name="TSaga"/>.
        /// This setting overrides <see cref="SqlSagaAttribute.NewInstanceSerializer"/> and the endpoint default.
        /// <see cref="SagaDataSerializer.Default"/> removes the per-saga setting.
        /// Instances that already exist keep the serializer that wrote them.
        /// </summary>
        public void NewInstanceSerializer<TSaga>(SagaDataSerializer serializer) where TSaga : Saga
        {
            ThrowIfUndefined(serializer);

            if (!settings.TryGet(NewInstanceSerializerPerSagaKey, out Dictionary<Type, SagaDataSerializer> perSaga))
            {
                perSaga = [];
                settings.Set(NewInstanceSerializerPerSagaKey, perSaga);
            }

            if (serializer == SagaDataSerializer.Default)
            {
                perSaga.Remove(typeof(TSaga));
            }
            else
            {
                perSaga[typeof(TSaga)] = serializer;
            }
        }

        static void ThrowIfUndefined(SagaDataSerializer serializer)
        {
            if (!Enum.IsDefined(serializer))
            {
                throw new ArgumentOutOfRangeException(nameof(serializer), serializer, "The value is not a defined SagaDataSerializer.");
            }
        }

        internal static JsonSerializerOptions GetSystemTextJsonOptions(IReadOnlySettings settings) =>
            settings.GetOrDefault<JsonSerializerOptions>(SystemTextJsonOptionsKey);

        internal static SagaDataSerializer GetNewInstanceSerializer(IReadOnlySettings settings) =>
            settings.GetOrDefault<SagaDataSerializer>(NewInstanceSerializerKey);

        internal static IReadOnlyDictionary<Type, SagaDataSerializer> GetNewInstanceSerializerPerSaga(IReadOnlySettings settings) =>
            settings.GetOrDefault<Dictionary<Type, SagaDataSerializer>>(NewInstanceSerializerPerSagaKey);
    }
}
