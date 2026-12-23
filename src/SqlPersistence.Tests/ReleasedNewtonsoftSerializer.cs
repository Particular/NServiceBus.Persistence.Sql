using System;
using System.IO;
using Newtonsoft.Json;
using NServiceBus.Persistence.Sql;

// Replicates the Newtonsoft.Json settings 9.0.x uses for outbox operations and saga metadata, so tests do not depend on production code for the released behavior.
static class ReleasedNewtonsoftSerializer
{
    static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        Formatting = Formatting.Indented,
        DefaultValueHandling = DefaultValueHandling.Ignore,
        Converters = [new ReadOnlyMemoryConverter()]
    });

    public static string Serialize(object target)
    {
        var writer = new StringWriter();
        using (var jsonWriter = new JsonTextWriter(writer))
        {
            Serializer.Serialize(jsonWriter, target);
        }

        return writer.ToString();
    }

    public static T Deserialize<T>(TextReader reader)
    {
        using var jsonReader = new JsonTextReader(reader);
        try
        {
            return Serializer.Deserialize<T>(jsonReader);
        }
        catch (Exception exception)
        {
            throw new SerializationException(exception);
        }
    }
}
