using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Sagas;
using NServiceBus.Settings;
using NUnit.Framework;
using Particular.Approvals;
using SagaSettings = NServiceBus.Persistence.Sql.SagaSettings;

[TestFixture]
[NonParallelizable]
public class SagaDiagnosticsTests
{
    [TearDown]
    public void TearDown() => AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, true);

    [Test]
    public void Nothing_configured_emits_the_four_fields_of_the_anonymous_section()
    {
        var section = BuildSection([typeof(PlainSaga)], _ => { });

        var anonymousSection = new
        {
            CustomJsonSettings = false,
            VersionSpecificJsonSettings = false,
            CustomSagaWriter = false,
            CustomSagaReader = false
        };

        Assert.That(Serialize(section, indented: false), Is.EqualTo(Serialize(anonymousSection, indented: false)));
    }

    [Test]
    public void Nothing_configured_matches_the_approved_section()
    {
        var section = BuildSection([typeof(PlainSaga)], _ => { });

        Approver.Verify(Serialize(section, indented: true));
    }

    [Test]
    public void Configured_section_lists_the_effective_serializer_per_saga()
    {
        var section = BuildSection([typeof(PlainSaga), typeof(AttributeSaga), typeof(OverriddenSaga)], s =>
        {
            s.SystemTextJsonOptions(new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
            s.NewInstanceSerializer<OverriddenSaga>(SagaDataSerializer.SystemTextJson);
        });

        Approver.Verify(Serialize(section, indented: true));
    }

    [Test]
    public void Switch_off_emits_the_system_text_json_section()
    {
        AppContext.SetSwitch(SagaSerializationSwitches.NewtonsoftJsonSupportedName, false);

        var section = BuildSection([typeof(AttributeSaga)], _ => { });

        Approver.Verify(Serialize(section, indented: true));
    }

    [Test]
    public void Endpoint_default_emits_the_system_text_json_section()
    {
        var section = BuildSection([typeof(PlainSaga)], s => s.NewInstanceSerializer(SagaDataSerializer.NewtonsoftJson));

        Assert.That(section.SystemTextJson, Is.Not.Null);
        Assert.That(section.SystemTextJson.EndpointDefault, Is.EqualTo("NewtonsoftJson"));
    }

    [Test]
    public void Per_saga_setting_emits_the_system_text_json_section()
    {
        var section = BuildSection([typeof(PlainSaga)], s => s.NewInstanceSerializer<PlainSaga>(SagaDataSerializer.NewtonsoftJson));

        Assert.That(section.SystemTextJson, Is.Not.Null);
    }

    [Test]
    public void Per_saga_setting_of_a_saga_that_is_not_hosted_emits_the_system_text_json_section()
    {
        var section = BuildSection([typeof(PlainSaga)], s => s.NewInstanceSerializer<AttributeSaga>(SagaDataSerializer.SystemTextJson));

        Assert.That(section.SystemTextJson, Is.Not.Null);
    }

    [Test]
    public void Attribute_emits_the_system_text_json_section()
    {
        var section = BuildSection([typeof(AttributeSaga)], _ => { });

        Assert.That(section.SystemTextJson, Is.Not.Null);
    }

    [Test]
    public void Options_emit_the_system_text_json_section()
    {
        var section = BuildSection([typeof(PlainSaga)], s => s.SystemTextJsonOptions(new JsonSerializerOptions()));

        Assert.That(section.SystemTextJson, Is.Not.Null);
    }

    [Test]
    public void Newtonsoft_json_settings_leave_the_system_text_json_section_out()
    {
        var section = BuildSection([typeof(PlainSaga)], s => s.JsonSettings(new Newtonsoft.Json.JsonSerializerSettings()));

        Assert.That(section.SystemTextJson, Is.Null);
        Assert.That(section.CustomJsonSettings, Is.True);
    }

    static SagaDiagnostics BuildSection(Type[] sagaTypes, Action<SagaSettings> configure)
    {
        var metadata = new SagaMetadataCollection();
        metadata.AddRange(SagaMetadata.CreateMany(sagaTypes));
        var settings = new SettingsHolder();
        settings.Set(metadata);
        configure(new SagaSettings(settings));
        var cache = SqlSagaFeature.BuildSagaInfoCache(new SqlDialect.MsSqlServer(), settings, "Test_", sagaName => sagaName);
        return SagaDiagnostics.Create(settings, cache, metadata);
    }

    // Core 10.2.10 writes the sections as a Dictionary<string, object> with reflection-based System.Text.Json and default options plus a Type converter.
    static string Serialize(object section, bool indented) => JsonSerializer.Serialize(new Dictionary<string, object> { [SagaDiagnostics.SectionName] = section }, new JsonSerializerOptions { WriteIndented = indented });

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

    public class OverriddenSaga : Saga<OverriddenSaga.SagaData>, IAmStartedByMessages<StartSaga>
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
