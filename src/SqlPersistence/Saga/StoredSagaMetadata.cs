using System;
using System.IO;
using System.Text;
using System.Text.Json;

readonly record struct StoredSagaMetadata(string Originator, string OriginalMessageId)
{
    static readonly JsonWriterOptions WriterOptions = new() { Encoder = NonAsciiPreservingJavaScriptEncoder.Instance };
    static readonly JsonReaderOptions ReaderOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public string Serialize() =>
        JsonPersistenceSerializer.Serialize(this, static (writer, metadata) => metadata.Write(writer), WriterOptions);

    public static StoredSagaMetadata Deserialize(TextReader reader) =>
        JsonPersistenceSerializer.Deserialize(reader, Parse);

    void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        if (OriginalMessageId != null)
        {
            writer.WriteString("OriginalMessageId"u8, OriginalMessageId);
        }
        if (Originator != null)
        {
            writer.WriteString("Originator"u8, Originator);
        }
        writer.WriteEndObject();
    }

    static StoredSagaMetadata Parse(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("The saga metadata document is not a JSON object.");
        }

        string originator = null;
        string originalMessageId = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals("Originator"u8))
            {
                originator = ReadValue(ref reader);
            }
            else if (reader.ValueTextEquals("OriginalMessageId"u8))
            {
                originalMessageId = ReadValue(ref reader);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        return new StoredSagaMetadata(originator, originalMessageId);
    }

    // Numbers and booleans are returned as text because the Newtonsoft.Json reader of released versions coerces them to strings.
    static string ReadValue(ref Utf8JsonReader reader)
    {
        reader.Read();
        var tokenType = reader.TokenType;
        if (tokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }
        if (tokenType == JsonTokenType.Number)
        {
            return Encoding.UTF8.GetString(reader.ValueSpan);
        }
        if (tokenType == JsonTokenType.True)
        {
            return "true";
        }
        if (tokenType == JsonTokenType.False)
        {
            return "false";
        }
        if (tokenType == JsonTokenType.Null)
        {
            return null;
        }

        throw new JsonException($"The saga metadata value must be a string, number, boolean or null but was {tokenType}.");
    }
}