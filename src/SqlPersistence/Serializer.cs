using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Newtonsoft.Json;

static class Serializer
{
    public static JsonSerializer JsonSerializer
    {
        [RequiresUnreferencedCode(NewtonsoftSagaDataSerializer.RequiresUnreferencedCodeMessage)]
        [RequiresDynamicCode(NewtonsoftSagaDataSerializer.RequiresDynamicCodeMessage)]
        get => LazyInitializer.EnsureInitialized(ref field, CreateJsonSerializer);
    }

    [RequiresUnreferencedCode(NewtonsoftSagaDataSerializer.RequiresUnreferencedCodeMessage)]
    [RequiresDynamicCode(NewtonsoftSagaDataSerializer.RequiresDynamicCodeMessage)]
    static JsonSerializer CreateJsonSerializer()
    {
        var settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            DefaultValueHandling = DefaultValueHandling.Ignore,
            Converters = [new ReadOnlyMemoryConverter()]
        };
        return JsonSerializer.Create(settings);
    }
}
