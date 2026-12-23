using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NUnit.Framework;

[TestFixture]
public class SystemTextJsonSagaDataSerializerTests
{
    public enum Resolver
    {
        Reflection,
        SourceGenerated
    }

    static readonly JsonSerializerOptions ReflectionOptions = SagaJsonOptions.CreateDefault();

    static readonly JsonSerializerOptions SourceGeneratedOptions =
        SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions) { TypeInfoResolver = SagaDataShapesJsonContext.Default });

    static SystemTextJsonSagaDataSerializer CreateSerializer<TSagaData>(Resolver resolver = Resolver.Reflection) =>
        new(typeof(TSagaData), resolver == Resolver.Reflection ? ReflectionOptions : SourceGeneratedOptions);

    static TSagaData RoundTrip<TSagaData>(TSagaData sagaData, Resolver resolver = Resolver.Reflection) where TSagaData : IContainSagaData
    {
        var serializer = CreateSerializer<TSagaData>(resolver);
        return (TSagaData)serializer.Deserialize(new StringReader(serializer.Serialize(sagaData)));
    }

    internal static RepresentativeSagaData CreateRepresentative()
    {
        var sagaData = new RepresentativeSagaData
        {
            Id = Guid.Parse("7a1b2c3d-0000-4000-8000-000000000001"),
            Originator = "theOriginator",
            OriginalMessageId = "theOriginalMessageId",
            Text = "Zürich 日本語 😀 <a href='x'>&amp;</a>",
            Number = 42,
            BigNumber = long.MaxValue,
            Flag = true,
            Status = ShapeStatus.Done,
            StatusWithNewtonsoftStringEnumConverter = ShapeStatus.Started,
            Reference = Guid.Parse("00000000-1111-2222-3333-444444444444"),
            At = new DateTime(2026, 12, 4, 10, 11, 12, 123, DateTimeKind.Utc),
            AtOffset = new DateTimeOffset(2026, 12, 4, 10, 11, 12, TimeSpan.FromHours(2)),
            Time = new TimeOnly(13, 14, 15),
            Date = new DateOnly(2026, 12, 4),
            Amount = 1234567.890123m,
            Ratio = 0.1,
            NotANumber = double.NaN,
            PositiveInfinity = double.PositiveInfinity,
            NegativeInfinity = float.NegativeInfinity,
            Bytes = [1, 2, 3, 255],
            Memory = new byte[] { 4, 5, 6 },
            Nested = new ShapeLine { Product = "nested", Quantity = 1 },
            Lines = [new ShapeLine { Product = "a", Quantity = 2 }, new ShapeLine { Product = "b", Quantity = 3 }],
            Counts = new Dictionary<string, int> { ["x"] = 1, ["y"] = 2 },
            NamesById = new Dictionary<int, string> { [1] = "one", [2] = "two" },
            PublicField = "field"
        };
        sagaData.GetOnlyList.Add("first");
        sagaData.GetOnlyList.Add("second");
        sagaData.GetOnlyNested.Product = "get-only nested";
        sagaData.GetOnlyNested.Quantity = 7;
        return sagaData;
    }

    [Test]
    public void RepresentativeSagaDataRoundTrips([Values] Resolver resolver)
    {
        var sagaData = CreateRepresentative();
        var serializer = CreateSerializer<RepresentativeSagaData>(resolver);

        var json = serializer.Serialize(sagaData);
        var result = (RepresentativeSagaData)serializer.Deserialize(new StringReader(json));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serializer.Serialize(result), Is.EqualTo(json));
            Assert.That(result.Text, Is.EqualTo(sagaData.Text));
            Assert.That(result.BigNumber, Is.EqualTo(long.MaxValue));
            Assert.That(result.Status, Is.EqualTo(ShapeStatus.Done));
            Assert.That(result.StatusWithNewtonsoftStringEnumConverter, Is.EqualTo(ShapeStatus.Started));
            Assert.That(result.At, Is.EqualTo(sagaData.At));
            Assert.That(result.At.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(result.AtOffset, Is.EqualTo(sagaData.AtOffset));
            Assert.That(result.AtOffset.Offset, Is.EqualTo(TimeSpan.FromHours(2)));
            Assert.That(result.Time, Is.EqualTo(sagaData.Time));
            Assert.That(result.Date, Is.EqualTo(sagaData.Date));
            Assert.That(result.Amount, Is.EqualTo(1234567.890123m));
            Assert.That(result.NotANumber, Is.NaN);
            Assert.That(result.PositiveInfinity, Is.EqualTo(double.PositiveInfinity));
            Assert.That(result.NegativeInfinity, Is.EqualTo(float.NegativeInfinity));
            Assert.That(result.Bytes, Is.EqualTo(sagaData.Bytes));
            Assert.That(result.Memory.ToArray(), Is.EqualTo(new byte[] { 4, 5, 6 }));
            Assert.That(result.Lines, Has.Count.EqualTo(2));
            Assert.That(result.Lines[1].Product, Is.EqualTo("b"));
            Assert.That(result.GetOnlyList, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(result.GetOnlyNested.Quantity, Is.EqualTo(7));
            Assert.That(result.Counts, Is.EqualTo(sagaData.Counts));
            Assert.That(result.NamesById, Is.EqualTo(sagaData.NamesById));
            Assert.That(result.PublicField, Is.EqualTo("field"));
        }
    }

    [Test]
    public void ReflectionAndSourceGeneratedTypeInformationWriteTheSameText()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CreateSerializer<RepresentativeSagaData>(Resolver.SourceGenerated).Serialize(CreateRepresentative()),
                Is.EqualTo(CreateSerializer<RepresentativeSagaData>().Serialize(CreateRepresentative())));

            var polymorphic = new PolymorphicMemberSagaData { Shape = new PolymorphicCircle { Size = 1, Radius = 2 }, Shapes = [new PolymorphicSquare { Size = 3 }] };
            Assert.That(CreateSerializer<PolymorphicMemberSagaData>(Resolver.SourceGenerated).Serialize(polymorphic),
                Is.EqualTo(CreateSerializer<PolymorphicMemberSagaData>().Serialize(polymorphic)));

            var record = new RecordSagaData("name", [1, 2]);
            Assert.That(CreateSerializer<RecordSagaData>(Resolver.SourceGenerated).Serialize(record),
                Is.EqualTo(CreateSerializer<RecordSagaData>().Serialize(record)));
        }
    }

    [Test]
    public void SagaIdentityIsNotStoredAndIsRestoredAfterSerialization()
    {
        var sagaData = CreateRepresentative();

        var json = CreateSerializer<RepresentativeSagaData>().Serialize(sagaData);

        using var document = JsonDocument.Parse(json);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(document.RootElement.GetProperty("Id").GetGuid(), Is.EqualTo(Guid.Empty));
            Assert.That(document.RootElement.GetProperty("Originator").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(document.RootElement.GetProperty("OriginalMessageId").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(sagaData.Id, Is.EqualTo(Guid.Parse("7a1b2c3d-0000-4000-8000-000000000001")));
            Assert.That(sagaData.Originator, Is.EqualTo("theOriginator"));
            Assert.That(sagaData.OriginalMessageId, Is.EqualTo("theOriginalMessageId"));
        }
    }

    [Test]
    public void SagaIdentityIsRestoredWhenSerializationFails()
    {
        var sagaData = new ThrowingSagaData { Id = Guid.NewGuid(), Originator = "o", OriginalMessageId = "m" };
        var id = sagaData.Id;

        var exception = Assert.Throws<SerializationException>(() => CreateSerializer<ThrowingSagaData>().Serialize(sagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(sagaData.Id, Is.EqualTo(id));
            Assert.That(sagaData.Originator, Is.EqualTo("o"));
            Assert.That(sagaData.OriginalMessageId, Is.EqualTo("m"));
        }
    }

    [Test]
    public void OutputIsWhatJsonSerializerWritesWithTheSameOptions()
    {
        var sagaData = CreateRepresentative();

        var json = CreateSerializer<RepresentativeSagaData>().Serialize(sagaData);

        sagaData.Id = Guid.Empty;
        sagaData.Originator = null;
        sagaData.OriginalMessageId = null;
        Assert.That(json, Is.EqualTo(JsonSerializer.Serialize(sagaData, ReflectionOptions.GetTypeInfo(typeof(RepresentativeSagaData)))));
    }

    [Test]
    public void OutputIsCompactAndStartsWithTheObject()
    {
        var json = CreateSerializer<RepresentativeSagaData>().Serialize(CreateRepresentative());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json[0], Is.EqualTo('{'));
            Assert.That(json, Does.Not.Contain("\n"));
        }
    }

    [Test]
    public void ByteOrderMarkInsideAValueRoundTrips([Values] Resolver resolver)
    {
        var sagaData = new RepresentativeSagaData { Text = "\uFEFFvalue\uFEFF" };

        var json = CreateSerializer<RepresentativeSagaData>(resolver).Serialize(sagaData);
        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json[0], Is.EqualTo('{'));
            Assert.That(result.Text, Is.EqualTo("\uFEFFvalue\uFEFF"));
        }
    }

    [Test]
    public void NamedFloatingPointLiteralsAreWrittenAsStrings()
    {
        var json = CreateSerializer<RepresentativeSagaData>().Serialize(CreateRepresentative());

        Assert.That(json, Does.Contain("\"NotANumber\":\"NaN\"").And.Contain("\"PositiveInfinity\":\"Infinity\"").And.Contain("\"NegativeInfinity\":\"-Infinity\""));
    }

    [Test]
    public void NonAsciiTextIsWrittenAsIsAndHtmlSensitiveCharactersAreEscaped()
    {
        var json = CreateSerializer<RepresentativeSagaData>().Serialize(new RepresentativeSagaData { Text = "ü 日本 <>&'" });

        Assert.That(json, Does.Contain("\"Text\":\"ü 日本 \\u003C\\u003E\\u0026\\u0027\""));
    }

    [Test]
    public void TypeDiscriminatorAfterOtherPropertiesIsRead([Values] Resolver resolver)
    {
        const string json = "{\"Shape\":{\"Size\":2,\"Radius\":3,\"$type\":\"circle\"},\"Shapes\":[{\"Size\":4,\"$type\":\"square\"}],\"Id\":\"00000000-0000-0000-0000-000000000000\"}";

        var result = (PolymorphicMemberSagaData)CreateSerializer<PolymorphicMemberSagaData>(resolver).Deserialize(new StringReader(json));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Shape, Is.TypeOf<PolymorphicCircle>());
            Assert.That(((PolymorphicCircle)result.Shape).Radius, Is.EqualTo(3));
            Assert.That(result.Shapes[0], Is.TypeOf<PolymorphicSquare>());
            Assert.That(result.Shapes[0].Size, Is.EqualTo(4));
        }
    }

    [Test]
    public void PolymorphicMembersRoundTrip([Values] Resolver resolver)
    {
        var sagaData = new PolymorphicMemberSagaData { Shape = new PolymorphicCircle { Size = 1, Radius = 2 }, Shapes = [new PolymorphicSquare { Size = 3 }, new PolymorphicCircle { Radius = 5 }] };

        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((PolymorphicCircle)result.Shape).Radius, Is.EqualTo(2));
            Assert.That(result.Shapes[0], Is.TypeOf<PolymorphicSquare>());
            Assert.That(((PolymorphicCircle)result.Shapes[1]).Radius, Is.EqualTo(5));
        }
    }

    [Test]
    public void AbstractMemberWithoutPolymorphismIsStoredWithBaseMembersOnlyAndCannotBeRead()
    {
        var serializer = CreateSerializer<AbstractMemberSagaData>();

        var json = serializer.Serialize(new AbstractMemberSagaData { Shape = new ShapeCircle { Size = 1, Radius = 2 } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Does.Not.Contain("Radius"));
            Assert.That(Assert.Throws<SerializationException>(() => serializer.Deserialize(new StringReader(json))).InnerException, Is.TypeOf<NotSupportedException>());
        }
    }

    [Test]
    public void RecordRoundTripsExceptItsGetOnlyCollection([Values] Resolver resolver)
    {
        var sagaData = new RecordSagaData("name", [1, 2]);
        sagaData.GetOnlyList.Add(3);

        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Name, Is.EqualTo("name"));
            Assert.That(result.Items, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(result.GetOnlyList, Is.Empty, "A type with a parameterized constructor is not populated, so the validator warns.");
        }
    }

    [Test]
    public void ConstructorBoundTypeLosesItsGetOnlyCollection([Values] Resolver resolver)
    {
        var sagaData = new CtorBoundSagaData("name");
        sagaData.GetOnlyList.Add(1);

        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Name, Is.EqualTo("name"));
            Assert.That(result.GetOnlyList, Is.Empty, "A type with a parameterized constructor is not populated, so the validator warns.");
        }
    }

    [Test]
    public void ReadOnlyMembersThatCannotBePopulatedAreLost([Values] Resolver resolver)
    {
        var sagaData = new ReadOnlyShapesSagaData();
        sagaData.GetOnlyArray[0] = 1;
        ((List<int>)sagaData.GetOnlyReadOnlyList).Add(2);
        ((List<int>)sagaData.GetOnlyEnumerable).Add(3);
        ((Dictionary<string, int>)sagaData.GetOnlyReadOnlyDictionary)["a"] = 4;

        var json = CreateSerializer<ReadOnlyShapesSagaData>(resolver).Serialize(sagaData);
        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Does.Contain("\"GetOnlyArray\":[1]").And.Contain("\"GetOnlyReadOnlyList\":[2]").And.Contain("\"GetOnlyEnumerable\":[3]").And.Contain("\"GetOnlyReadOnlyDictionary\":{\"a\":4}"));
            Assert.That(result.GetOnlyArray[0], Is.Zero);
            Assert.That(result.GetOnlyReadOnlyList, Is.Empty);
            Assert.That(result.GetOnlyEnumerable, Is.Empty);
            Assert.That(result.GetOnlyReadOnlyDictionary, Is.Empty);
        }
    }

    [Test]
    public void ReadOnlyMembersThatCanBePopulatedRoundTrip([Values] Resolver resolver)
    {
        var sagaData = new PopulatedShapesSagaData();
        sagaData.GetOnlyList.Add(1);
        sagaData.GetOnlyIList.Add(2);
        sagaData.GetOnlyHashSet.Add(3);
        sagaData.GetOnlyDictionary["a"] = 4;
        sagaData.GetOnlyNested.Quantity = 5;
        sagaData.ReadOnlyField.Add(6);

        var result = RoundTrip(sagaData, resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.GetOnlyList, Is.EqualTo(new[] { 1 }));
            Assert.That(result.GetOnlyIList, Is.EqualTo(new[] { 2 }));
            Assert.That(result.GetOnlyHashSet, Is.EqualTo(new[] { 3 }));
            Assert.That(result.GetOnlyDictionary["a"], Is.EqualTo(4));
            Assert.That(result.GetOnlyNested.Quantity, Is.EqualTo(5));
            Assert.That(result.ReadOnlyField, Is.EqualTo(new[] { 6 }));
        }
    }

    [Test]
    public void CollectionWithInitialItemsDuplicatesThemAsNewtonsoftJsonDoes()
    {
        var sagaData = new CollectionWithInitialItemsSagaData();
        sagaData.Tags.Add("added");

        var result = RoundTrip(sagaData);
        var newtonsoftResult = ReleasedNewtonsoftSerializer.Deserialize<CollectionWithInitialItemsSagaData>(new StringReader(ReleasedNewtonsoftSerializer.Serialize(sagaData)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Tags, Is.EqualTo(new[] { "initial", "initial", "added" }));
            Assert.That(newtonsoftResult.Tags, Is.EqualTo(result.Tags));
        }
    }

    [Test]
    public void InitOnlyMembersRoundTrip()
    {
        var result = RoundTrip(new InitOnlySagaData { Name = "name", Values = [1, 2] });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Name, Is.EqualTo("name"));
            Assert.That(result.Values, Is.EqualTo(new[] { 1, 2 }));
        }
    }

    [Test]
    public void DefaultValueOfAMemberWithAnInitializerRoundTrips()
    {
        var result = RoundTrip(new InitializerSagaData { Retries = 0 });

        Assert.That(result.Retries, Is.Zero);
    }

    [Test]
    public void ObjectMemberIsReadBackAsJsonElement()
    {
        var result = RoundTrip(new ObjectMemberSagaData { Payload = new ShapeLine { Product = "p" } });

        Assert.That(result.Payload, Is.TypeOf<JsonElement>());
    }

    [Test]
    public void ObjectValuesAreReadBackAsJsonElements()
    {
        var result = RoundTrip(new ObjectValuesSagaData { Values = new Dictionary<string, object> { ["number"] = 1, ["text"] = "t" } });

        Assert.That(result.Values["number"], Is.TypeOf<JsonElement>());
    }

    [Test]
    public void MembersWithAConverterUseIt()
    {
        var result = RoundTrip(new ConverterMemberSagaData { Shape = new ShapeCircle { Size = 4 } });

        Assert.That(result.Shape.Size, Is.EqualTo(4));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("\"text\"")]
    [TestCase("1")]
    [TestCase("{\"Number\":\"x\"}")]
    [TestCase("{\"Number\":1")]
    public void InvalidDocumentThrowsSerializationException(string json)
    {
        Assert.Throws<SerializationException>(() => CreateSerializer<RepresentativeSagaData>().Deserialize(new StringReader(json)));
    }

    [Test]
    public void MissingTypeInformationIsReportedWithoutSerializationException()
    {
        var serializer = new SystemTextJsonSagaDataSerializer(typeof(InitializerSagaData), SourceGeneratedOptions);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serializer.HasTypeInfo, Is.False);
            Assert.That(serializer.SagaDataType, Is.EqualTo(typeof(InitializerSagaData)));
            Assert.Throws<InvalidOperationException>(() => serializer.Serialize(new InitializerSagaData()));
            Assert.Throws<InvalidOperationException>(() => serializer.Deserialize(new StringReader("{}")));
        }
    }

    [Test]
    public void ContractErrorsAreRaisedOnUseWithoutSerializationException()
    {
        var serializer = CreateSerializer<ConflictingNamesSagaData>();

        Assert.That(() => serializer.HasTypeInfo, Throws.InvalidOperationException);
    }

    public class ThrowingSagaData : ContainSagaData
    {
        public string Broken => throw new InvalidOperationException("Getter failed");
    }
}
