using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

sealed record SagaDataContractValidationResult(IReadOnlyList<Exception> Errors, IReadOnlyList<string> Warnings);

// Checks only JsonTypeInfo metadata, so it works with source-generated type information in trimmed and Native AOT applications.
static class SagaDataContractValidator
{
    public static SagaDataContractValidationResult Validate(Type sagaType, Type sagaDataType, JsonSerializerOptions options, bool typeInfoResolverSupplied)
    {
        var walker = new ContractWalker(sagaType, options);
        walker.Walk(sagaDataType, typeInfoResolverSupplied);
        return new SagaDataContractValidationResult(walker.Errors, walker.Warnings);
    }

    sealed class ContractWalker(Type sagaType, JsonSerializerOptions options)
    {
        readonly HashSet<Type> visited = [];
        readonly List<string> floatingPointMembers = [];

        public List<Exception> Errors { get; } = [];
        public List<string> Warnings { get; } = [];

        public void Walk(Type sagaDataType, bool typeInfoResolverSupplied)
        {
            JsonTypeInfo typeInfo;
            try
            {
                if (!options.TryGetTypeInfo(sagaDataType, out typeInfo))
                {
                    Errors.Add(new Exception(MissingTypeInfoMessage(sagaDataType, typeInfoResolverSupplied)));
                    return;
                }
            }
            catch (Exception exception)
            {
                AddContractError(sagaDataType, exception);
                return;
            }

            VisitType(typeInfo);

            if (floatingPointMembers.Count > 0)
            {
                Warnings.Add($"The data of saga '{sagaType.FullName}' has members that hold floating-point numbers, but their System.Text.Json number handling does not include AllowNamedFloatingPointLiterals: {string.Join(", ", floatingPointMembers)}. The saga cannot be saved or loaded while one of these values is NaN or infinity. Add JsonNumberHandling.AllowNamedFloatingPointLiterals to the NumberHandling of the options passed to SagaSettings().SystemTextJsonOptions(...), or mark these members [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)].");
            }
        }

        void VisitType(JsonTypeInfo typeInfo)
        {
            if (!visited.Add(typeInfo.Type))
            {
                return;
            }

            if (typeInfo.PolymorphismOptions != null)
            {
                foreach (var derivedType in typeInfo.PolymorphismOptions.DerivedTypes)
                {
                    if (TryGetTypeInfo(derivedType.DerivedType, out var derivedTypeInfo))
                    {
                        VisitType(derivedTypeInfo);
                    }
                }
            }

            if (typeInfo.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            foreach (var property in typeInfo.Properties)
            {
                VisitProperty(typeInfo, property);
            }
        }

        void VisitProperty(JsonTypeInfo declaringTypeInfo, JsonPropertyInfo property)
        {
            // System.Text.Json removes both accessors of a member marked [JsonIgnore], so it neither stores nor reads it.
            if (property.Get == null && property.Set == null)
            {
                return;
            }

            // A member with its own converter has a contract that the type information does not describe.
            if (property.CustomConverter != null || !TryGetTypeInfo(property.PropertyType, out var propertyTypeInfo))
            {
                return;
            }

            if (property.PropertyType == typeof(object))
            {
                Warnings.Add($"Member '{DeclaringTypeName(property)}.{MemberName(property)}' of the data of saga '{sagaType.FullName}' has the type object. System.Text.Json reads its value back as a JsonElement, not as the original type.");
            }

            if (IsAbstractWithoutPolymorphism(propertyTypeInfo))
            {
                Errors.Add(new Exception($"Saga '{sagaType.FullName}' stores new instances with System.Text.Json, but member '{DeclaringTypeName(property)}.{MemberName(property)}' has the abstract type or interface '{propertyTypeInfo.Type.FullName}' without polymorphism metadata. System.Text.Json would store only the members of '{propertyTypeInfo.Type.FullName}' and could not read the saga back. Annotate '{propertyTypeInfo.Type.FullName}' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."));
            }

            if (IsStoredButNotReadBack(declaringTypeInfo, property, propertyTypeInfo))
            {
                Warnings.Add(HasNonPublicSetter(property)
                    ? $"Member '{DeclaringTypeName(property)}.{MemberName(property)}' of the data of saga '{sagaType.FullName}' has a non-public setter, which System.Text.Json does not use, so its value is stored but not read back. Make the setter public, mark the member [JsonInclude], or mark the member [JsonIgnore]. With a source-generated JsonSerializerContext, [JsonInclude] fails unless the context can access the setter, for example an internal setter in the assembly of the context."
                    : $"Member '{DeclaringTypeName(property)}.{MemberName(property)}' of the data of saga '{sagaType.FullName}' has no setter and is not populated when the saga is loaded, so its value is stored but not read back. Add a setter, use JsonObjectCreationHandling.Populate on a type with a parameterless constructor, or mark the member [JsonIgnore].");
            }

            var valueTypeInfo = VisitElementTypes(property, propertyTypeInfo);

            if (IsFloatingPoint(valueTypeInfo.Type) && !AllowsNamedFloatingPointLiterals(declaringTypeInfo, property))
            {
                floatingPointMembers.Add($"'{DeclaringTypeName(property)}.{MemberName(property)}'");
            }

            VisitType(valueTypeInfo);
        }

        static bool IsFloatingPoint(Type type)
        {
            var valueType = Nullable.GetUnderlyingType(type) ?? type;
            return valueType == typeof(double) || valueType == typeof(float) || valueType == typeof(Half);
        }

        // The number handling of a member applies to the elements of the collection it holds, and the declaring type's to all of its members.
        static bool AllowsNamedFloatingPointLiterals(JsonTypeInfo declaringTypeInfo, JsonPropertyInfo property) =>
            ((property.NumberHandling ?? declaringTypeInfo.NumberHandling ?? declaringTypeInfo.Options.NumberHandling) & JsonNumberHandling.AllowNamedFloatingPointLiterals) != 0;

        // Follows nested collections down to the type of their elements and checks every element type on the way, attributed to the member that holds the collection.
        JsonTypeInfo VisitElementTypes(JsonPropertyInfo property, JsonTypeInfo typeInfo)
        {
            var seen = new HashSet<Type>();
            var current = typeInfo;
            while ((current.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary) && seen.Add(current.Type))
            {
                if (current.Kind == JsonTypeInfoKind.Dictionary && TryGetTypeInfo(current.KeyType, out var keyTypeInfo) && IsUnsupportedDictionaryKey(keyTypeInfo))
                {
                    Errors.Add(new Exception($"Saga '{sagaType.FullName}' stores new instances with System.Text.Json, but member '{DeclaringTypeName(property)}.{MemberName(property)}' contains a dictionary with keys of the type '{keyTypeInfo.Type.FullName}', which System.Text.Json does not support as dictionary keys. Use a key type that System.Text.Json supports, such as string, a number, Guid, or an enum, or store this saga with Newtonsoft.Json."));
                }

                if (!TryGetTypeInfo(current.ElementType, out var elementTypeInfo))
                {
                    return current;
                }

                if (elementTypeInfo.Type == typeof(object))
                {
                    Warnings.Add($"Member '{DeclaringTypeName(property)}.{MemberName(property)}' of the data of saga '{sagaType.FullName}' contains values of the type object. System.Text.Json reads them back as JsonElement values, not as the original types.");
                }

                if (IsAbstractWithoutPolymorphism(elementTypeInfo))
                {
                    Errors.Add(new Exception($"Saga '{sagaType.FullName}' stores new instances with System.Text.Json, but member '{DeclaringTypeName(property)}.{MemberName(property)}' contains elements of the abstract type or interface '{elementTypeInfo.Type.FullName}' without polymorphism metadata. System.Text.Json would store only the members of '{elementTypeInfo.Type.FullName}' and could not read the saga back. Annotate '{elementTypeInfo.Type.FullName}' with [JsonPolymorphic] and [JsonDerivedType], or store this saga with Newtonsoft.Json."));
                }

                current = elementTypeInfo;
            }
            return current;
        }

        static bool IsStoredButNotReadBack(JsonTypeInfo declaringTypeInfo, JsonPropertyInfo property, JsonTypeInfo propertyTypeInfo) =>
            property.Get != null
            && property.Set == null
            && property.AssociatedParameter == null
            && !declaringTypeInfo.Type.IsAbstract
            && !declaringTypeInfo.Type.IsInterface
            && (propertyTypeInfo.Kind != JsonTypeInfoKind.None || HasNonPublicSetter(property))
            && !IsPopulated(declaringTypeInfo, property, propertyTypeInfo)
            && !IsIgnoredWhenReading(property);

        static bool IsIgnoredWhenReading(JsonPropertyInfo property) =>
            property.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true) is [JsonIgnoreAttribute { Condition: JsonIgnoreCondition.WhenReading }, ..];

        // System.Text.Json uses a non-public setter only for a member marked [JsonInclude], and then Set is not null.
        static bool HasNonPublicSetter(JsonPropertyInfo property) =>
            property.AttributeProvider is PropertyInfo member && member.GetSetMethod(nonPublic: true) is { IsPublic: false };

        // System.Text.Json populates a read-only member only when it can create the declaring object first, the member holds a reference, and a collection type can be added to.
        static bool IsPopulated(JsonTypeInfo declaringTypeInfo, JsonPropertyInfo property, JsonTypeInfo propertyTypeInfo)
        {
            var creationHandling = property.ObjectCreationHandling
                ?? declaringTypeInfo.PreferredPropertyObjectCreationHandling
                ?? declaringTypeInfo.Options.PreferredObjectCreationHandling;

            return creationHandling == JsonObjectCreationHandling.Populate
                && declaringTypeInfo.CreateObject != null
                && !property.PropertyType.IsValueType
                && (propertyTypeInfo.Kind == JsonTypeInfoKind.Object || propertyTypeInfo.CreateObject != null);
        }

        // Keys are written as property names, which the object, collection and Nullable<T> converters do not support; object keys are written but cannot be read.
        static bool IsUnsupportedDictionaryKey(JsonTypeInfo keyTypeInfo) =>
            keyTypeInfo.Kind != JsonTypeInfoKind.None
            || keyTypeInfo.Type == typeof(object)
            || Nullable.GetUnderlyingType(keyTypeInfo.Type) != null;

        static bool IsAbstractWithoutPolymorphism(JsonTypeInfo typeInfo) =>
            (typeInfo.Type.IsAbstract || typeInfo.Type.IsInterface)
            && typeInfo.Kind == JsonTypeInfoKind.Object
            && typeInfo.PolymorphismOptions == null;

        bool TryGetTypeInfo(Type type, out JsonTypeInfo typeInfo)
        {
            try
            {
                typeInfo = options.GetTypeInfo(type);
                return true;
            }
            catch (Exception exception)
            {
                AddContractError(type, exception);
                typeInfo = null;
                return false;
            }
        }

        void AddContractError(Type type, Exception exception) =>
            Errors.Add(new Exception($"Saga '{sagaType.FullName}' stores new instances with System.Text.Json, but System.Text.Json cannot build a contract for '{type.FullName}': {exception.Message}", exception));

        string MissingTypeInfoMessage(Type sagaDataType, bool typeInfoResolverSupplied)
        {
            var message = $"Saga '{sagaType.FullName}' stores new instances with System.Text.Json, but the System.Text.Json options have no type information for the saga data type '{sagaDataType.FullName}'.";
            return typeInfoResolverSupplied
                ? $"{message} Add [JsonSerializable(typeof({sagaDataType.FullName}))] to the JsonSerializerContext passed to SagaSettings().SystemTextJsonOptions(...)."
                : $"{message} Reflection-based serialization is disabled, which is the default for trimmed and Native AOT applications. Add [JsonSerializable(typeof({sagaDataType.FullName}))] to a JsonSerializerContext and pass options that use it to SagaSettings().SystemTextJsonOptions(...).";
        }

        static string DeclaringTypeName(JsonPropertyInfo property) => property.DeclaringType.FullName;

        static string MemberName(JsonPropertyInfo property) => property.AttributeProvider is MemberInfo member ? member.Name : property.Name;
    }
}
