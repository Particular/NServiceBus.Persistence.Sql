using Newtonsoft.Json;

static class Serializer
{
    public static JsonSerializer JsonSerializer;

    static Serializer()
    {
        var settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            DefaultValueHandling = DefaultValueHandling.Ignore,
            Converters = [new ReadOnlyMemoryConverter()]
        };
        JsonSerializer = JsonSerializer.Create(settings);
    }
}