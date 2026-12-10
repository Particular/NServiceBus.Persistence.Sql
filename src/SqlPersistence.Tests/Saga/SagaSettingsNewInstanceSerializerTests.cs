using System;
using System.Text.Json;
using NServiceBus;
using NServiceBus.Persistence.Sql;
using NServiceBus.Settings;
using NUnit.Framework;

[TestFixture]
public class SagaSettingsNewInstanceSerializerTests
{
    SettingsHolder settings;
    SagaSettings sagaSettings;

    [SetUp]
    public void SetUp()
    {
        settings = new SettingsHolder();
        sagaSettings = new SagaSettings(settings);
    }

    [Test]
    public void Should_have_no_values_when_nothing_is_configured()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SagaSettings.GetSystemTextJsonOptions(settings), Is.Null);
            Assert.That(SagaSettings.GetNewInstanceSerializer(settings), Is.EqualTo(SagaDataSerializer.Default));
            Assert.That(SagaSettings.GetNewInstanceSerializerPerSaga(settings), Is.Null);
        });
    }

    [Test]
    public void Should_store_system_text_json_options()
    {
        var options = new JsonSerializerOptions();

        sagaSettings.SystemTextJsonOptions(options);

        Assert.That(SagaSettings.GetSystemTextJsonOptions(settings), Is.SameAs(options));
    }

    [Test]
    public void Should_reject_null_system_text_json_options() =>
        Assert.Throws<ArgumentNullException>(() => sagaSettings.SystemTextJsonOptions(null));

    [Test]
    public void Should_store_endpoint_default()
    {
        sagaSettings.NewInstanceSerializer(SagaDataSerializer.SystemTextJson);

        Assert.That(SagaSettings.GetNewInstanceSerializer(settings), Is.EqualTo(SagaDataSerializer.SystemTextJson));
    }

    [Test]
    public void Should_reject_undefined_endpoint_default() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => sagaSettings.NewInstanceSerializer((SagaDataSerializer)7));

    [Test]
    public void Should_store_per_saga_values()
    {
        sagaSettings.NewInstanceSerializer<FirstSaga>(SagaDataSerializer.SystemTextJson);
        sagaSettings.NewInstanceSerializer<SecondSaga>(SagaDataSerializer.NewtonsoftJson);

        var perSaga = SagaSettings.GetNewInstanceSerializerPerSaga(settings);

        Assert.Multiple(() =>
        {
            Assert.That(perSaga, Has.Count.EqualTo(2));
            Assert.That(perSaga[typeof(FirstSaga)], Is.EqualTo(SagaDataSerializer.SystemTextJson));
            Assert.That(perSaga[typeof(SecondSaga)], Is.EqualTo(SagaDataSerializer.NewtonsoftJson));
        });
    }

    [Test]
    public void Should_overwrite_per_saga_value()
    {
        sagaSettings.NewInstanceSerializer<FirstSaga>(SagaDataSerializer.SystemTextJson);
        sagaSettings.NewInstanceSerializer<FirstSaga>(SagaDataSerializer.NewtonsoftJson);

        Assert.That(SagaSettings.GetNewInstanceSerializerPerSaga(settings)[typeof(FirstSaga)], Is.EqualTo(SagaDataSerializer.NewtonsoftJson));
    }

    [Test]
    public void Should_remove_per_saga_value_when_set_to_default()
    {
        sagaSettings.NewInstanceSerializer<FirstSaga>(SagaDataSerializer.SystemTextJson);
        sagaSettings.NewInstanceSerializer<SecondSaga>(SagaDataSerializer.SystemTextJson);

        sagaSettings.NewInstanceSerializer<FirstSaga>(SagaDataSerializer.Default);

        var perSaga = SagaSettings.GetNewInstanceSerializerPerSaga(settings);
        Assert.Multiple(() =>
        {
            Assert.That(perSaga, Does.Not.ContainKey(typeof(FirstSaga)));
            Assert.That(perSaga, Does.ContainKey(typeof(SecondSaga)));
        });
    }

    [Test]
    public void Should_reject_undefined_per_saga_value()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => sagaSettings.NewInstanceSerializer<FirstSaga>((SagaDataSerializer)7));
        Assert.That(SagaSettings.GetNewInstanceSerializerPerSaga(settings), Is.Null);
    }

    [Test]
    public void Should_keep_json_settings_null_unambiguous() =>
        Assert.DoesNotThrow(() => sagaSettings.JsonSettings(null));

    class FirstSaga : Saga
    {
        protected override void ConfigureHowToFindSaga(IConfigureHowToFindSagaWithMessage sagaMessageFindingConfiguration)
        {
        }
    }

    class SecondSaga : Saga
    {
        protected override void ConfigureHowToFindSaga(IConfigureHowToFindSagaWithMessage sagaMessageFindingConfiguration)
        {
        }
    }
}
