using System;
using System.Collections.Generic;
using System.Linq;
using NServiceBus.Persistence.Sql;
using NUnit.Framework;

[TestFixture]
class NewInstanceSerializerResolverTests
{
    static readonly Type SagaType = typeof(NewInstanceSerializerResolverTests);

    static readonly SagaDataSerializer[] PerSagaValues =
        [SagaDataSerializer.Default, SagaDataSerializer.NewtonsoftJson, SagaDataSerializer.SystemTextJson];

    [TestCase(false, SagaDataSerializer.Default, SagaDataSerializer.Default, SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.None)]
    [TestCase(false, SagaDataSerializer.Default, SagaDataSerializer.NewtonsoftJson, SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.EndpointDefault)]
    [TestCase(false, SagaDataSerializer.Default, SagaDataSerializer.SystemTextJson, SagaDataSerializer.SystemTextJson, NewInstanceSerializerSource.EndpointDefault)]
    [TestCase(false, SagaDataSerializer.SystemTextJson, SagaDataSerializer.Default, SagaDataSerializer.SystemTextJson, NewInstanceSerializerSource.Attribute)]
    [TestCase(false, SagaDataSerializer.NewtonsoftJson, SagaDataSerializer.SystemTextJson, SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.Attribute)]
    [TestCase(true, SagaDataSerializer.Default, SagaDataSerializer.Default, SagaDataSerializer.SystemTextJson, NewInstanceSerializerSource.SagaSettings)]
    [TestCase(true, SagaDataSerializer.SystemTextJson, SagaDataSerializer.SystemTextJson, SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.SagaSettings)]
    public void Should_pick_the_highest_level_that_chooses(bool perSagaSetToOther, SagaDataSerializer attribute, SagaDataSerializer endpointDefault, SagaDataSerializer expected, NewInstanceSerializerSource expectedSource)
    {
        var perSaga = perSagaSetToOther
            ? new Dictionary<Type, SagaDataSerializer>
            {
                [SagaType] = expected
            }
            : null;

        var (serializer, source) = NewInstanceSerializerResolver.Resolve(SagaType, perSaga, attribute, endpointDefault);

        Assert.Multiple(() =>
        {
            Assert.That(serializer, Is.EqualTo(expected));
            Assert.That(source, Is.EqualTo(expectedSource));
        });
    }

    [Test]
    public void Should_ignore_a_per_saga_entry_of_another_saga()
    {
        var perSaga = new Dictionary<Type, SagaDataSerializer> { [typeof(object)] = SagaDataSerializer.SystemTextJson };

        var (serializer, source) = NewInstanceSerializerResolver.Resolve(SagaType, perSaga, SagaDataSerializer.Default, SagaDataSerializer.Default);

        Assert.Multiple(() =>
        {
            Assert.That(serializer, Is.EqualTo(SagaDataSerializer.NewtonsoftJson));
            Assert.That(source, Is.EqualTo(NewInstanceSerializerSource.None));
        });
    }

    [Test]
    public void Should_fall_through_a_per_saga_entry_that_is_default()
    {
        var perSaga = new Dictionary<Type, SagaDataSerializer> { [SagaType] = SagaDataSerializer.Default };

        var (serializer, source) = NewInstanceSerializerResolver.Resolve(SagaType, perSaga, SagaDataSerializer.SystemTextJson, SagaDataSerializer.Default);

        Assert.Multiple(() =>
        {
            Assert.That(serializer, Is.EqualTo(SagaDataSerializer.SystemTextJson));
            Assert.That(source, Is.EqualTo(NewInstanceSerializerSource.Attribute));
        });
    }

    [Test]
    public void Should_follow_the_precedence_order_for_every_combination()
    {
        var unset = (IReadOnlyDictionary<Type, SagaDataSerializer>)null;
        var perSagaChoices = PerSagaValues
            .Select(value => (IReadOnlyDictionary<Type, SagaDataSerializer>)new Dictionary<Type, SagaDataSerializer> { [SagaType] = value })
            .Prepend(unset);

        foreach (var perSaga in perSagaChoices)
        {
            foreach (var attribute in PerSagaValues)
            {
                foreach (var endpointDefault in PerSagaValues)
                {
                    var perSagaValue = perSaga?[SagaType] ?? SagaDataSerializer.Default;
                    var expected = new[]
                        {
                            (perSagaValue, NewInstanceSerializerSource.SagaSettings),
                            (attribute, NewInstanceSerializerSource.Attribute),
                            (endpointDefault, NewInstanceSerializerSource.EndpointDefault),
                            (SagaDataSerializer.NewtonsoftJson, NewInstanceSerializerSource.None)
                        }
                        .First(level => level.Item1 != SagaDataSerializer.Default || level.Item2 == NewInstanceSerializerSource.None);

                    var actual = NewInstanceSerializerResolver.Resolve(SagaType, perSaga, attribute, endpointDefault);

                    Assert.That(actual, Is.EqualTo(expected), $"per saga {perSaga?[SagaType].ToString() ?? "unset"}, attribute {attribute}, endpoint default {endpointDefault}");
                }
            }
        }
    }
}
