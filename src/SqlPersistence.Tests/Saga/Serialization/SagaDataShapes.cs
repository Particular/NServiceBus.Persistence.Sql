using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NServiceBus;

// Saga data shapes whose loss with System.Text.Json matters most; shared by the serializer, validator and rollback tests.
public enum ShapeStatus
{
    None = 0,
    Started = 1,
    Done = 5
}

public class RepresentativeSagaData : ContainSagaData
{
    public string Text { get; set; }
    public int Number { get; set; }
    public long BigNumber { get; set; }
    public bool Flag { get; set; }
    public ShapeStatus Status { get; set; }
    [Newtonsoft.Json.JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))]
    public ShapeStatus StatusWithNewtonsoftStringEnumConverter { get; set; }
    public Guid Reference { get; set; }
    public DateTime At { get; set; }
    public DateTimeOffset AtOffset { get; set; }
    public TimeOnly Time { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public double Ratio { get; set; }
    public double NotANumber { get; set; }
    public double PositiveInfinity { get; set; }
    public float NegativeInfinity { get; set; }
    public byte[] Bytes { get; set; }
    public ReadOnlyMemory<byte> Memory { get; set; }
    public ShapeLine Nested { get; set; }
    public List<ShapeLine> Lines { get; set; }
    public List<string> GetOnlyList { get; } = [];
    public Dictionary<string, int> Counts { get; set; }
    public Dictionary<int, string> NamesById { get; set; }
    public ShapeLine GetOnlyNested { get; } = new();
    public string PublicField;
}

public class ShapeLine
{
    public string Product { get; set; }
    public int Quantity { get; set; }
}

public class InitializerSagaData : ContainSagaData
{
    public int Retries { get; set; } = 3;
}

public class InitOnlySagaData : ContainSagaData
{
    public string Name { get; init; }
    public List<int> Values { get; init; }
}

public record RecordSagaData(string Name, List<int> Items) : IContainSagaData
{
    public Guid Id { get; set; }
    public string Originator { get; set; }
    public string OriginalMessageId { get; set; }
    public List<int> GetOnlyList { get; } = [];
}

public class CtorBoundSagaData : ContainSagaData
{
    public CtorBoundSagaData(string name) => Name = name;

    public string Name { get; }
    public List<int> GetOnlyList { get; } = [];
}

public class CollectionWithInitialItemsSagaData : ContainSagaData
{
    public List<string> Tags { get; } = ["initial"];
}

public class ReadOnlyShapesSagaData : ContainSagaData
{
    public int[] GetOnlyArray { get; } = new int[1];
    public IReadOnlyList<int> GetOnlyReadOnlyList => readOnlyListItems;
    public IEnumerable<int> GetOnlyEnumerable => enumerableItems;
    public IReadOnlyDictionary<string, int> GetOnlyReadOnlyDictionary { get; } = new Dictionary<string, int>();
    public ShapeStruct GetOnlyStruct { get; }

    readonly List<int> readOnlyListItems = [];
    readonly List<int> enumerableItems = [];
}

public class PopulatedShapesSagaData : ContainSagaData
{
    public List<int> GetOnlyList { get; } = [];
    public IList<int> GetOnlyIList { get; } = [];
    public HashSet<int> GetOnlyHashSet { get; } = [];
    public Dictionary<string, int> GetOnlyDictionary { get; } = [];
    public ShapeLine GetOnlyNested { get; } = new();
    public readonly List<int> ReadOnlyField = [];
    public int Computed => 42;
}

public struct ShapeStruct
{
    public int Value { get; set; }
}

public abstract class ShapeBase
{
    public int Size { get; set; }
}

public class ShapeCircle : ShapeBase
{
    public int Radius { get; set; }
}

public interface IShapeContract
{
    int Size { get; set; }
}

public class ShapeSquare : IShapeContract
{
    public int Size { get; set; }
}

public class AbstractMemberSagaData : ContainSagaData
{
    public ShapeBase Shape { get; set; }
}

public class InterfaceMemberSagaData : ContainSagaData
{
    public IShapeContract Shape { get; set; }
}

public class AbstractElementSagaData : ContainSagaData
{
    public List<ShapeBase> Shapes { get; set; }
    public Dictionary<string, List<IShapeContract>> ShapesByName { get; set; }
}

[JsonPolymorphic]
[JsonDerivedType(typeof(PolymorphicCircle), "circle")]
[JsonDerivedType(typeof(PolymorphicSquare), "square")]
public abstract class PolymorphicShape
{
    public int Size { get; set; }
}

public class PolymorphicCircle : PolymorphicShape
{
    public int Radius { get; set; }
}

public class PolymorphicSquare : PolymorphicShape
{
    public int[] GetOnlyCorners { get; } = new int[4];
}

public class PolymorphicMemberSagaData : ContainSagaData
{
    public PolymorphicShape Shape { get; set; }
    public List<PolymorphicShape> Shapes { get; set; }
}

public class ObjectMemberSagaData : ContainSagaData
{
    public object Payload { get; set; }
}

public class ObjectValuesSagaData : ContainSagaData
{
    public Dictionary<string, object> Values { get; set; }
}

public class UnsupportedDictionaryKeysSagaData : ContainSagaData
{
    public Dictionary<ShapeKey, int> ByKey { get; set; }
    public Dictionary<ShapeStruct, int> ByStruct { get; set; }
    public Dictionary<ImmutableArray<int>, int> ByArray { get; set; }
    public Dictionary<int?, int> ByNullable { get; set; }
#pragma warning disable PS0025
    public Dictionary<object, int> ByObject { get; set; }
#pragma warning restore PS0025
    public List<Dictionary<ShapeKey, int>> NestedByKey { get; set; }
}

public record ShapeKey(string Name);

public class SupportedDictionaryKeysSagaData : ContainSagaData
{
    public Dictionary<Guid, int> ByGuid { get; set; }
    public Dictionary<ShapeStatus, int> ByStatus { get; set; }
    public Dictionary<DateOnly, int> ByDate { get; set; }
    public Dictionary<decimal, int> ByAmount { get; set; }
    public Dictionary<Uri, int> ByUri { get; set; }
    public IReadOnlyDictionary<string, Dictionary<long, string>> Nested { get; set; }
}

public class NonPublicSetterSagaData : ContainSagaData
{
    public int PrivateSet { get; private set; }
    public string ProtectedSet { get; protected set; }
    public ShapeStatus InternalSet { get; internal set; }
    public int PrivateInit { get; private init; }
    public int PublicInit { get; init; }
    public required int Required { get; set; }
    public int Computed => 42;
}

public class PublicSetterSagaData : ContainSagaData
{
    public string Name { get; set; }
}

public class NonPublicSetterCollectionSagaData : ContainSagaData
{
    public List<int> Items { get; private set; } = [];
}

public class IncludedNonPublicSetterSagaData : ContainSagaData
{
    [JsonInclude]
    public int IncludedPrivateSet { get; private set; }
}

public class IncludedInternalSetterSagaData : ContainSagaData
{
    [JsonInclude]
    public int IncludedInternalSet { get; internal set; }
}

public class ConstructorBoundNonPublicSetterSagaData : ContainSagaData
{
    public ConstructorBoundNonPublicSetterSagaData(int value) => Value = value;

    public int Value { get; private set; }
}

public class FloatingPointSagaData : ContainSagaData
{
    public double Ratio { get; set; }
    public float? Scale { get; set; }
    public Half Weight { get; set; }
    public List<double> Ratios { get; set; }
    public Dictionary<string, float> ScaleByName { get; set; }
    public List<float?> Scales { get; set; }
    public FloatingPointLine Line { get; set; }
    [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    public List<double> RatiosWithNamedLiterals { get; set; }
    public NamedLiteralsFloatingPointLine LineWithNamedLiterals { get; set; }
    public decimal Amount { get; set; }
    public int Count { get; set; }
}

public class FloatingPointLine
{
    public double Value { get; set; }
}

[JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
public class NamedLiteralsFloatingPointLine
{
    public double Value { get; set; }
    public List<double> Values { get; set; }
}

public class IgnoredMembersSagaData : ContainSagaData
{
    [JsonIgnore]
    public ShapeBase Abstract { get; set; }
    [JsonIgnore]
    public List<IShapeContract> AbstractElements { get; set; }
    [JsonIgnore]
    public Dictionary<ShapeKey, int> ByKey { get; set; }
#pragma warning disable PS0025
    [JsonIgnore]
    public object Payload { get; set; }
    [JsonIgnore]
    public Dictionary<string, object> Values { get; set; }
#pragma warning restore PS0025
    [JsonIgnore]
    public int PrivateSet { get; private set; }
    [JsonIgnore]
    public int[] GetOnly => [];
    [JsonIgnore]
    public double Ratio { get; set; }
    [JsonIgnore]
    public ReadOnlyShapesSagaData Nested { get; set; }
    [JsonIgnore]
    public TreeNode Tree { get; set; }
    public int Kept { get; set; }
}

public class ConditionallyIgnoredMembersSagaData : ContainSagaData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShapeBase Abstract { get; set; }
#pragma warning disable PS0025
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object Payload { get; set; }
#pragma warning restore PS0025
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PrivateSet { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Ratio { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public Dictionary<ShapeKey, int> ByKey { get; set; }
    public IShapeContract WriteOnly { set { } }
}

public class IgnoredWhenReadingSagaData : ContainSagaData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
    public string PublicSet { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
    public string PrivateSet { get; private set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
    public int[] GetOnly => [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
    public double Ratio { get; set; }
}

public class ConflictingNamesSagaData : ContainSagaData
{
    public int Total { get; set; }
    [JsonPropertyName("Total")]
    public int Sum { get; set; }
}

public class NestedConflictSagaData : ContainSagaData
{
    public ConflictingNames Nested { get; set; }
}

public class ConflictingNames
{
    public int Total { get; set; }
    [JsonPropertyName("Total")]
    public int Sum { get; set; }
}

public class TreeSagaData : ContainSagaData
{
    public TreeNode Root { get; set; }
    public NestedList Nesting { get; set; }
}

public class TreeNode
{
    public string Name { get; set; }
    public List<TreeNode> Children { get; set; }
    public TreeNode Parent { get; set; }
}

public class NestedList : List<NestedList>;

public class ConverterMemberSagaData : ContainSagaData
{
    [JsonConverter(typeof(ShapeBaseAsSizeConverter))]
    public ShapeBase Shape { get; set; }
    [JsonConverter(typeof(ShapeBaseAsSizeConverter))]
    public ShapeBase GetOnlyShape { get; } = new ShapeCircle();
}

public class ShapeBaseAsSizeConverter : JsonConverter<ShapeBase>
{
    public override ShapeBase Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) => new ShapeCircle { Size = reader.GetInt32() };

    public override void Write(System.Text.Json.Utf8JsonWriter writer, ShapeBase value, System.Text.Json.JsonSerializerOptions options) => writer.WriteNumberValue(value.Size);
}

public class ExplicitPopulateSagaData : ContainSagaData
{
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<int> GetOnlyList { get; } = [];
}

[JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
public class TypePopulateSagaData : ContainSagaData
{
    public List<int> GetOnlyList { get; } = [];
}

public class OutsideSubsetSagaData : ContainSagaData
{
    [JsonPropertyName("renamed_value")]
    public string Renamed { get; set; }
    [JsonInclude]
    internal string NonPublic { get; set; }
    public int Retries { get; set; } = 3;
}

[JsonSourceGenerationOptions(
    PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
    IncludeFields = true,
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    AllowOutOfOrderMetadataProperties = true)]
[JsonSerializable(typeof(RepresentativeSagaData))]
[JsonSerializable(typeof(RecordSagaData))]
[JsonSerializable(typeof(CtorBoundSagaData))]
[JsonSerializable(typeof(ReadOnlyShapesSagaData))]
[JsonSerializable(typeof(PopulatedShapesSagaData))]
[JsonSerializable(typeof(AbstractMemberSagaData))]
[JsonSerializable(typeof(PolymorphicMemberSagaData))]
[JsonSerializable(typeof(ObjectMemberSagaData))]
[JsonSerializable(typeof(ObjectValuesSagaData))]
[JsonSerializable(typeof(TreeSagaData))]
[JsonSerializable(typeof(UnsupportedDictionaryKeysSagaData))]
[JsonSerializable(typeof(SupportedDictionaryKeysSagaData))]
[JsonSerializable(typeof(NonPublicSetterSagaData))]
[JsonSerializable(typeof(FloatingPointSagaData))]
[JsonSerializable(typeof(ConstructorBoundNonPublicSetterSagaData))]
[JsonSerializable(typeof(IncludedInternalSetterSagaData))]
[JsonSerializable(typeof(IgnoredMembersSagaData))]
[JsonSerializable(typeof(ConditionallyIgnoredMembersSagaData))]
[JsonSerializable(typeof(IgnoredWhenReadingSagaData))]
partial class SagaDataShapesJsonContext : JsonSerializerContext;
