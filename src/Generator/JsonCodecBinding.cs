using Microsoft.CodeAnalysis;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// What the generator knows about a [JsonColumn] property. The codec it is read and written through is not chosen by the
/// consumer: it is always Neemle.JsonLite's <c>JsonCodec</c>, whose per-type codecs the JsonLite generator writes for
/// every type that a property marked with <see cref="AttributeName"/> declares (the package's build assets register the
/// attribute as a JsonLite root).
/// </summary>
internal static class JsonCodecBinding
{
    internal const string AttributeName = "Neemle.OrmLite.JsonColumnAttribute";

    internal const string ReadKind = "JsonColumn";

    /// <summary>The one place the codec is named: the facade with string Write&lt;T&gt;(T) and T Read&lt;T&gt;(string).</summary>
    internal const string CodecType = "global::Neemle.JsonLite.JsonCodec";

    /// <summary>The type argument of the codec calls of a [JsonColumn] property: its type, a nullable value type unwrapped.</summary>
    internal static ITypeSymbol TypeArgument(ITypeSymbol type) =>
        type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type.WithNullableAnnotation(NullableAnnotation.None);

    internal static bool IsJson(Prop p) => p.Read == ReadKind;

    /// <summary>The id of the refusal of a [JsonColumn] on a scalar.</summary>
    internal const string ScalarId = "ORMLITE056";

    /// <summary>
    /// True for a single value that belongs in a plain column, not in a JSON document (a number, a boolean, a character, a
    /// string, a date or time, a Guid). The type is the property's type with a nullable wrapper removed. An enum is a type
    /// of the user's own and JsonLite writes it, so it is accepted like a record, a class, a struct, a list, a dictionary or
    /// a JsonLiteValue, and is not one.
    /// </summary>
    internal static bool IsScalar(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte
            or SpecialType.System_Byte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32
            or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Decimal
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_String or SpecialType.System_DateTime
        || type is { Name: "Guid" or "DateTimeOffset" or "DateOnly" or "TimeOnly" or "TimeSpan", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };
}
