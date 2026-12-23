using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NServiceBus;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using NUnit.Framework;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;
using SerializationException = NServiceBus.Persistence.Sql.SerializationException;

[TestFixture]
[NonParallelizable]
public class SagaSerializationSwitchTests
{
    [TearDown]
    public void TearDown() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);

    [Test]
    public void Newtonsoft_json_is_supported_by_default()
    {
        Assert.That(SagaSerializationSwitches.NewtonsoftJsonSupported, Is.True);
    }

    [Test]
    public void Startup_fails_for_a_saga_that_stores_new_instances_with_newtonsoft_json()
    {
        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);

        var exception = Assert.Throws<Exception>(() => BuildSagaInfoCache(new SqlDialect.MsSqlServer(), MetadataFor(typeof(TheSaga)), _ => { }));

        Assert.That(exception.Message, Is.EqualTo("Saga 'SagaSerializationSwitchTests+TheSaga' stores new instances with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'. Store new instances with System.Text.Json, for example with SagaSettings().NewInstanceSerializer<SagaSerializationSwitchTests+TheSaga>(SagaDataSerializer.SystemTextJson), or enable the switch."));
    }

    [Test]
    public void Reading_a_newtonsoft_json_row_fails()
    {
        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);
        var sagaId = Guid.Parse("6c0d7a3e-2b1f-4e58-9a6d-0f4b3c2e1d5a");
        var metadata = MetadataFor(typeof(TheSaga)).Single();
        var sagaInfo = new RuntimeSagaInfo(
            sagaDataType: typeof(TheSaga.SagaData),
            versionSpecificSettings: null,
            metadata: metadata,
            jsonSerializer: null,
            readerCreator: null,
            writerCreator: null,
            tablePrefix: "Test_",
            sqlDialect: new SqlDialect.MsSqlServer(),
            nameFilter: sagaName => sagaName);

        var exception = Assert.Throws<Exception>(() => sagaInfo.Deserialize<TheSaga.SagaData>(new StringReader("{}"), sagaInfo.CurrentVersion, SagaDataFormat.NewtonsoftJson, sagaId));

        Assert.That(exception.Message, Is.EqualTo("The data of saga 'SagaSerializationSwitchTests+TheSaga' with Id '6c0d7a3e-2b1f-4e58-9a6d-0f4b3c2e1d5a' is stored with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled by the runtime switch 'NServiceBus.Persistence.Sql.Sagas.NewtonsoftJsonSupported'."));
    }

    [Test]
    public void Startup_creates_no_newtonsoft_json_serializer()
    {
        var invalidForPostgreSql = new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.Auto };
        Action<SagaSettings> configure = sagaSettings => sagaSettings.JsonSettings(invalidForPostgreSql);

        Assert.Throws<SerializationException>(() => BuildSagaInfoCache(new SqlDialect.PostgreSql(), [], configure));

        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);

        Assert.DoesNotThrow(() => BuildSagaInfoCache(new SqlDialect.PostgreSql(), [], configure));
    }

    static SagaInfoCache BuildSagaInfoCache(SqlDialect dialect, SagaMetadataCollection metadata, Action<SagaSettings> configure)
    {
        var settings = new SettingsHolder();
        settings.Set(metadata);
        configure(new SagaSettings(settings));
        return SqlSagaFeature.BuildSagaInfoCache(dialect, settings, "Test_", sagaName => sagaName);
    }

    static SagaMetadataCollection MetadataFor(Type sagaType)
    {
        var metadata = new SagaMetadataCollection();
        metadata.AddRange(SagaMetadata.CreateMany([sagaType]));
        return metadata;
    }

    public class TheSaga : Saga<TheSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class StartSaga : IMessage
    {
        public string Key { get; set; }
    }
}
