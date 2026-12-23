using System;
using NServiceBus;
using NUnit.Framework;

[TestFixture]
public class TransitionalPropertyAccessorTests
{
    [Test]
    public void ReadsPublicProperty()
    {
        var accessor = typeof(SagaData).GetPropertyAccessor<IContainSagaData>(nameof(SagaData.PublicProperty));

        Assert.That(accessor(new SagaData { PublicProperty = "public" }), Is.EqualTo("public"));
    }

    [Test]
    public void ReadsNonPublicPropertyWhenNothingIsTrimmed()
    {
        var accessor = typeof(SagaData).GetPropertyAccessor<IContainSagaData>("NonPublicProperty");

        Assert.That(accessor(new SagaData()), Is.EqualTo("non-public"));
    }

    [Test]
    public void ThrowsForMissingProperty()
    {
        var exception = Assert.Throws<Exception>(() => typeof(SagaData).GetPropertyAccessor<IContainSagaData>("Missing"));

        Assert.That(exception.Message, Is.EqualTo(
            $"Expected '{typeof(SagaData).FullName}' to contain a gettable property named 'Missing'. In a trimmed or Native AOT application the transitional correlation property must be public."));
    }

    class SagaData : ContainSagaData
    {
        public string PublicProperty { get; set; }

        internal string NonPublicProperty { get; set; } = "non-public";
    }
}
