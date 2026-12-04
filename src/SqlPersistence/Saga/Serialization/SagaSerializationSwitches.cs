using System;
using System.Diagnostics.CodeAnalysis;

static class SagaSerializationSwitches
{
    public const string NewtonsoftJsonSupportedName = "NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported";

    [FeatureSwitchDefinition(NewtonsoftJsonSupportedName)]
    [FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]
    [FeatureGuard(typeof(RequiresDynamicCodeAttribute))]
    [UnconditionalSuppressMessage("Trimming", "IL4000", Justification = "Set to false for trimmed and AOT applications through RuntimeHostConfigurationOption with Trim=true, which removes the guarded Newtonsoft.Json code. When the switch is not configured, ILLink keeps the guarded code and reports its warnings at publish.")]
    public static bool NewtonsoftJsonSupported => !AppContext.TryGetSwitch(NewtonsoftJsonSupportedName, out var enabled) || enabled;
}
