using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

static class SagaJsonOptions
{
    public static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = CreateDefaultTypeInfoResolver(),
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            AllowOutOfOrderMetadataProperties = true,
            Encoder = NonAsciiPreservingJavaScriptEncoder.Instance
        };
        options.MakeReadOnly();
        return options;
    }

    public static JsonSerializerOptions Create(JsonSerializerOptions userOptions)
    {
        var options = new JsonSerializerOptions(userOptions)
        {
            AllowOutOfOrderMetadataProperties = true
        };
        options.Encoder ??= NonAsciiPreservingJavaScriptEncoder.Instance;
        options.TypeInfoResolver ??= CreateDefaultTypeInfoResolver();
        options.MakeReadOnly();
        return options;
    }

    static IJsonTypeInfoResolver CreateDefaultTypeInfoResolver() =>
        JsonSerializer.IsReflectionEnabledByDefault ? CreateReflectionResolver() : JsonTypeInfoResolver.Combine();

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Called only when JsonSerializer.IsReflectionEnabledByDefault is true. The SDK sets it to false for trimmed and Native AOT applications, where users must supply type information.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Called only when JsonSerializer.IsReflectionEnabledByDefault is true. The SDK sets it to false for trimmed and Native AOT applications, where users must supply type information.")]
    static IJsonTypeInfoResolver CreateReflectionResolver() => new DefaultJsonTypeInfoResolver();
}
