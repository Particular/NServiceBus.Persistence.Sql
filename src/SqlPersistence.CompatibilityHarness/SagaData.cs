namespace SqlPersistence.CompatibilityHarness;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using NServiceBus;

public abstract class CompatSagaData : ContainSagaData
{
    public Guid CorrelationId { get; set; }

    public List<string> Visits { get; set; } = [];

    // Newtonsoft.Json reads an object member as Int64, System.Text.Json as JsonElement, so the loaded type shows which serializer read the row.
    public object Probe { get; set; }

    // Newtonsoft.Json writes 1.0 and System.Text.Json writes 1, so the stored text shows which serializer wrote the row.
    public double FormatProbe { get; set; } = 1.0;

    public abstract void Populate();

    public abstract Dictionary<string, string> Describe();

    protected static string Format(object value) => value switch
    {
        null => "<null>",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}

public enum Color
{
    Red = 1,
    Green = 2,
    Blue = 4
}

public class Address
{
    public string Street { get; set; }
    public int Zip { get; set; }
}

public class SubsetSagaData : CompatSagaData
{
    public string Text { get; set; }
    public int Int32 { get; set; }
    public long Int64 { get; set; }
    public bool Bool { get; set; }
    public Guid GuidValue { get; set; }
    public DateTime DateTimeUtc { get; set; }
    public DateTime DateTimeUnspecified { get; set; }
    public DateTimeOffset DateTimeOffset { get; set; }
    public decimal Decimal { get; set; }
    public double Double { get; set; }
    public double DoubleNaN { get; set; }
    public double DoublePositiveInfinity { get; set; }
    public float Single { get; set; }
    public float SingleNegativeInfinity { get; set; }
    public Color Color { get; set; }
    public byte[] Bytes { get; set; }
    public ReadOnlyMemory<byte> Memory { get; set; }
    public Dictionary<string, int> ByName { get; set; }
    public Dictionary<int, string> ByNumber { get; set; }
    public Address Address { get; set; }
    public List<Address> Addresses { get; set; }
    public List<int> Numbers { get; set; }
    public List<string> GetOnlyTags { get; } = [];
    public int? NullableWithValue { get; set; }
    public int? NullableWithoutValue { get; set; }
    public string NullString { get; set; }
    public string PublicField;

    public override void Populate()
    {
        Probe = 1;
        Text = "plain ü 日本 😀 <tag> & 'single' \"double\"";
        Int32 = 42;
        Int64 = 9007199254740993;
        Bool = true;
        GuidValue = new Guid("6a1c8f2e-3b4d-4e5f-8a9b-0c1d2e3f4a5b");
        DateTimeUtc = new DateTime(2024, 2, 29, 13, 14, 15, 123, DateTimeKind.Utc).AddTicks(4567);
        DateTimeUnspecified = new DateTime(2024, 2, 29, 13, 14, 15, 123, DateTimeKind.Unspecified);
        DateTimeOffset = new DateTimeOffset(2024, 2, 29, 13, 14, 15, 123, TimeSpan.FromHours(2));
        Decimal = 12345.6789m;
        Double = 0.1;
        DoubleNaN = double.NaN;
        DoublePositiveInfinity = double.PositiveInfinity;
        Single = 1.5f;
        SingleNegativeInfinity = float.NegativeInfinity;
        Color = Color.Blue;
        Bytes = [0, 1, 2, 255];
        Memory = new byte[] { 9, 8, 7 };
        ByName = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2 };
        ByNumber = new Dictionary<int, string> { [1] = "one", [2] = "two" };
        Address = new Address { Street = "Main", Zip = 8000 };
        Addresses = [new Address { Street = "First", Zip = 1 }, new Address { Street = "Second", Zip = 2 }];
        Numbers = [3, 1, 2];
        GetOnlyTags.Add("alpha");
        GetOnlyTags.Add("beta");
        NullableWithValue = 7;
        NullableWithoutValue = null;
        NullString = null;
        PublicField = "field";
    }

    public override Dictionary<string, string> Describe() => new()
    {
        [nameof(Text)] = Format(Text),
        [nameof(Int32)] = Format(Int32),
        [nameof(Int64)] = Format(Int64),
        [nameof(Bool)] = Format(Bool),
        [nameof(GuidValue)] = Format(GuidValue),
        [nameof(DateTimeUtc)] = DateTimeUtc.ToString("O", CultureInfo.InvariantCulture) + " " + DateTimeUtc.Kind,
        [nameof(DateTimeUnspecified)] = DateTimeUnspecified.ToString("O", CultureInfo.InvariantCulture) + " " + DateTimeUnspecified.Kind,
        [nameof(DateTimeOffset)] = DateTimeOffset.ToString("O", CultureInfo.InvariantCulture),
        [nameof(Decimal)] = Format(Decimal),
        [nameof(Double)] = Double.ToString("R", CultureInfo.InvariantCulture),
        [nameof(DoubleNaN)] = DoubleNaN.ToString("R", CultureInfo.InvariantCulture),
        [nameof(DoublePositiveInfinity)] = DoublePositiveInfinity.ToString("R", CultureInfo.InvariantCulture),
        [nameof(Single)] = Single.ToString("R", CultureInfo.InvariantCulture),
        [nameof(SingleNegativeInfinity)] = SingleNegativeInfinity.ToString("R", CultureInfo.InvariantCulture),
        [nameof(Color)] = Format(Color),
        [nameof(Bytes)] = Bytes is null ? "<null>" : Convert.ToBase64String(Bytes),
        [nameof(Memory)] = Convert.ToBase64String(Memory.Span),
        [nameof(ByName)] = ByName is null ? "<null>" : string.Join(",", ByName.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}")),
        [nameof(ByNumber)] = ByNumber is null ? "<null>" : string.Join(",", ByNumber.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")),
        [nameof(Address)] = Address is null ? "<null>" : $"{Address.Street}|{Address.Zip}",
        [nameof(Addresses)] = Addresses is null ? "<null>" : string.Join(",", Addresses.Select(address => $"{address.Street}|{address.Zip}")),
        [nameof(Numbers)] = Numbers is null ? "<null>" : string.Join(",", Numbers),
        [nameof(GetOnlyTags)] = string.Join(",", GetOnlyTags),
        [nameof(NullableWithValue)] = Format(NullableWithValue),
        [nameof(NullableWithoutValue)] = Format(NullableWithoutValue),
        [nameof(NullString)] = Format(NullString),
        [nameof(PublicField)] = Format(PublicField)
    };
}

public class HighPrecisionDecimalSagaData : CompatSagaData
{
    public decimal Value { get; set; }

    public override void Populate()
    {
        Probe = 1;
        Value = 12345678901234567890.123456789m;
    }

    public override Dictionary<string, string> Describe() => new() { [nameof(Value)] = Format(Value) };
}

public class RenamedPropertySagaData : CompatSagaData
{
    [JsonPropertyName("renamed_value")]
    public string Value { get; set; }

    public override void Populate()
    {
        Probe = 1;
        Value = "renamed";
    }

    public override Dictionary<string, string> Describe() => new() { [nameof(Value)] = Format(Value) };
}

public class NonPublicMemberSagaData : CompatSagaData
{
    [JsonInclude]
    internal string Hidden { get; set; }

    public override void Populate()
    {
        Probe = 1;
        Hidden = "hidden";
    }

    public override Dictionary<string, string> Describe() => new() { [nameof(Hidden)] = Format(Hidden) };
}

public class InitializerSagaData : CompatSagaData
{
    public int WithInitializer { get; set; } = 5;
    public string WithStringInitializer { get; set; } = "initial";

    public override void Populate()
    {
        Probe = 1;
        WithInitializer = 0;
        WithStringInitializer = null;
    }

    public override Dictionary<string, string> Describe() => new()
    {
        [nameof(WithInitializer)] = Format(WithInitializer),
        [nameof(WithStringInitializer)] = Format(WithStringInitializer)
    };
}

public class NamingPolicySagaData : CompatSagaData
{
    public string MultiWordValue { get; set; }
    public int AnotherNumber { get; set; }

    public override void Populate()
    {
        Probe = 1;
        MultiWordValue = "words";
        AnotherNumber = 17;
    }

    public override Dictionary<string, string> Describe() => new()
    {
        [nameof(MultiWordValue)] = Format(MultiWordValue),
        [nameof(AnotherNumber)] = Format(AnotherNumber)
    };
}

[JsonPolymorphic]
[JsonDerivedType(typeof(Circle), "circle")]
public abstract class Shape
{
    public string Name { get; set; }
}

public class Circle : Shape
{
    public double Radius { get; set; }
}

public class StjDiscriminatorSagaData : CompatSagaData
{
    public Shape Shape { get; set; }

    public override void Populate()
    {
        Probe = 1;
        Shape = new Circle { Name = "round", Radius = 2.5 };
    }

    public override Dictionary<string, string> Describe() => new()
    {
        [nameof(Shape)] = Shape switch
        {
            null => "<null>",
            Circle circle => $"{nameof(Circle)}|{circle.Name}|{Format(circle.Radius)}",
            _ => Shape.GetType().Name
        }
    };
}

[JsonPolymorphic]
[JsonDerivedType(typeof(Dog), "SqlPersistence.CompatibilityHarness.Dog, SqlPersistence.CompatibilityHarness")]
public abstract class Animal
{
    public string Name { get; set; }
}

public class Dog : Animal
{
    public Color Collar { get; set; }
}

public class NewtonsoftDiscriminatorSagaData : CompatSagaData
{
    public Animal Animal { get; set; }
    public Color Color { get; set; }

    public override void Populate()
    {
        Probe = 1;
        Animal = new Dog { Name = "rex", Collar = Color.Green };
        Color = Color.Red;
    }

    public override Dictionary<string, string> Describe() => new()
    {
        [nameof(Animal)] = Animal switch
        {
            null => "<null>",
            Dog dog => $"{nameof(Dog)}|{dog.Name}|{dog.Collar}",
            _ => Animal.GetType().Name
        },
        [nameof(Color)] = Format(Color)
    };
}
