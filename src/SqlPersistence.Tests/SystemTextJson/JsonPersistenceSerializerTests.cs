using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NServiceBus.Persistence.Sql;
using NUnit.Framework;

public class JsonPersistenceSerializerTests
{
    const int ChunkSize = 4096;
    const string Emoji = "😀";

    static readonly JsonTypeInfo<string> TypeInfo =
        (JsonTypeInfo<string>)new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(string));

    public enum ReaderKind
    {
        Whole,
        OneCharacterPerRead,
        FirstReadOf4095Characters
    }

    [Test]
    public void SurrogatePairSplitAcrossTheChunkBoundaryRoundTrips(
        [Values(ChunkSize - 2, ChunkSize - 1)] int highSurrogateIndex,
        [Values] ReaderKind readerKind)
    {
        var value = new string('a', highSurrogateIndex - 1) + Emoji + "tail";
        var json = Quote(value);
        Assert.That(json[highSurrogateIndex], Is.EqualTo(Emoji[0]));

        var result = JsonPersistenceSerializer.Deserialize(CreateReader(json, readerKind), TypeInfo);

        Assert.That(result, Is.EqualTo(value));
    }

    [Test]
    public void LoneHighSurrogateAtTheChunkBoundaryBecomesReplacementCharacter([Values] ReaderKind readerKind)
    {
        var json = Quote(new string('a', ChunkSize - 2) + Emoji[0] + "tail");

        var result = JsonPersistenceSerializer.Deserialize(CreateReader(json, readerKind), TypeInfo);

        Assert.That(result, Is.EqualTo(new string('a', ChunkSize - 2) + "\uFFFDtail"));
    }

    [Test]
    public void LoneHighSurrogateAtTheEndOfTheInputIsReplacedAndRejectedAsInvalidJson([Values] ReaderKind readerKind)
    {
        var json = Quote("value") + Emoji[0];

        var exception = Assert.Throws<SerializationException>(() => JsonPersistenceSerializer.Deserialize(CreateReader(json, readerKind), TypeInfo));

        Assert.That(exception.InnerException, Is.InstanceOf<JsonException>());
    }

    [Test]
    public void DocumentLargerThanOneMegabyteRoundTrips([Values] ReaderKind readerKind)
    {
        var value = string.Concat(Enumerable.Repeat("abc ü € " + Emoji, 150_000));
        var json = Quote(value);
        Assert.That(json.Length, Is.GreaterThan(1024 * 1024));

        var result = JsonPersistenceSerializer.Deserialize(CreateReader(json, readerKind), TypeInfo);

        Assert.That(result, Is.EqualTo(value));
    }

    [Test]
    public void EmptyReaderThrowsSerializationException() =>
        Assert.Throws<SerializationException>(() => JsonPersistenceSerializer.Deserialize(new StringReader(""), TypeInfo));

    [Test]
    public void NonGenericSerializeWritesWhatJsonSerializerWrites()
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            Encoder = NonAsciiPreservingJavaScriptEncoder.Instance,
            WriteIndented = true,
            IndentCharacter = '\t',
            IndentSize = 1,
            NewLine = "\n"
        };
        var value = new SeamValue { Text = "Zürich <&> " + Emoji, Number = 1.5, Values = [1, 2] };
        var typeInfo = options.GetTypeInfo(typeof(SeamValue));

        var json = JsonPersistenceSerializer.Serialize(value, typeInfo);

        Assert.That(json, Is.EqualTo(JsonSerializer.Serialize(value, typeInfo)));
    }

    [Test]
    public void NonGenericDeserializeReadsWithTheTypeInformation([Values] ReaderKind readerKind)
    {
        var typeInfo = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(SeamValue));

        var result = JsonPersistenceSerializer.Deserialize(CreateReader("{\"Text\":\"ü\",\"Number\":2,\"Values\":[3]}", readerKind), typeInfo);

        Assert.That(result, Is.TypeOf<SeamValue>());
        var value = (SeamValue)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(value.Text, Is.EqualTo("ü"));
            Assert.That(value.Number, Is.EqualTo(2));
            Assert.That(value.Values, Is.EqualTo(new[] { 3 }));
        }
    }

    [TestCase("")]
    [TestCase("[]")]
    [TestCase("{\"Number\":\"x\"}")]
    public void NonGenericDeserializeWrapsFailuresInSerializationException(string json)
    {
        var typeInfo = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(SeamValue));

        var exception = Assert.Throws<SerializationException>(() => JsonPersistenceSerializer.Deserialize(new StringReader(json), typeInfo));

        Assert.That(exception.InnerException, Is.InstanceOf<JsonException>());
    }

    [Test]
    public void NonGenericDeserializeReturnsNullForANullDocument()
    {
        var typeInfo = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }.GetTypeInfo(typeof(SeamValue));

        Assert.That(JsonPersistenceSerializer.Deserialize(new StringReader("null"), typeInfo), Is.Null);
    }

    public class SeamValue
    {
        public string Text { get; set; }
        public double Number { get; set; }
        public int[] Values { get; set; }
    }

    static string Quote(string value) => "\"" + value + "\"";

    static TextReader CreateReader(string text, ReaderKind kind) => kind switch
    {
        ReaderKind.Whole => new StringReader(text),
        ReaderKind.OneCharacterPerRead => new LimitedReader(text, 1, 1),
        ReaderKind.FirstReadOf4095Characters => new LimitedReader(text, ChunkSize - 1, int.MaxValue),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    sealed class LimitedReader(string text, int firstRead, int laterReads) : TextReader
    {
        int position;
        bool first = true;

        public override int Read(char[] buffer, int index, int count)
        {
            var limit = first ? firstRead : laterReads;
            first = false;
            var length = Math.Min(Math.Min(count, limit), text.Length - position);
            text.CopyTo(position, buffer, index, length);
            position += length;
            return length;
        }
    }
}
