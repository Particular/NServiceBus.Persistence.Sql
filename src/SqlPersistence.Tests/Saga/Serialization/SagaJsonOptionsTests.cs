using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using NUnit.Framework;

[TestFixture]
public class SagaJsonOptionsTests
{
    [Test]
    public void DefaultOptionsAvoidKnownCausesOfSilentDataLoss()
    {
        var options = SagaJsonOptions.CreateDefault();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.IsReadOnly, Is.True);
            Assert.That(options.TypeInfoResolver, Is.InstanceOf<DefaultJsonTypeInfoResolver>());
            Assert.That(options.PreferredObjectCreationHandling, Is.EqualTo(JsonObjectCreationHandling.Populate));
            Assert.That(options.IncludeFields, Is.True);
            Assert.That(options.PropertyNameCaseInsensitive, Is.True);
            Assert.That(options.NumberHandling, Is.EqualTo(JsonNumberHandling.AllowNamedFloatingPointLiterals));
            Assert.That(options.AllowOutOfOrderMetadataProperties, Is.True);
            Assert.That(options.Encoder, Is.SameAs(NonAsciiPreservingJavaScriptEncoder.Instance));
            Assert.That(options.WriteIndented, Is.False);
            Assert.That(options.DefaultIgnoreCondition, Is.EqualTo(JsonIgnoreCondition.Never));
            Assert.That(options.MaxDepth, Is.Zero.Or.EqualTo(64));
            Assert.That(options.Converters, Is.Empty);
        }
    }

    [Test]
    public void UserOptionsAreCopiedAndUserChangesAfterwardsHaveNoEffect()
    {
        var userOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        var options = SagaJsonOptions.Create(userOptions);
        userOptions.PropertyNamingPolicy = null;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options, Is.Not.SameAs(userOptions));
            Assert.That(options.IsReadOnly, Is.True);
            Assert.That(userOptions.IsReadOnly, Is.False);
            Assert.That(options.PropertyNamingPolicy, Is.SameAs(JsonNamingPolicy.CamelCase));
        }
    }

    [Test]
    public void UserOptionsGetOutOfOrderMetadataPropertiesForced()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { AllowOutOfOrderMetadataProperties = false });

        Assert.That(options.AllowOutOfOrderMetadataProperties, Is.True);
    }

    [Test]
    public void UserOptionsWithoutEncoderGetTheNonAsciiPreservingEncoder()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions());

        Assert.That(options.Encoder, Is.SameAs(NonAsciiPreservingJavaScriptEncoder.Instance));
    }

    [Test]
    public void UserOptionsKeepTheirEncoder()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        Assert.That(options.Encoder, Is.SameAs(JavaScriptEncoder.UnsafeRelaxedJsonEscaping));
    }

    [Test]
    public void UserOptionsKeepEverythingElseAsGiven()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions
        {
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Replace,
            IncludeFields = false,
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.Strict,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() }
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.PreferredObjectCreationHandling, Is.EqualTo(JsonObjectCreationHandling.Replace));
            Assert.That(options.IncludeFields, Is.False);
            Assert.That(options.PropertyNameCaseInsensitive, Is.False);
            Assert.That(options.NumberHandling, Is.EqualTo(JsonNumberHandling.Strict));
            Assert.That(options.WriteIndented, Is.True);
            Assert.That(options.DefaultIgnoreCondition, Is.EqualTo(JsonIgnoreCondition.WhenWritingNull));
            Assert.That(options.Converters, Has.One.InstanceOf<JsonStringEnumConverter>());
        }
    }

    [Test]
    public void UserOptionsWithoutResolverUseReflectionWhenReflectionIsEnabled()
    {
        Assume.That(JsonSerializer.IsReflectionEnabledByDefault, Is.True);

        var options = SagaJsonOptions.Create(new JsonSerializerOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.TypeInfoResolver, Is.InstanceOf<DefaultJsonTypeInfoResolver>());
            Assert.That(options.TryGetTypeInfo(typeof(RepresentativeSagaData), out _), Is.True);
        }
    }

    [Test]
    public void UserResolverIsNeverCombinedWithReflection()
    {
        Assume.That(JsonSerializer.IsReflectionEnabledByDefault, Is.True);

        var options = SagaJsonOptions.Create(new JsonSerializerOptions { TypeInfoResolver = SagaDataShapesJsonContext.Default });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.TryGetTypeInfo(typeof(RepresentativeSagaData), out var typeInfo), Is.True);
            Assert.That(typeInfo.OriginatingResolver, Is.SameAs(SagaDataShapesJsonContext.Default));
            Assert.That(options.TryGetTypeInfo(typeof(InitializerSagaData), out _), Is.False);
        }
    }

    [Test]
    public void ReadOnlyContextOptionsCanBeUsed()
    {
        var options = SagaJsonOptions.Create(SagaDataShapesJsonContext.Default.Options);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.AllowOutOfOrderMetadataProperties, Is.True);
            Assert.That(options.Encoder, Is.SameAs(NonAsciiPreservingJavaScriptEncoder.Instance));
            Assert.That(options.TryGetTypeInfo(typeof(RepresentativeSagaData), out _), Is.True);
            Assert.That(options.TryGetTypeInfo(typeof(InitializerSagaData), out _), Is.False);
        }
    }

    [Test]
    public void OptionsWithAnEmptyResolverBecomeReadOnlyAndHaveNoTypeInformation()
    {
        // The resolver the options use when reflection is disabled and no resolver is supplied.
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.IsReadOnly, Is.True);
            Assert.That(options.TryGetTypeInfo(typeof(RepresentativeSagaData), out _), Is.False);
        }
    }

    [Test]
    public void OptionsWithoutResolverCannotBecomeReadOnly()
    {
        Assert.Throws<InvalidOperationException>(() => new JsonSerializerOptions().MakeReadOnly());
    }

    [Test]
    public void NullUserOptionsThrow()
    {
        Assert.Throws<ArgumentNullException>(() => SagaJsonOptions.Create(null));
    }
}
