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
}
