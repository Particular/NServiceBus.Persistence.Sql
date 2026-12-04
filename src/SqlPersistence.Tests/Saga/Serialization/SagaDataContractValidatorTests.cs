using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using NUnit.Framework;

[TestFixture]
public class SagaDataContractValidatorTests
{
    public enum Resolver
    {
        Reflection,
        SourceGenerated
    }

    static readonly JsonSerializerOptions ReflectionOptions = SagaJsonOptions.CreateDefault();

    static readonly JsonSerializerOptions SourceGeneratedOptions =
        SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions) { TypeInfoResolver = SagaDataShapesJsonContext.Default });

    static SagaDataContractValidationResult Validate<TSagaData>(Resolver resolver = Resolver.Reflection) =>
        Validate<TSagaData>(resolver == Resolver.Reflection ? ReflectionOptions : SourceGeneratedOptions, resolver == Resolver.SourceGenerated);

    static SagaDataContractValidationResult Validate<TSagaData>(JsonSerializerOptions options, bool typeInfoResolverSupplied = false) =>
        SagaDataContractValidator.Validate(typeof(ShapeSaga), typeof(TSagaData), options, typeInfoResolverSupplied);

    static string W1(string declaringType, string member) =>
        $"Member '{declaringType}.{member}' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' has no setter and is not populated when the saga is loaded, so its value is stored but not read back. Add a setter, use JsonObjectCreationHandling.Populate on a type with a parameterless constructor, or mark the member [JsonIgnore].";

    static string NonPublicSetter(string declaringType, string member) =>
        $"Member '{declaringType}.{member}' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' has a non-public setter, which System.Text.Json does not use, so its value is stored but not read back. Make the setter public, mark the member [JsonInclude], or mark the member [JsonIgnore]. With a source-generated JsonSerializerContext, [JsonInclude] fails unless the context can access the setter, for example an internal setter in the assembly of the context.";

    [Test]
    public void RepresentativeSagaDataHasNoErrorsOrWarnings([Values] Resolver resolver)
    {
        var result = Validate<RepresentativeSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    [Test]
    public void ReadOnlyMembersThatArePopulatedHaveNoWarnings([Values] Resolver resolver)
    {
        var result = Validate<PopulatedShapesSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    [Test]
    public void ReadOnlyMembersThatCannotBePopulatedWarn([Values] Resolver resolver)
    {
        var result = Validate<ReadOnlyShapesSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EquivalentTo(new[]
            {
                W1("ReadOnlyShapesSagaData", "GetOnlyArray"),
                W1("ReadOnlyShapesSagaData", "GetOnlyReadOnlyList"),
                W1("ReadOnlyShapesSagaData", "GetOnlyEnumerable"),
                W1("ReadOnlyShapesSagaData", "GetOnlyReadOnlyDictionary"),
                W1("ReadOnlyShapesSagaData", "GetOnlyStruct")
            }));
        }
    }

    [Test]
    public void MembersWithANonPublicSetterWarn([Values] Resolver resolver)
    {
        var result = Validate<NonPublicSetterSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EquivalentTo(new[]
            {
                NonPublicSetter("NonPublicSetterSagaData", "PrivateSet"),
                NonPublicSetter("NonPublicSetterSagaData", "ProtectedSet"),
                NonPublicSetter("NonPublicSetterSagaData", "InternalSet"),
                NonPublicSetter("NonPublicSetterSagaData", "PrivateInit")
            }));
        }
    }

    [Test]
    public void CollectionWithANonPublicSetterWarnsWhenNotPopulated()
    {
        var replaceOptions = SagaJsonOptions.Create(new JsonSerializerOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Validate<NonPublicSetterCollectionSagaData>(replaceOptions).Warnings, Is.EqualTo(new[]
            {
                NonPublicSetter("NonPublicSetterCollectionSagaData", "Items")
            }));
            Assert.That(Validate<NonPublicSetterCollectionSagaData>().Warnings, Is.Empty);
        }
    }

    [Test]
    public void MemberWithAPublicSetterThatTheContractDoesNotUseHasNoNonPublicSetterWarning()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RemoveSetterOfName } }
        });

        var result = Validate<PublicSetterSagaData>(options);

        Assert.That(result.Warnings, Is.Empty);

        static void RemoveSetterOfName(JsonTypeInfo typeInfo)
        {
            foreach (var property in typeInfo.Properties.Where(p => p.Name == nameof(PublicSetterSagaData.Name)))
            {
                property.Set = null;
            }
        }
    }

    [Test]
    public void IncludedMemberWithANonPublicSetterHasNoWarnings()
    {
        var result = Validate<IncludedNonPublicSetterSagaData>();

        Assert.That(result.Warnings, Is.Empty);
    }

    [Test]
    public void IncludedMemberWithAPrivateSetterIsReadBackWithReflection()
    {
        var typeInfo = (JsonTypeInfo<IncludedNonPublicSetterSagaData>)ReflectionOptions.GetTypeInfo(typeof(IncludedNonPublicSetterSagaData));

        var readBack = JsonSerializer.Deserialize("""{"IncludedPrivateSet":5}""", typeInfo);

        Assert.That(readBack.IncludedPrivateSet, Is.EqualTo(5));
    }

    [Test]
    public void IncludedMemberWithAnInternalSetterIsReadBackWithTheSourceGeneratedContext()
    {
        var typeInfo = (JsonTypeInfo<IncludedInternalSetterSagaData>)SourceGeneratedOptions.GetTypeInfo(typeof(IncludedInternalSetterSagaData));

        var readBack = JsonSerializer.Deserialize("""{"IncludedInternalSet":5}""", typeInfo);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(readBack.IncludedInternalSet, Is.EqualTo(5));
            Assert.That(Validate<IncludedInternalSetterSagaData>(Resolver.SourceGenerated).Warnings, Is.Empty);
        }
    }

    [Test]
    public void ConstructorBoundMemberWithANonPublicSetterHasNoWarnings([Values] Resolver resolver)
    {
        var result = Validate<ConstructorBoundNonPublicSetterSagaData>(resolver);

        Assert.That(result.Warnings, Is.Empty);
    }

    [Test]
    public void ReadOnlyCollectionOfRecordWarns([Values] Resolver resolver)
    {
        var result = Validate<RecordSagaData>(resolver);

        Assert.That(result.Warnings, Is.EqualTo(new[] { W1("RecordSagaData", "GetOnlyList") }));
    }

    [Test]
    public void ReadOnlyCollectionOfConstructorBoundTypeWarns([Values] Resolver resolver)
    {
        var result = Validate<CtorBoundSagaData>(resolver);

        Assert.That(result.Warnings, Is.EqualTo(new[] { W1("CtorBoundSagaData", "GetOnlyList") }));
    }

    [Test]
    public void ReadOnlyMembersWarnWhenOptionsReplaceInsteadOfPopulate()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { IncludeFields = true });

        var result = Validate<PopulatedShapesSagaData>(options);

        Assert.That(result.Warnings, Is.EquivalentTo(new[]
        {
            W1("PopulatedShapesSagaData", "GetOnlyList"),
            W1("PopulatedShapesSagaData", "GetOnlyIList"),
            W1("PopulatedShapesSagaData", "GetOnlyHashSet"),
            W1("PopulatedShapesSagaData", "GetOnlyDictionary"),
            W1("PopulatedShapesSagaData", "GetOnlyNested"),
            W1("PopulatedShapesSagaData", "ReadOnlyField")
        }));
    }

    [Test]
    public void PopulateOnTheMemberOrTheTypeOverridesTheOptions()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Validate<ExplicitPopulateSagaData>(options).Warnings, Is.Empty);
            Assert.That(Validate<TypePopulateSagaData>(options).Warnings, Is.Empty);
        }
    }

    [Test]
    public void WarningNamesTheMemberNotTheJsonPropertyName()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        var result = Validate<CtorBoundSagaData>(options);

        Assert.That(result.Warnings, Is.EqualTo(new[] { W1("CtorBoundSagaData", "GetOnlyList") }));
    }

    [Test]
    public void AbstractMemberWithoutPolymorphismIsAnError([Values] Resolver resolver)
    {
        var result = Validate<AbstractMemberSagaData>(resolver);

        Assert.That(result.Errors.Select(e => e.Message), Is.EqualTo(new[]
        {
            "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'AbstractMemberSagaData.Shape' has the abstract type or interface 'ShapeBase' without polymorphism metadata. System.Text.Json would store only the members of 'ShapeBase' and could not read the saga back. Annotate 'ShapeBase' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."
        }));
    }

    [Test]
    public void InterfaceMemberWithoutPolymorphismIsAnError()
    {
        var result = Validate<InterfaceMemberSagaData>();

        Assert.That(result.Errors.Select(e => e.Message), Is.EqualTo(new[]
        {
            "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'InterfaceMemberSagaData.Shape' has the abstract type or interface 'IShapeContract' without polymorphism metadata. System.Text.Json would store only the members of 'IShapeContract' and could not read the saga back. Annotate 'IShapeContract' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."
        }));
    }

    [Test]
    public void AbstractElementsWithoutPolymorphismAreErrorsOfTheMemberThatHoldsThem()
    {
        var result = Validate<AbstractElementSagaData>();

        Assert.That(result.Errors.Select(e => e.Message), Is.EquivalentTo(new[]
        {
            "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'AbstractElementSagaData.Shapes' contains elements of the abstract type or interface 'ShapeBase' without polymorphism metadata. System.Text.Json would store only the members of 'ShapeBase' and could not read the saga back. Annotate 'ShapeBase' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json.",
            "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'AbstractElementSagaData.ShapesByName' contains elements of the abstract type or interface 'IShapeContract' without polymorphism metadata. System.Text.Json would store only the members of 'IShapeContract' and could not read the saga back. Annotate 'IShapeContract' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."
        }));
    }

    [Test]
    public void PolymorphicMembersAreValidAndTheirDerivedTypesAreChecked([Values] Resolver resolver)
    {
        var result = Validate<PolymorphicMemberSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EqualTo(new[] { W1("PolymorphicSquare", "GetOnlyCorners") }));
        }
    }

    [Test]
    public void ObjectMemberWarns([Values] Resolver resolver)
    {
        var result = Validate<ObjectMemberSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EqualTo(new[]
            {
                "Member 'ObjectMemberSagaData.Payload' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' has the type object. System.Text.Json reads its value back as a JsonElement, not as the original type."
            }));
        }
    }

    [Test]
    public void ObjectValuesWarn([Values] Resolver resolver)
    {
        var result = Validate<ObjectValuesSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EqualTo(new[]
            {
                "Member 'ObjectValuesSagaData.Values' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' contains values of the type object. System.Text.Json reads them back as JsonElement values, not as the original types."
            }));
        }
    }

    [Test]
    public void UnsupportedDictionaryKeysAreErrorsOfTheMemberThatHoldsThem([Values] Resolver resolver)
    {
        var result = Validate<UnsupportedDictionaryKeysSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors.Select(e => e.Message), Is.EquivalentTo(new[]
            {
                UnsupportedKey("ByKey", typeof(ShapeKey)),
                UnsupportedKey("ByStruct", typeof(ShapeStruct)),
                UnsupportedKey("ByArray", typeof(ImmutableArray<int>)),
                UnsupportedKey("ByNullable", typeof(int?)),
                UnsupportedKey("ByObject", typeof(object)),
                UnsupportedKey("NestedByKey", typeof(ShapeKey))
            }));
            Assert.That(result.Warnings, Is.Empty);
        }

        static string UnsupportedKey(string member, Type keyType) =>
            $"Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'UnsupportedDictionaryKeysSagaData.{member}' contains a dictionary with keys of the type '{keyType.FullName}', which System.Text.Json does not support as dictionary keys. Use a key type that System.Text.Json supports, such as string, a number, Guid, or an enum, or store this saga with Newtonsoft.Json.";
    }

    static IEnumerable<TestCaseData> UnsupportedDictionaryKeyValues()
    {
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { ByKey = new() { [new ShapeKey("key")] = 1 } }).SetArgDisplayNames("ByKey");
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { ByStruct = new() { [new ShapeStruct()] = 1 } }).SetArgDisplayNames("ByStruct");
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { ByArray = new() { [ImmutableArray.Create(1)] = 1 } }).SetArgDisplayNames("ByArray");
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { ByNullable = new() { [1] = 1 } }).SetArgDisplayNames("ByNullable");
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { ByObject = new() { ["key"] = 1 } }).SetArgDisplayNames("ByObject");
        yield return new TestCaseData(new UnsupportedDictionaryKeysSagaData { NestedByKey = [new() { [new ShapeKey("key")] = 1 }] }).SetArgDisplayNames("NestedByKey");
    }

    [TestCaseSource(nameof(UnsupportedDictionaryKeyValues))]
    public void UnsupportedDictionaryKeysFailToRoundTrip(UnsupportedDictionaryKeysSagaData sagaData)
    {
        var typeInfo = (JsonTypeInfo<UnsupportedDictionaryKeysSagaData>)SourceGeneratedOptions.GetTypeInfo(typeof(UnsupportedDictionaryKeysSagaData));

        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize(JsonSerializer.Serialize(sagaData, typeInfo), typeInfo));
    }

    [Test]
    public void SupportedDictionaryKeysHaveNoErrors([Values] Resolver resolver)
    {
        var result = Validate<SupportedDictionaryKeysSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    static JsonSerializerOptions StrictNumberOptions(Resolver resolver) =>
        SagaJsonOptions.Create(resolver == Resolver.Reflection ? new JsonSerializerOptions() : new JsonSerializerOptions { TypeInfoResolver = SagaDataShapesJsonContext.Default });

    [Test]
    public void FloatingPointMembersWarnWhenTheNumberHandlingDoesNotAllowNamedLiterals([Values] Resolver resolver)
    {
        var result = Validate<FloatingPointSagaData>(StrictNumberOptions(resolver), resolver == Resolver.SourceGenerated);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.EquivalentTo(new[]
            {
                FloatingPoint("FloatingPointSagaData.Ratio"),
                FloatingPoint("FloatingPointSagaData.Scale"),
                FloatingPoint("FloatingPointSagaData.Weight"),
                FloatingPoint("FloatingPointSagaData.Ratios"),
                FloatingPoint("FloatingPointSagaData.ScaleByName"),
                FloatingPoint("FloatingPointSagaData.Scales"),
                FloatingPoint("FloatingPointLine.Value")
            }));
        }

        static string FloatingPoint(string member) =>
            $"Member '{member}' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' holds floating-point numbers, but its System.Text.Json number handling does not include AllowNamedFloatingPointLiterals, so the saga cannot be saved or loaded while a value is NaN or infinity. Add JsonNumberHandling.AllowNamedFloatingPointLiterals to the NumberHandling of the options passed to SagaSettings().SystemTextJsonOptions(...), or mark the member [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)].";
    }

    [Test]
    public void FloatingPointMembersHaveNoWarningsWithTheDefaultOptions([Values] Resolver resolver)
    {
        var result = Validate<FloatingPointSagaData>(resolver);

        Assert.That(result.Warnings, Is.Empty);
    }

    static IEnumerable<TestCaseData> FloatingPointValuesThatFailWithStrictNumberHandling()
    {
        yield return new TestCaseData(new FloatingPointSagaData { Ratio = double.NaN }).SetArgDisplayNames("Ratio");
        yield return new TestCaseData(new FloatingPointSagaData { Scale = float.PositiveInfinity }).SetArgDisplayNames("Scale");
        yield return new TestCaseData(new FloatingPointSagaData { Weight = Half.NaN }).SetArgDisplayNames("Weight");
        yield return new TestCaseData(new FloatingPointSagaData { Ratios = [double.NegativeInfinity] }).SetArgDisplayNames("Ratios");
        yield return new TestCaseData(new FloatingPointSagaData { ScaleByName = new() { ["a"] = float.NaN } }).SetArgDisplayNames("ScaleByName");
        yield return new TestCaseData(new FloatingPointSagaData { Scales = [float.NaN] }).SetArgDisplayNames("Scales");
        yield return new TestCaseData(new FloatingPointSagaData { Line = new FloatingPointLine { Value = double.NaN } }).SetArgDisplayNames("Line");
    }

    [TestCaseSource(nameof(FloatingPointValuesThatFailWithStrictNumberHandling))]
    public void FloatingPointValuesThatWarnFailToRoundTrip(FloatingPointSagaData sagaData)
    {
        foreach (var resolver in new[] { Resolver.Reflection, Resolver.SourceGenerated })
        {
            var typeInfo = (JsonTypeInfo<FloatingPointSagaData>)StrictNumberOptions(resolver).GetTypeInfo(typeof(FloatingPointSagaData));

            Assert.That(() => JsonSerializer.Deserialize(JsonSerializer.Serialize(sagaData, typeInfo), typeInfo), Throws.Exception, resolver.ToString());
        }
    }

    [Test]
    public void FloatingPointValuesThatDoNotWarnRoundTrip([Values] Resolver resolver)
    {
        var typeInfo = (JsonTypeInfo<FloatingPointSagaData>)StrictNumberOptions(resolver).GetTypeInfo(typeof(FloatingPointSagaData));
        var sagaData = new FloatingPointSagaData
        {
            RatiosWithNamedLiterals = [double.NaN],
            LineWithNamedLiterals = new NamedLiteralsFloatingPointLine { Value = double.PositiveInfinity, Values = [double.NaN] }
        };

        var readBack = JsonSerializer.Deserialize(JsonSerializer.Serialize(sagaData, typeInfo), typeInfo);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(readBack.RatiosWithNamedLiterals, Is.EqualTo(new[] { double.NaN }));
            Assert.That(readBack.LineWithNamedLiterals.Value, Is.EqualTo(double.PositiveInfinity));
            Assert.That(readBack.LineWithNamedLiterals.Values, Is.EqualTo(new[] { double.NaN }));
        }
    }

    [Test]
    public void MembersWithAConverterAreNotChecked()
    {
        var result = Validate<ConverterMemberSagaData>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    [Test]
    public void IgnoredMembersAreNotChecked([Values] Resolver resolver)
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var options in new[] { StrictNumberOptions(resolver), resolver == Resolver.Reflection ? ReflectionOptions : SourceGeneratedOptions })
            {
                var result = Validate<IgnoredMembersSagaData>(options, resolver == Resolver.SourceGenerated);

                Assert.That(result.Errors, Is.Empty);
                Assert.That(result.Warnings, Is.Empty);
            }
        }
    }

    [Test]
    public void IgnoredMemberOfATypeMissingFromTheSuppliedResolverIsNotChecked()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions)
        {
            TypeInfoResolver = new ResolverWithout(typeof(TreeNode), new DefaultJsonTypeInfoResolver())
        });

        var result = Validate<IgnoredMembersSagaData>(options, typeInfoResolverSupplied: true);

        Assert.That(result.Errors, Is.Empty);
    }

    [Test]
    public void ConditionallyIgnoredAndWriteOnlyMembersAreChecked([Values] Resolver resolver)
    {
        var result = Validate<ConditionallyIgnoredMembersSagaData>(StrictNumberOptions(resolver), resolver == Resolver.SourceGenerated);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors.Select(e => e.Message), Is.EquivalentTo(new[]
            {
                "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'ConditionallyIgnoredMembersSagaData.Abstract' has the abstract type or interface 'ShapeBase' without polymorphism metadata. System.Text.Json would store only the members of 'ShapeBase' and could not read the saga back. Annotate 'ShapeBase' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json.",
                "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'ConditionallyIgnoredMembersSagaData.WriteOnly' has the abstract type or interface 'IShapeContract' without polymorphism metadata. System.Text.Json would store only the members of 'IShapeContract' and could not read the saga back. Annotate 'IShapeContract' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json.",
                "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but member 'ConditionallyIgnoredMembersSagaData.ByKey' contains a dictionary with keys of the type 'ShapeKey', which System.Text.Json does not support as dictionary keys. Use a key type that System.Text.Json supports, such as string, a number, Guid, or an enum, or store this saga with Newtonsoft.Json."
            }));
            Assert.That(result.Warnings, Is.EquivalentTo(new[]
            {
                "Member 'ConditionallyIgnoredMembersSagaData.Payload' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' has the type object. System.Text.Json reads its value back as a JsonElement, not as the original type.",
                NonPublicSetter("ConditionallyIgnoredMembersSagaData", "PrivateSet"),
                "Member 'ConditionallyIgnoredMembersSagaData.Ratio' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' holds floating-point numbers, but its System.Text.Json number handling does not include AllowNamedFloatingPointLiterals, so the saga cannot be saved or loaded while a value is NaN or infinity. Add JsonNumberHandling.AllowNamedFloatingPointLiterals to the NumberHandling of the options passed to SagaSettings().SystemTextJsonOptions(...), or mark the member [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]."
            }));
        }
    }

    [Test]
    public void MembersIgnoredWhenReadingAreNotReportedAsNotReadBack([Values] Resolver resolver)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Validate<IgnoredWhenReadingSagaData>(resolver).Warnings, Is.Empty);
            Assert.That(Validate<IgnoredWhenReadingSagaData>(StrictNumberOptions(resolver), resolver == Resolver.SourceGenerated).Warnings, Is.EqualTo(new[]
            {
                "Member 'IgnoredWhenReadingSagaData.Ratio' of the data of saga 'SagaDataContractValidatorTests+ShapeSaga' holds floating-point numbers, but its System.Text.Json number handling does not include AllowNamedFloatingPointLiterals, so the saga cannot be saved or loaded while a value is NaN or infinity. Add JsonNumberHandling.AllowNamedFloatingPointLiterals to the NumberHandling of the options passed to SagaSettings().SystemTextJsonOptions(...), or mark the member [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]."
            }));
        }
    }

    [Test]
    public void ConflictingNamesInTheSagaDataTypeAreAContractError()
    {
        var result = Validate<ConflictingNamesSagaData>();

        var error = result.Errors.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Message, Does.StartWith("Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but System.Text.Json cannot build a contract for 'ConflictingNamesSagaData': "));
            Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(error.Message, Does.EndWith(error.InnerException.Message));
        }
    }

    [Test]
    public void ConflictingNamesInANestedTypeAreAContractError()
    {
        var result = Validate<NestedConflictSagaData>();

        // System.Text.Json builds the contracts of member types together with the saga data type, so the error names the saga data type and the inner message names the member.
        var error = result.Errors.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Message, Does.StartWith("Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but System.Text.Json cannot build a contract for 'NestedConflictSagaData': "));
            Assert.That(error.Message, Does.Contain("'ConflictingNames.Total'"));
            Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
        }
    }

    [TestCase(typeof(PolymorphicMemberSagaData), typeof(PolymorphicShape))]
    [TestCase(typeof(PolymorphicMemberSagaData), typeof(PolymorphicSquare))]
    [TestCase(typeof(TreeSagaData), typeof(TreeNode))]
    [TestCase(typeof(TreeSagaData), typeof(List<TreeNode>))]
    public void TypeMissingFromTheSuppliedResolverIsAContractError(Type sagaDataType, Type missingType)
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions(ReflectionOptions)
        {
            TypeInfoResolver = new ResolverWithout(missingType, new DefaultJsonTypeInfoResolver())
        });

        var result = SagaDataContractValidator.Validate(typeof(ShapeSaga), sagaDataType, options, typeInfoResolverSupplied: true);

        var error = result.Errors.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Message, Does.StartWith("Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but System.Text.Json cannot build a contract for '"));
            Assert.That(error.InnerException, Is.TypeOf<NotSupportedException>());
            Assert.That(error.InnerException.Message, Does.Contain($"'{missingType}'"));
        }
    }

    [Test]
    public void SagaDataTypeMissingFromTheSuppliedResolverIsAnError()
    {
        var result = Validate<InitializerSagaData>(SourceGeneratedOptions, typeInfoResolverSupplied: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors.Select(e => e.Message), Is.EqualTo(new[]
            {
                "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type 'InitializerSagaData'. Add [JsonSerializable(typeof(InitializerSagaData))] to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."
            }));
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    [Test]
    public void SagaDataTypeWithoutTypeInformationBecauseReflectionIsDisabledIsAnError()
    {
        var options = SagaJsonOptions.Create(new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() });

        var result = Validate<InitializerSagaData>(options, typeInfoResolverSupplied: false);

        Assert.That(result.Errors.Select(e => e.Message), Is.EqualTo(new[]
        {
            "Saga 'SagaDataContractValidatorTests+ShapeSaga' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type 'InitializerSagaData'. Reflection-based serialization is disabled, which is the default for trimmed and Native AOT applications. Add [JsonSerializable(typeof(InitializerSagaData))] to a JsonSerializerContext and pass options that use it to SagaSettings().SystemTextJsonOptions(...)."
        }));
    }

    [Test]
    public void RecursiveTypesAreWalkedOnce([Values] Resolver resolver)
    {
        var result = Validate<TreeSagaData>(resolver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Warnings, Is.Empty);
        }
    }

    public class ShapeSaga;

    sealed class ResolverWithout(Type missingType, IJsonTypeInfoResolver inner) : IJsonTypeInfoResolver
    {
        public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options) => type == missingType ? null : inner.GetTypeInfo(type, options);
    }
}
