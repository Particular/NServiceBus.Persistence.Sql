using System;
using System.Collections.Generic;
using System.IO;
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

    static string Normalize(string text) => text.Replace("\r\n", "\n");
}
