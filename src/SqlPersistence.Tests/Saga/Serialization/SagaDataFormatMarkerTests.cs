using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

[TestFixture]
public class SagaDataFormatMarkerTests
{
    static IEnumerable<TestCaseData> Markers()
    {
        yield return Case("no marker", null, 1, SagaDataFormatMarkerOutcome.NoMarker, null);
        yield return Case("System.Text.Json with a matching stamp", "SystemTextJson:1", 1, SagaDataFormatMarkerOutcome.SystemTextJson, "SystemTextJson");
        yield return Case("System.Text.Json with a large matching stamp", "SystemTextJson:2147483647", int.MaxValue, SagaDataFormatMarkerOutcome.SystemTextJson, "SystemTextJson");
        yield return Case("stamp below the concurrency", "SystemTextJson:1", 2, SagaDataFormatMarkerOutcome.Stale, "SystemTextJson");
        yield return Case("stamp above the concurrency", "SystemTextJson:3", 2, SagaDataFormatMarkerOutcome.Stale, "SystemTextJson");
        yield return Case("unknown format with a matching stamp", "Foo:3", 3, SagaDataFormatMarkerOutcome.UnknownFormat, "Foo");
        yield return Case("unknown format with a stale stamp", "Foo:3", 4, SagaDataFormatMarkerOutcome.Stale, "Foo");
        yield return Case("format names are case sensitive", "systemtextjson:1", 1, SagaDataFormatMarkerOutcome.UnknownFormat, "systemtextjson");
        yield return Case("digits in the format name", "Format2:1", 1, SagaDataFormatMarkerOutcome.UnknownFormat, "Format2");
        yield return Case("leading zeros in the stamp", "SystemTextJson:007", 7, SagaDataFormatMarkerOutcome.SystemTextJson, "SystemTextJson");
        yield return Case("no separator", "SystemTextJson", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("empty format name", ":1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("empty stamp", "SystemTextJson:", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("empty value", "", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("plus sign", "SystemTextJson:+1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("minus sign", "SystemTextJson:-1", -1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("trailing whitespace", "SystemTextJson:1 ", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("leading whitespace in the stamp", "SystemTextJson: 1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("whitespace in the format name", "System TextJson:1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("stamp beyond Int32", "SystemTextJson:99999999999", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("decimal stamp", "SystemTextJson:1.0", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("thousands separator", "SystemTextJson:1,000", 1000, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("non-ASCII digits", "SystemTextJson:١", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("non-ASCII letters in the format name", "SystemTextJsön:1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("second separator", "SystemTextJson:1:1", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("numeric JSON value coerced to text", "42", 42, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("boolean JSON value coerced to text", "true", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("object JSON value kept as text", "{\"SystemTextJson\":1}", 1, SagaDataFormatMarkerOutcome.Malformed, null);
        yield return Case("array JSON value kept as text", "[\"SystemTextJson:1\"]", 1, SagaDataFormatMarkerOutcome.Malformed, null);
    }

    static TestCaseData Case(string name, string marker, int concurrency, SagaDataFormatMarkerOutcome outcome, string formatName) =>
        new TestCaseData(marker, concurrency, outcome.ToString(), formatName).SetName(name);

    [TestCaseSource(nameof(Markers))]
    public void Evaluate(string marker, int concurrency, string expectedOutcome, string expectedFormatName)
    {
        var outcome = SagaDataFormatMarker.Evaluate(marker, concurrency, out var formatName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome.ToString(), Is.EqualTo(expectedOutcome));
            Assert.That(formatName, Is.EqualTo(expectedFormatName));
        }
    }

    [TestCase(0, "SystemTextJson:0")]
    [TestCase(1, "SystemTextJson:1")]
    [TestCase(12345, "SystemTextJson:12345")]
    [TestCase(int.MaxValue, "SystemTextJson:2147483647")]
    public void CreateWritesTheFormatNameAndTheStamp(int concurrency, string expected)
    {
        Assert.That(SagaDataFormatMarker.Create(SagaDataFormat.SystemTextJson, concurrency), Is.EqualTo(expected));
    }

    [Test]
    [SetCulture("ar-SA")]
    public void CreateWritesTheStampWithInvariantDigits()
    {
        Assert.That(SagaDataFormatMarker.Create(SagaDataFormat.SystemTextJson, 1234567), Is.EqualTo("SystemTextJson:1234567"));
    }

    [TestCase(1)]
    [TestCase(int.MaxValue)]
    public void CreatedMarkerEvaluatesAsSystemTextJsonOnlyForItsConcurrency(int concurrency)
    {
        var marker = SagaDataFormatMarker.Create(SagaDataFormat.SystemTextJson, concurrency);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SagaDataFormatMarker.Evaluate(marker, concurrency, out _), Is.EqualTo(SagaDataFormatMarkerOutcome.SystemTextJson));
            Assert.That(SagaDataFormatMarker.Evaluate(marker, concurrency - 1, out _), Is.EqualTo(SagaDataFormatMarkerOutcome.Stale));
        }
    }

    [Test]
    public void CreateThrowsForNewtonsoftJsonBecauseItsRowsHaveNoMarker()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SagaDataFormatMarker.Create(SagaDataFormat.NewtonsoftJson, 1));
    }

    [Test]
    public void CreateThrowsForNegativeConcurrency()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SagaDataFormatMarker.Create(SagaDataFormat.SystemTextJson, -1));
    }

    [Test]
    public void MarkerReadFromAnObjectValueEvaluatesAsMalformed()
    {
        var metadata = StoredSagaMetadata.Deserialize(new StringReader("{\"DataFormat\":{\"a\":1},\"Originator\":\"o\"}"));

        Assert.That(SagaDataFormatMarker.Evaluate(metadata.DataFormat, 1, out _), Is.EqualTo(SagaDataFormatMarkerOutcome.Malformed));
    }
}
