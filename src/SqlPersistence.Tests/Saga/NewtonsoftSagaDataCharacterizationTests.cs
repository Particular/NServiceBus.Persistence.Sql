using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using NServiceBus;
using NServiceBus.Extensibility;
using NServiceBus.Persistence;
using NServiceBus.Sagas;
using NUnit.Framework;
using Particular.Approvals;

[TestFixture]
public class NewtonsoftSagaDataCharacterizationTests
{
    [Test]
    public void DefaultSettings()
    {
        var sagaInfo = CreateSagaInfo(Serializer.JsonSerializer, writer => new JsonTextWriter(writer));

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void StringEnumConverterSettings()
    {
        var serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            Converters = [new StringEnumConverter(), new ReadOnlyMemoryConverter()]
        });
        var sagaInfo = CreateSagaInfo(serializer, writer => new JsonTextWriter(writer));

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void StringEnumConverterOnlySettings()
    {
        var serializer = JsonSerializer.Create(new JsonSerializerSettings { Converters = [new StringEnumConverter()] });
        var sagaInfo = CreateSagaInfo(serializer, writer => new JsonTextWriter(writer));

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void CustomSettingsWithoutDefaultValueHandling()
    {
        var serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            Converters = [new ReadOnlyMemoryConverter()]
        });
        var sagaInfo = CreateSagaInfo(serializer, writer => new JsonTextWriter(writer));

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void CustomTextWriterCreator()
    {
        var sagaInfo = CreateSagaInfo(Serializer.JsonSerializer, writer => new JsonTextWriter(writer) { Indentation = 4 });

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void ObsoleteStringBuilderWriterCreator()
    {
        var sagaInfo = CreateSagaInfo(
            Serializer.JsonSerializer,
            writer => throw new InvalidOperationException("The text writer creator must not be used when a StringBuilder writer creator is configured."),
            builder => new JsonTextWriter(new StringWriter(builder)) { Indentation = 3 });

        Approver.Verify(sagaInfo.ToJson(NewSagaData()));
    }

    [Test]
    public void ToJsonRestoresIdentityProperties()
    {
        var sagaInfo = CreateSagaInfo(Serializer.JsonSerializer, writer => new JsonTextWriter(writer));
        var sagaData = NewSagaData();

        _ = sagaInfo.ToJson(sagaData);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sagaData.Id, Is.EqualTo(SagaId));
            Assert.That(sagaData.Originator, Is.EqualTo("theOriginator"));
            Assert.That(sagaData.OriginalMessageId, Is.EqualTo("theOriginalMessageId"));
        }
    }

    [Test]
    public void DefaultSettingsRoundTrip()
    {
        var sagaInfo = CreateSagaInfo(Serializer.JsonSerializer, writer => new JsonTextWriter(writer));
        var original = NewSagaData();

        var json = sagaInfo.ToJson(original);
        var result = sagaInfo.FromString<NewtonsoftSagaData>(new StringReader(json), new Version(1, 0));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Text, Is.EqualTo(original.Text));
            Assert.That(result.Number, Is.EqualTo(original.Number));
            Assert.That(result.Flag, Is.EqualTo(original.Flag));
            Assert.That(result.Color, Is.EqualTo(original.Color));
            Assert.That(result.Identifier, Is.EqualTo(original.Identifier));
            Assert.That(result.Timestamp, Is.EqualTo(original.Timestamp));
            Assert.That(result.Offset, Is.EqualTo(original.Offset));
            Assert.That(result.Amount, Is.EqualTo(original.Amount));
            Assert.That(result.NotANumber, Is.NaN);
            Assert.That(result.Fraction, Is.EqualTo(original.Fraction));
            Assert.That(result.Bytes.ToArray(), Is.EqualTo(original.Bytes.ToArray()));
            Assert.That(result.Child.Name, Is.EqualTo(original.Child.Name));
            Assert.That(result.Items, Is.EqualTo(original.Items));
            Assert.That(result.GetOnlyItems, Is.EqualTo(original.GetOnlyItems));
            Assert.That(result.Counts, Is.EqualTo(original.Counts));
            Assert.That(result.WithInitializer, Is.EqualTo(7));
        }
    }

    static readonly Guid SagaId = new("11111111-2222-3333-4444-555555555555");

    static NewtonsoftSagaData NewSagaData()
    {
        var sagaData = new NewtonsoftSagaData
        {
            Id = SagaId,
            Originator = "theOriginator",
            OriginalMessageId = "theOriginalMessageId",
            Text = "theText \"quoted\" Zürich 😀",
            Number = 42,
            Flag = true,
            Color = NewtonsoftSagaData.Colors.Green,
            Identifier = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
            Timestamp = new DateTime(2026, 12, 4, 10, 11, 12, 123, DateTimeKind.Utc),
            Offset = new DateTimeOffset(2026, 12, 4, 10, 11, 12, 123, TimeSpan.FromHours(2)),
            Amount = 1234.5600m,
            NotANumber = double.NaN,
            Fraction = 0.1,
            Bytes = new byte[] { 1, 2, 3, 255 },
            Child = new NewtonsoftSagaData.Nested { Name = "theChild", Count = 3 },
            Items = ["one", "two"],
            Counts = new Dictionary<string, int> { ["first"] = 1, ["second"] = 2 },
            WithInitializer = 0
        };
        sagaData.GetOnlyItems.Add("fixed");
        return sagaData;
    }

    static RuntimeSagaInfo CreateSagaInfo(
        JsonSerializer jsonSerializer,
        Func<TextWriter, JsonWriter> writerCreator,
        Func<StringBuilder, JsonWriter> stringBuilderWriterCreator = null)
    {
        var sagaMetadataCollection = new SagaMetadataCollection();
        sagaMetadataCollection.AddRange(SagaMetadata.CreateMany([typeof(NewtonsoftSaga)]));

        var infoCache = new SagaInfoCache(
            versionSpecificSettings: null,
            jsonSerializer: jsonSerializer,
            readerCreator: reader => new JsonTextReader(reader),
            writerCreator: writerCreator,
            tablePrefix: "Characterization_",
            sqlDialect: new SqlDialect.MsSqlServer(),
            metadataCollection: sagaMetadataCollection,
            nameFilter: sagaName => sagaName,
            stringBuilderWriterCreator: stringBuilderWriterCreator);

        return infoCache.GetInfo(typeof(NewtonsoftSagaData));
    }

    public class NewtonsoftSagaData : ContainSagaData
    {
        public enum Colors
        {
            Red,
            Green
        }

        public class Nested
        {
            public string Name { get; set; }
            public int Count { get; set; }
        }

        public string Text { get; set; }
        public string NullText { get; set; }
        public int Number { get; set; }
        public bool Flag { get; set; }
        public Colors Color { get; set; }
        public Guid Identifier { get; set; }
        public DateTime Timestamp { get; set; }
        public DateTimeOffset Offset { get; set; }
        public decimal Amount { get; set; }
        public double NotANumber { get; set; }
        public double Fraction { get; set; }
        public ReadOnlyMemory<byte> Bytes { get; set; }
        public Nested Child { get; set; }
        public List<string> Items { get; set; }
        public List<string> GetOnlyItems { get; } = [];
        public Dictionary<string, int> Counts { get; set; }
        public int WithInitializer { get; set; } = 7;
    }

    public class NewtonsoftSaga :
        Saga<NewtonsoftSagaData>,
        IAmStartedByMessages<NewtonsoftMessage>
    {
        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<NewtonsoftSagaData> mapper) =>
            mapper.ConfigureFinderMapping<NewtonsoftMessage, NewtonsoftFinder>();

        public Task Handle(NewtonsoftMessage message, IMessageHandlerContext context) => Task.CompletedTask;

        public class NewtonsoftFinder : ISagaFinder<NewtonsoftSagaData, NewtonsoftMessage>
        {
            public Task<NewtonsoftSagaData> FindBy(NewtonsoftMessage message, ISynchronizedStorageSession session, IReadOnlyContextBag context, CancellationToken cancellationToken = default) => null;
        }
    }

    public class NewtonsoftMessage : IMessage
    {
    }
}
