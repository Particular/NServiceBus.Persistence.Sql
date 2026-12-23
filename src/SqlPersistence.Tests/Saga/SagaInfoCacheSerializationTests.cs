using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using NUnit.Framework;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

[TestFixture]
[NonParallelizable]
public class SagaInfoCacheSerializationTests
{
    [TearDown]
    public void TearDown() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);

    [Test]
    public void Nothing_configured_stores_new_instances_with_newtonsoft_json()
    {
        var sagaInfo = Build([typeof(PlainSaga)], _ => { }).GetInfo(typeof(PlainSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sagaInfo.NewInstanceFormat, Is.EqualTo(SagaDataFormat.NewtonsoftJson));
            Assert.That(sagaInfo.NewInstanceFormatSource, Is.EqualTo(NewInstanceSerializerSource.None));
        }
    }

    [Test]
    public void Attribute_selects_system_text_json()
    {
        var sagaInfo = Build([typeof(AttributeSaga)], _ => { }).GetInfo(typeof(AttributeSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sagaInfo.NewInstanceFormat, Is.EqualTo(SagaDataFormat.SystemTextJson));
            Assert.That(sagaInfo.NewInstanceFormatSource, Is.EqualTo(NewInstanceSerializerSource.Attribute));
        }
    }

    [Test]
    public void Per_saga_setting_overrides_the_attribute()
    {
        var sagaInfo = Build([typeof(AttributeSaga)], s => s.NewInstanceSerializer<AttributeSaga>(SagaDataSerializer.NewtonsoftJson)).GetInfo(typeof(AttributeSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sagaInfo.NewInstanceFormat, Is.EqualTo(SagaDataFormat.NewtonsoftJson));
            Assert.That(sagaInfo.NewInstanceFormatSource, Is.EqualTo(NewInstanceSerializerSource.SagaSettings));
        }
    }

    [Test]
    public void Endpoint_default_applies_to_sagas_without_attribute_or_per_saga_setting()
    {
        var cache = Build([typeof(PlainSaga), typeof(AttributeSaga)], s =>
        {
            s.NewInstanceSerializer(SagaDataSerializer.SystemTextJson);
            s.NewInstanceSerializer<AttributeSaga>(SagaDataSerializer.NewtonsoftJson);
        });
        var plain = cache.GetInfo(typeof(PlainSaga.SagaData));
        var attributed = cache.GetInfo(typeof(AttributeSaga.SagaData));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plain.NewInstanceFormat, Is.EqualTo(SagaDataFormat.SystemTextJson));
            Assert.That(plain.NewInstanceFormatSource, Is.EqualTo(NewInstanceSerializerSource.EndpointDefault));
            Assert.That(attributed.NewInstanceFormat, Is.EqualTo(SagaDataFormat.NewtonsoftJson));
            Assert.That(attributed.NewInstanceFormatSource, Is.EqualTo(NewInstanceSerializerSource.SagaSettings));
        }
    }

    [Test]
    public void Startup_fails_when_the_options_have_no_type_information()
    {
        var exception = Assert.Throws<Exception>(() => Build([typeof(AttributeSaga)], s => s.SystemTextJsonOptions(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() })));

        Assert.That(exception.Message, Is.EqualTo("Saga 'SagaInfoCacheSerializationTests+AttributeSaga' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type 'SagaInfoCacheSerializationTests+AttributeSaga+SagaData'. Add [JsonSerializable(typeof(SagaInfoCacheSerializationTests+AttributeSaga+SagaData))] to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."));
    }

    [Test]
    public void Startup_fails_for_an_abstract_member_without_polymorphism_metadata()
    {
        var exception = Assert.Throws<Exception>(() => Build([typeof(AbstractMemberSaga)], s => s.NewInstanceSerializer(SagaDataSerializer.SystemTextJson)));

        Assert.That(exception.Message, Is.EqualTo("Saga 'SagaInfoCacheSerializationTests+AbstractMemberSaga' stores new instances with System.Text.Json, but member 'SagaInfoCacheSerializationTests+AbstractMemberSaga+SagaData.Shape' has the abstract type or interface 'SagaInfoCacheSerializationTests+Shape' without polymorphism metadata. System.Text.Json would store only the members of 'SagaInfoCacheSerializationTests+Shape' and could not read the saga back. Annotate 'SagaInfoCacheSerializationTests+Shape' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."));
    }

    [Test]
    public void Sagas_that_store_new_instances_with_newtonsoft_json_are_not_checked_against_the_system_text_json_contract()
    {
        Assert.DoesNotThrow(() => Build([typeof(AbstractMemberSaga)], s => s.SystemTextJsonOptions(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() })));
    }

    [Test]
    public void Startup_fails_with_switch_off_only_for_sagas_that_store_new_instances_with_newtonsoft_json()
    {
        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);

        Assert.DoesNotThrow(() => Build([typeof(AttributeSaga)], _ => { }));
        var exception = Assert.Throws<Exception>(() => Build([typeof(AttributeSaga), typeof(PlainSaga)], _ => { }));

        Assert.That(exception.Message, Does.StartWith("Saga 'SagaInfoCacheSerializationTests+PlainSaga' stores new instances with Newtonsoft.Json, but Newtonsoft.Json saga serialization is disabled"));
    }

    [Test]
    public void Startup_fails_for_an_undefined_attribute_value()
    {
        var exception = Assert.Throws<Exception>(() => Build([typeof(UndefinedAttributeSaga)], _ => { }));

        Assert.That(exception.Message, Is.EqualTo("Saga 'SagaInfoCacheSerializationTests+UndefinedAttributeSaga' has an undefined SqlSagaAttribute.NewInstanceSerializer value '7'."));
    }

    [Test]
    public void Startup_logs_members_that_are_not_read_back()
    {
        var cache = Build([typeof(GetOnlyMemberSaga)], s => s.NewInstanceSerializer(SagaDataSerializer.SystemTextJson));

        Assert.That(cache.StartupWarnings, Is.EqualTo(new[]
        {
            "Member 'SagaInfoCacheSerializationTests+GetOnlyMemberSaga+SagaData.Items' of the data of saga 'SagaInfoCacheSerializationTests+GetOnlyMemberSaga' has no setter and is not populated when the saga is loaded, so its value is stored but not read back. Add a setter, use JsonObjectCreationHandling.Populate on a type with a parameterless constructor, or mark the member [JsonIgnore]."
        }));
    }

    [Test]
    public void Startup_logs_per_saga_settings_of_sagas_the_endpoint_does_not_host()
    {
        var cache = Build([typeof(PlainSaga)], s => s.NewInstanceSerializer<AttributeSaga>(SagaDataSerializer.SystemTextJson));

        Assert.That(cache.StartupWarnings, Is.EqualTo(new[]
        {
            "SagaSettings().NewInstanceSerializer<SagaInfoCacheSerializationTests+AttributeSaga>() is configured, but the endpoint does not host saga 'SagaInfoCacheSerializationTests+AttributeSaga'. The setting is ignored."
        }));
    }

    [Test]
    public void Nothing_configured_logs_nothing()
    {
        var cache = Build([typeof(PlainSaga), typeof(GetOnlyMemberSaga)], _ => { });

        Assert.That(cache.StartupWarnings, Is.Empty);
    }

    [TestCase(null, 1, false)]
    [TestCase("SystemTextJson:1", 2, false)]
    [TestCase("SystemTextJson:2", 2, true)]
    public void Row_format_follows_the_marker_and_its_stamp(string marker, int concurrency, bool expectSystemTextJson)
    {
        var sagaInfo = Build([typeof(PlainSaga)], _ => { }).GetInfo(typeof(PlainSaga.SagaData));

        Assert.That(sagaInfo.ResolveRowFormat(marker, concurrency, Guid.NewGuid()), Is.EqualTo(expectSystemTextJson ? SagaDataFormat.SystemTextJson : SagaDataFormat.NewtonsoftJson));
    }

    [Test]
    public void Reading_a_system_text_json_row_without_type_information_fails()
    {
        var sagaId = Guid.Parse("6c0d7a3e-2b1f-4e58-9a6d-0f4b3c2e1d5a");
        var sagaInfo = Build([typeof(PlainSaga)], s => s.SystemTextJsonOptions(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() })).GetInfo(typeof(PlainSaga.SagaData));

        var exception = Assert.Throws<Exception>(() => sagaInfo.Deserialize<PlainSaga.SagaData>(new StringReader("{}"), sagaInfo.CurrentVersion, SagaDataFormat.SystemTextJson, sagaId));

        Assert.That(exception.Message, Is.EqualTo("The data of saga 'SagaInfoCacheSerializationTests+PlainSaga' with Id '6c0d7a3e-2b1f-4e58-9a6d-0f4b3c2e1d5a' is stored with System.Text.Json, but the System.Text.Json options have no type information for 'SagaInfoCacheSerializationTests+PlainSaga+SagaData'. Add the type to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."));
    }

    static SagaInfoCache Build(Type[] sagaTypes, Action<SagaSettings> configure)
    {
        var metadata = new SagaMetadataCollection();
        metadata.AddRange(SagaMetadata.CreateMany(sagaTypes));
        var settings = new SettingsHolder();
        settings.Set(metadata);
        configure(new SagaSettings(settings));
        return SqlSagaFeature.BuildSagaInfoCache(new SqlDialect.MsSqlServer(), settings, "Test_", sagaName => sagaName);
    }

    public class PlainSaga : Saga<PlainSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    [SqlSaga(NewInstanceSerializer = SagaDataSerializer.SystemTextJson)]
    public class AttributeSaga : Saga<AttributeSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    [SqlSaga(NewInstanceSerializer = (SagaDataSerializer)7)]
    public class UndefinedAttributeSaga : Saga<UndefinedAttributeSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class AbstractMemberSaga : Saga<AbstractMemberSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
            public Shape Shape { get; set; }
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public class GetOnlyMemberSaga : Saga<GetOnlyMemberSaga.SagaData>, IAmStartedByMessages<StartSaga>
    {
        public class SagaData : ContainSagaData
        {
            public string Key { get; set; }
            public IReadOnlyList<int> Items { get; } = [];
        }

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<SagaData> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartSaga>(m => m.Key);

        public Task Handle(StartSaga message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    public abstract class Shape
    {
        public int Size { get; set; }
    }

    public class StartSaga : IMessage
    {
        public string Key { get; set; }
    }
}
