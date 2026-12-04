using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NServiceBus.Persistence.Sql;
using NUnit.Framework;

[TestFixture]
public class SagaMetadataSerializationTests
{
    // Texts as 9.0.x writes them (Newtonsoft.Json, indented) or as a reader of the stored column can meet them.
    static IEnumerable<TestCaseData> ReadableByBothReaders()
    {
        yield return Case("empty object", "{}", null, null);
        yield return Case("both keys indented", "{\n  \"OriginalMessageId\": \"theOriginalMessageId\",\n  \"Originator\": \"theOriginator\"\n}", "theOriginator", "theOriginalMessageId");
        yield return Case("originator only", "{\n  \"Originator\": \"theOriginator\"\n}", "theOriginator", null);
        yield return Case("original message id only", "{\n  \"OriginalMessageId\": \"theOriginalMessageId\"\n}", null, "theOriginalMessageId");
        yield return Case("compact", "{\"OriginalMessageId\":\"theOriginalMessageId\",\"Originator\":\"theOriginator\"}", "theOriginator", "theOriginalMessageId");
        yield return Case("normalized by a MySQL json column", "{\"Originator\": \"theOriginator\", \"OriginalMessageId\": \"theOriginalMessageId\"}", "theOriginator", "theOriginalMessageId");
        yield return Case("padded with trailing spaces", "{\n  \"OriginalMessageId\": \"id\",\n  \"Originator\": \"o\"\n}" + new string(' ', 4000), "o", "id");
        yield return Case("trailing line breaks and tabs", "{\"Originator\":\"o\"}\r\n\t \r\n", "o", null);
        yield return Case("unknown key with a string value", "{\"Other\":\"x\",\"Originator\":\"o\"}", "o", null);
        yield return Case("unknown key with a number value", "{\"Count\":42,\"OriginalMessageId\":\"id\"}", null, "id");
        yield return Case("unknown keys with boolean and null values", "{\"A\":true,\"B\":false,\"C\":null,\"Originator\":\"o\"}", "o", null);
        yield return Case("numbers for the known keys", "{\"OriginalMessageId\":12345,\"Originator\":1.50}", "1.50", "12345");
        yield return Case("exponent and negative numbers for the known keys", "{\"OriginalMessageId\":-0,\"Originator\":1e3}", "1e3", "-0");
        yield return Case("a number too large for any numeric type", "{\"Originator\":12345678901234567890123}", "12345678901234567890123", null);
        yield return Case("booleans for the known keys", "{\"OriginalMessageId\":true,\"Originator\":false}", "false", "true");
        yield return Case("null values for the known keys", "{\"OriginalMessageId\":null,\"Originator\":null}", null, null);
        yield return Case("empty string values", "{\"OriginalMessageId\":\"\",\"Originator\":\"\"}", "", "");
        yield return Case("escaped quote, backslash, solidus and control characters", "{\"OriginalMessageId\":\"a\\\"b\\\\c\\nd\\te\",\"Originator\":\"\\u0041\\/\\u0001\"}", "A/\u0001", "a\"b\\c\nd\te");
        yield return Case("non-ASCII text written as is", "{\"OriginalMessageId\":\"Zürich 日本語 ಠ_ಠ\",\"Originator\":\"ünï@cödé\"}", "ünï@cödé", "Zürich 日本語 ಠ_ಠ");
        yield return Case("emoji written as is", "{\"Originator\":\"😀 family 👨‍👩‍👧\"}", "😀 family 👨‍👩‍👧", null);
        yield return Case("emoji written as a surrogate pair escape", "{\"Originator\":\"\\ud83d\\ude00\"}", "😀", null);
        yield return Case("duplicate keys keep the last value", "{\"Originator\":\"first\",\"Originator\":\"last\"}", "last", null);
        yield return Case("escaped key name", "{\"Orig\\u0069nator\":\"o\"}", "o", null);
        yield return Case("key names are case sensitive", "{\"originator\":\"x\",\"ORIGINALMESSAGEID\":\"y\"}", null, null);
        yield return Case("comments", "{ /* before */ \"Originator\": \"o\" // after\n}", "o", null);
        yield return Case("trailing comma", "{\"Originator\":\"o\",}", "o", null);
        yield return Case("content after the document", "{\"Originator\":\"o\"}xyz", "o", null);
    }

    static TestCaseData Case(string name, string json, string originator, string originalMessageId) =>
        new TestCaseData(json, originator, originalMessageId).SetName(name);

    [TestCaseSource(nameof(ReadableByBothReaders))]
    public void ReleasedReaderReadsText(string json, string originator, string originalMessageId)
    {
        var metadata = ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json));

        metadata.TryGetValue("Originator", out var actualOriginator);
        metadata.TryGetValue("OriginalMessageId", out var actualOriginalMessageId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actualOriginator, Is.EqualTo(originator));
            Assert.That(actualOriginalMessageId, Is.EqualTo(originalMessageId));
        }
    }

    [TestCase("{\"Other\":{\"a\":1},\"Originator\":\"o\"}")]
    [TestCase("{\"Other\":[1,2],\"Originator\":\"o\"}")]
    [TestCase("{\"Originator\":{}}")]
    [TestCase("{\"OriginalMessageId\":[\"a\"]}")]
    [TestCase("[]")]
    [TestCase("\"text\"")]
    [TestCase("1")]
    [TestCase("{\"Originator\":\"o\"")]
    [TestCase("{\"Origin")]
    [TestCase("\uFEFF{\"Originator\":\"o\"}")]
    [TestCase("{\"Originator\":\"\\x\"}")]
    public void ReleasedReaderThrowsForText(string json)
    {
        Assert.Throws<SerializationException>(() => ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json)));
    }

    [TestCase("null")]
    [TestCase("")]
    [TestCase("   ")]
    public void ReleasedReaderReturnsNullForTextWithoutAnObject(string json)
    {
        Assert.That(ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json)), Is.Null);
    }

    [Test]
    public void ReleasedWriterWritesIndentedTextWithBothKeys()
    {
        var text = ReleasedNewtonsoftSerializer.Serialize(new Dictionary<string, string> { ["OriginalMessageId"] = "theOriginalMessageId", ["Originator"] = "theOriginator" });

        Assert.That(Normalize(text), Is.EqualTo("{\n  \"OriginalMessageId\": \"theOriginalMessageId\",\n  \"Originator\": \"theOriginator\"\n}"));
    }

    [Test]
    public void ReleasedWriterWritesEmptyObjectWithoutKeys()
    {
        Assert.That(ReleasedNewtonsoftSerializer.Serialize(new Dictionary<string, string>()), Is.EqualTo("{}"));
    }

    [Test]
    public void ReleasedWriterKeepsEmptyValuesAndEscapesOnlyWhatJsonRequires()
    {
        var text = ReleasedNewtonsoftSerializer.Serialize(new Dictionary<string, string>
        {
            ["OriginalMessageId"] = "a\"b\\c\nd<>&'+`é😀\u0085\u2028\u0001",
            ["Originator"] = ""
        });

        Assert.That(Normalize(text), Is.EqualTo("{\n  \"OriginalMessageId\": \"a\\\"b\\\\c\\nd<>&'+`é😀\\u0085\\u2028\\u0001\",\n  \"Originator\": \"\"\n}"));
    }

    [TestCaseSource(nameof(ReadableByBothReaders))]
    public void NewReaderReadsText(string json, string originator, string originalMessageId)
    {
        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId)));
    }

    [TestCase("{\"Other\":{\"a\":[1,{\"b\":null}],\"c\":\"d\"},\"Originator\":\"o\"}", "o", null)]
    [TestCase("{\"Other\":[1,2,[3]],\"OriginalMessageId\":\"id\"}", null, "id")]
    [TestCase("{\n  \"Other\": {\n    \"Originator\": \"nested\"\n  },\n  \"Originator\": \"o\"\n}", "o", null)]
    public void NewReaderSkipsUnknownKeysWithObjectOrArrayValuesThatReleasedReadersReject(string json, string originator, string originalMessageId)
    {
        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId)));
        Assert.Throws<SerializationException>(() => ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json)));
    }

    [TestCase("{\"Originator\":{}}")]
    [TestCase("{\"OriginalMessageId\":[\"a\"]}")]
    [TestCase("[]")]
    [TestCase("\"text\"")]
    [TestCase("1")]
    [TestCase("{\"Originator\":\"o\"")]
    [TestCase("{\"Originator\":")]
    [TestCase("{\"Origin")]
    [TestCase("{\"Other\":{\"a\":1,\"Originator\":\"o\"}")]
    [TestCase("\uFEFF{\"Originator\":\"o\"}")]
    [TestCase("{\"Originator\":\"\\x\"}")]
    [TestCase("{\"Originator\":\"o\" \"Other\":\"x\"}")]
    [TestCase("null")]
    [TestCase("")]
    [TestCase("   ")]
    public void NewReaderThrowsSerializationExceptionForCorruptText(string json)
    {
        Assert.Throws<SerializationException>(() => StoredSagaMetadata.Deserialize(new StringReader(json)));
    }

    [TestCase("{'Originator':'o'}")]
    [TestCase("{Originator:\"o\"}")]
    [TestCase("{\"Originator\":NaN}")]
    [TestCase("{\"Originator\":0x10}")]
    [TestCase("{\"Originator\":01}")]
    [TestCase("{\"Originator\":.5}")]
    [TestCase("{\"Originator\":\"a\tb\"}")]
    public void NewReaderRejectsTextThatIsNotStandardJsonThatReleasedReadersAccept(string json)
    {
        Assert.DoesNotThrow(() => ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json)));
        Assert.Throws<SerializationException>(() => StoredSagaMetadata.Deserialize(new StringReader(json)));
    }

    [TestCase(1)]
    [TestCase(7)]
    public void NewReaderReadsFromReadersThatReturnFewCharactersPerRead(int charactersPerRead)
    {
        var json = "{\n  \"OriginalMessageId\": \"Zürich 😀\",\n  \"Originator\": \"o\"\n}" + new string(' ', 5000);

        var metadata = StoredSagaMetadata.Deserialize(new TrickleReader(json, charactersPerRead));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata("o", "Zürich 😀")));
    }

    [Test]
    public void NewReaderThrowsSerializationExceptionWhenTheReaderFails()
    {
        var exception = Assert.Throws<SerializationException>(() => StoredSagaMetadata.Deserialize(new ThrowingReader()));

        Assert.That(exception.InnerException, Is.TypeOf<IOException>());
    }

    static IEnumerable<TestCaseData> MetadataValues()
    {
        yield return new TestCaseData(null, null).SetName("no values");
        yield return new TestCaseData("theOriginator", null).SetName("originator only");
        yield return new TestCaseData(null, "theOriginalMessageId").SetName("original message id only");
        yield return new TestCaseData("theOriginator", "theOriginalMessageId").SetName("both values");
        yield return new TestCaseData("", "").SetName("empty values");
        yield return new TestCaseData("Sales@[dbo]@[nservicebus]", "7a1b2c3d-0000-4000-8000-000000000000\\7a1b2c3d-0000-4000-8000-000000000001").SetName("typical addresses and ids");
        yield return new TestCaseData("a\"b\\c\nd\te", "a\u0001b\u001fc").SetName("quote, backslash and control characters");
        yield return new TestCaseData("<a href='x'>&amp;</a> a+b `c`", "x < y > z").SetName("HTML-sensitive characters");
        yield return new TestCaseData("Zürich äöü 日本語 ಠ_ಠ", "\u00a0\u3000\u0085\u2028\u2029\ufeff").SetName("non-ASCII characters");
        yield return new TestCaseData("😀 family 👨‍👩‍👧", "a😀").SetName("emoji");
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void ReleasedReaderReadsTextWrittenByNewWriter(string originator, string originalMessageId)
    {
        var json = new StoredSagaMetadata(originator, originalMessageId).Serialize();

        var metadata = ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json));

        metadata.TryGetValue("Originator", out var actualOriginator);
        metadata.TryGetValue("OriginalMessageId", out var actualOriginalMessageId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actualOriginator, Is.EqualTo(originator));
            Assert.That(actualOriginalMessageId, Is.EqualTo(originalMessageId));
            Assert.That(metadata, Has.Count.EqualTo((originator != null ? 1 : 0) + (originalMessageId != null ? 1 : 0)));
        }
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void NewReaderReadsTextWrittenByReleasedWriter(string originator, string originalMessageId)
    {
        var json = ReleasedNewtonsoftSerializer.Serialize(ToDictionary(originator, originalMessageId));

        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId)));
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void NewReaderReadsTextWrittenByNewWriter(string originator, string originalMessageId)
    {
        var json = new StoredSagaMetadata(originator, originalMessageId).Serialize();

        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId)));
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void NewWriterWritesTheSameDocumentAsTheReleasedWriter(string originator, string originalMessageId)
    {
        var released = ReleasedNewtonsoftSerializer.Serialize(ToDictionary(originator, originalMessageId));

        var json = new StoredSagaMetadata(originator, originalMessageId).Serialize();

        using var releasedDocument = JsonDocument.Parse(released);
        using var newDocument = JsonDocument.Parse(json);
        Assert.That(Flatten(newDocument), Is.EqualTo(Flatten(releasedDocument)));
    }

    [Test]
    public void NewWriterWritesCompactTextWithBothKeys()
    {
        var json = new StoredSagaMetadata("theOriginator", "theOriginalMessageId").Serialize();

        Assert.That(json, Is.EqualTo("{\"OriginalMessageId\":\"theOriginalMessageId\",\"Originator\":\"theOriginator\"}"));
    }

    [Test]
    public void NewWriterOmitsNullValuesButWritesEmptyValues()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new StoredSagaMetadata(null, null).Serialize(), Is.EqualTo("{}"));
            Assert.That(new StoredSagaMetadata("o", null).Serialize(), Is.EqualTo("{\"Originator\":\"o\"}"));
            Assert.That(new StoredSagaMetadata(null, "id").Serialize(), Is.EqualTo("{\"OriginalMessageId\":\"id\"}"));
            Assert.That(new StoredSagaMetadata("", "").Serialize(), Is.EqualTo("{\"OriginalMessageId\":\"\",\"Originator\":\"\"}"));
        }
    }

    [Test]
    public void NewWriterEscapesHtmlSensitiveAsciiAndKeepsNonAsciiTextAsIs()
    {
        var json = new StoredSagaMetadata("a\"b\\c\nd<>&'+`é😀\u0085\u2028\u0001\u007f", "").Serialize();

        Assert.That(json, Is.EqualTo("{\"OriginalMessageId\":\"\",\"Originator\":\"a\\\"b\\\\c\\nd\\u003C\\u003E\\u0026\\u0027\\u002B\\u0060é😀\\u0085\\u2028\\u0001\u007f\"}"));
    }

    [Test]
    public void NewWriterNeverEscapesNonAsciiCharactersThatPostgreSqlRejectsInNonUtf8Databases()
    {
        var json = new StoredSagaMetadata("a\u00a0b\u0080\u009f\u3000\u00e4\ufeff\U0001F600", "x").Serialize();

        Assert.That(json, Does.Not.Contain("\\u00a0").And.Not.Contain("\\u3000").And.Not.Contain("\\u0080").And.Not.Contain("\\u00e4"));
    }

    [Test]
    public void NewWriterWritesLoneSurrogatesAsReplacementCharacters()
    {
        var json = new StoredSagaMetadata("a\ud800b", null).Serialize();

        Assert.That(json, Is.EqualTo("{\"Originator\":\"a\ufffdb\"}"));
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void ReleasedReaderReadsTextWithADataFormatMarker(string originator, string originalMessageId)
    {
        var json = new StoredSagaMetadata(originator, originalMessageId, "SystemTextJson:1").Serialize();

        var metadata = ReleasedNewtonsoftSerializer.Deserialize<Dictionary<string, string>>(new StringReader(json));

        metadata.TryGetValue("Originator", out var actualOriginator);
        metadata.TryGetValue("OriginalMessageId", out var actualOriginalMessageId);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actualOriginator, Is.EqualTo(originator));
            Assert.That(actualOriginalMessageId, Is.EqualTo(originalMessageId));
            Assert.That(metadata["DataFormat"], Is.EqualTo("SystemTextJson:1"));
        }
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void NewReaderReadsTextWithADataFormatMarkerWrittenByNewWriter(string originator, string originalMessageId)
    {
        var json = new StoredSagaMetadata(originator, originalMessageId, "SystemTextJson:12").Serialize();

        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId, "SystemTextJson:12")));
    }

    [Test]
    public void NewWriterWritesTheDataFormatMarkerAsAStringAfterTheOtherKeys()
    {
        var json = new StoredSagaMetadata("theOriginator", "theOriginalMessageId", "SystemTextJson:1").Serialize();

        using var document = JsonDocument.Parse(json);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Is.EqualTo("{\"OriginalMessageId\":\"theOriginalMessageId\",\"Originator\":\"theOriginator\",\"DataFormat\":\"SystemTextJson:1\"}"));
            Assert.That(document.RootElement.GetProperty("DataFormat").ValueKind, Is.EqualTo(JsonValueKind.String));
        }
    }

    [Test]
    public void NewWriterWritesOnlyTheDataFormatMarkerWithoutOtherValues()
    {
        Assert.That(new StoredSagaMetadata(null, null, "SystemTextJson:1").Serialize(), Is.EqualTo("{\"DataFormat\":\"SystemTextJson:1\"}"));
    }

    [TestCaseSource(nameof(MetadataValues))]
    public void NewWriterWritesNoDataFormatKeyWithoutAMarker(string originator, string originalMessageId)
    {
        var json = new StoredSagaMetadata(originator, originalMessageId, null).Serialize();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Is.EqualTo(new StoredSagaMetadata(originator, originalMessageId).Serialize()));
            Assert.That(json, Does.Not.Contain("DataFormat"));
        }
    }

    [TestCase("{\"DataFormat\":\"SystemTextJson:1\"}", "SystemTextJson:1")]
    [TestCase("{\"DataFormat\":\"\"}", "")]
    [TestCase("{\"DataFormat\":42}", "42")]
    [TestCase("{\"DataFormat\":true}", "true")]
    [TestCase("{\"DataFormat\":null}", null)]
    [TestCase("{\"DataFormat\":{\"a\":[1,{\"b\":null}]}}", "{\"a\":[1,{\"b\":null}]}")]
    [TestCase("{\"DataFormat\":[\"SystemTextJson:1\"]}", "[\"SystemTextJson:1\"]")]
    [TestCase("{\"DataFormat\": { } }", "{ }")]
    [TestCase("{\"Data\\u0046ormat\":\"SystemTextJson:1\"}", "SystemTextJson:1")]
    [TestCase("{\"dataformat\":\"SystemTextJson:1\"}", null)]
    [TestCase("{\"DataFormat\":\"first\",\"DataFormat\":\"last\"}", "last")]
    public void NewReaderReadsTheDataFormatValue(string json, string expected)
    {
        Assert.That(StoredSagaMetadata.Deserialize(new StringReader(json)).DataFormat, Is.EqualTo(expected));
    }

    [TestCase("{\"Other\":{\"DataFormat\":\"x\"},\"DataFormat\":\"SystemTextJson:2\",\"Originator\":\"o\",\"Count\":3}")]
    [TestCase("{\"DataFormat\": \"SystemTextJson:2\", \"Originator\": \"o\", \"Unknown\": [1, 2]}")]
    [TestCase("{\n  \"Originator\": \"o\",\n  \"Extra\": null,\n  \"DataFormat\": \"SystemTextJson:2\"\n}")]
    public void NewReaderIgnoresUnknownKeysAroundTheDataFormatMarker(string json)
    {
        var metadata = StoredSagaMetadata.Deserialize(new StringReader(json));

        Assert.That(metadata, Is.EqualTo(new StoredSagaMetadata("o", null, "SystemTextJson:2")));
    }

    [Test]
    public void NewReaderThrowsSerializationExceptionForATruncatedDataFormatValue()
    {
        Assert.Throws<SerializationException>(() => StoredSagaMetadata.Deserialize(new StringReader("{\"DataFormat\":{\"a\":1")));
    }

    static Dictionary<string, string> ToDictionary(string originator, string originalMessageId)
    {
        var metadata = new Dictionary<string, string>();
        if (originalMessageId != null)
        {
            metadata.Add("OriginalMessageId", originalMessageId);
        }
        if (originator != null)
        {
            metadata.Add("Originator", originator);
        }
        return metadata;
    }

    static string Flatten(JsonDocument document)
    {
        var parts = new List<string>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            parts.Add($"{property.Name}={property.Value.GetString()}");
        }
        return string.Join("|", parts);
    }

    static string Normalize(string text) => text.Replace("\r\n", "\n");

    sealed class TrickleReader(string text, int charactersPerRead) : TextReader
    {
        int position;

        public override int Read(char[] buffer, int index, int count)
        {
            var length = Math.Min(Math.Min(count, charactersPerRead), text.Length - position);
            text.CopyTo(position, buffer, index, length);
            position += length;
            return length;
        }
    }

    sealed class ThrowingReader : TextReader
    {
        public override int Read(char[] buffer, int index, int count) => throw new IOException("Connection lost");
    }
}
