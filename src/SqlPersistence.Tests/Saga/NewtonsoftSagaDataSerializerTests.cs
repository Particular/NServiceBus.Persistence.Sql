using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using NUnit.Framework;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

[TestFixture]
public class NewtonsoftSagaDataSerializerTests
{
    const string DefaultJson = """
        {
          "Key": "Key",
          "Count": 42,
          "Status": 1,
          "Reference": "0f8fad5b-d9cb-469f-a165-70867728950e",
          "Due": "2026-12-04T13:14:15Z",
          "Address": {
            "Street": "Main Street",
            "Number": 7
          },
          "Items": [
            "initial",
            "added"
          ],
          "Totals": {
            "first": 1,
            "second": 2
          },
          "Payload": "AQID"
        }
        """;

    [Test]
    public void Default_settings()
    {
        var sagaInfo = BuildSagaInfo(new SqlDialect.MsSqlServer(), _ => { });

        var json = sagaInfo.ToJson(CreateSagaData());

        AssertJson(json, DefaultJson);
        Assert.That(sagaInfo.FromString<TheSaga.SagaData>(new StringReader(json), sagaInfo.CurrentVersion).Payload.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test]
    public void Custom_json_settings()
    {
        var sagaInfo = BuildSagaInfo(new SqlDialect.MsSqlServer(), sagaSettings => sagaSettings.JsonSettings(new JsonSerializerSettings
        {
            Converters = [new StringEnumConverter()]
        }));

        var json = sagaInfo.ToJson(CreateSagaData());

        AssertJson(json, """{"Key":"Key","Count":42,"Status":"Shipped","Reference":"0f8fad5b-d9cb-469f-a165-70867728950e","Due":"2026-12-04T13:14:15Z","Address":{"Street":"Main Street","Number":7},"Items":["initial","added"],"Totals":{"first":1,"second":2},"Payload":{"Length":3,"IsEmpty":false},"Unset":0,"Id":"00000000-0000-0000-0000-000000000000","Originator":null,"OriginalMessageId":null}""");
    }

    [Test]
    public void Custom_writer_creator()
    {
        var sagaInfo = BuildSagaInfo(new SqlDialect.MsSqlServer(), sagaSettings => sagaSettings.WriterCreator(writer => new JsonTextWriter(writer)
        {
            Indentation = 1,
            IndentChar = '\t'
        }));

        var json = sagaInfo.ToJson(CreateSagaData());

        AssertJson(json, DefaultJson.Replace("  ", "\t"));
    }

    [Test]
    public void Obsolete_string_builder_writer_creator()
    {
#pragma warning disable CS0618
        var sagaInfo = BuildSagaInfo(new SqlDialect.MsSqlServer(), sagaSettings => sagaSettings.WriterCreator((StringBuilder builder) => new JsonTextWriter(new StringWriter(builder))
        {
            QuoteChar = '\''
        }));
#pragma warning restore CS0618

        var json = sagaInfo.ToJson(CreateSagaData());

        AssertJson(json, DefaultJson.Replace('"', '\''));
    }

    [Test]
    public void Version_specific_settings()
    {
        var oldVersion = new Version(0, 1, 0, 0);
        var sagaInfo = BuildSagaInfo(new SqlDialect.MsSqlServer(), sagaSettings => sagaSettings.JsonSettingsForVersion((_, version) =>
            version == oldVersion ? new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error } : null));
        const string jsonWithRemovedMember = """{"Key":"Key","Removed":1}""";

        var json = sagaInfo.ToJson(CreateSagaData());
        var readWithCurrentVersion = sagaInfo.FromString<TheSaga.SagaData>(new StringReader(jsonWithRemovedMember), sagaInfo.CurrentVersion);

        AssertJson(json, DefaultJson);
        Assert.That(readWithCurrentVersion.Key, Is.EqualTo("Key"));
        var exception = Assert.Throws<SerializationException>(() => sagaInfo.FromString<TheSaga.SagaData>(new StringReader(jsonWithRemovedMember), oldVersion));
        Assert.That(exception.InnerException, Is.InstanceOf<JsonSerializationException>());
    }

    [Test]
    public void PostgreSql_validates_json_settings()
    {
        var invalidSettings = new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Auto };
        var oldVersion = new Version(0, 1, 0, 0);

        Assert.Throws<SerializationException>(() => BuildSagaInfo(new SqlDialect.PostgreSql(), sagaSettings => sagaSettings.JsonSettings(invalidSettings)));

        var sagaInfo = BuildSagaInfo(new SqlDialect.PostgreSql(), sagaSettings => sagaSettings.JsonSettingsForVersion((_, version) => version == oldVersion ? invalidSettings : null));
        Assert.Throws<SerializationException>(() => sagaInfo.FromString<TheSaga.SagaData>(new StringReader("{}"), oldVersion));
    }

    static void AssertJson(string actual, string expected) => Assert.That(actual.ReplaceLineEndings("\n"), Is.EqualTo(expected.ReplaceLineEndings("\n")));

    static RuntimeSagaInfo BuildSagaInfo(SqlDialect dialect, Action<SagaSettings> configure)
    {
        var settings = new SettingsHolder();
        var metadata = new SagaMetadataCollection();
        metadata.AddRange(SagaMetadata.CreateMany([typeof(TheSaga)]));
        settings.Set(metadata);
        configure(new SagaSettings(settings));

        var infoCache = SqlSagaFeature.BuildSagaInfoCache(dialect, settings, "Test_", sagaName => sagaName);

        return infoCache.GetInfo(typeof(TheSaga.SagaData));
    }

    static TheSaga.SagaData CreateSagaData() => new()
    {
        Id = Guid.Parse("c3a5f0b6-4f2e-4d71-9d5a-2f3c1b7e8a90"),
        Originator = "Originator",
        OriginalMessageId = "OriginalMessageId",
        Key = "Key",
        Count = 42,
        Status = TheSaga.Status.Shipped,
        Reference = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
        Due = new DateTime(2026, 12, 4, 13, 14, 15, DateTimeKind.Utc),
        Address = new TheSaga.Address { Street = "Main Street", Number = 7 },
        Items = ["initial", "added"],
        Totals = new Dictionary<string, int> { ["first"] = 1, ["second"] = 2 },
        Payload = new byte[] { 1, 2, 3 },
        Unset = 0
    };

    public class TheSaga : Saga<TheSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
            public int Count { get; set; }
            public Status Status { get; set; }
            public Guid Reference { get; set; }
            public DateTime Due { get; set; }
            public Address Address { get; set; }
            public List<string> Items { get; set; } = ["initial"];
            public Dictionary<string, int> Totals { get; set; }
            public ReadOnlyMemory<byte> Payload { get; set; }
            public int Unset { get; set; } = 5;
        }

        public class Address
        {
            public string Street { get; set; }
            public int Number { get; set; }
        }

        public enum Status
        {
            Created,
            Shipped
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class StartSaga : IMessage
    {
        public string Key { get; set; }
    }
}
