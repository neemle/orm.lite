using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// The type of a [JsonColumn] property as the codec calls name it, kept by value so the entity model stays comparable:
/// a named type with its type arguments, an array of an element type, or a nullable value type.
/// </summary>
internal sealed record JsonTypeShape(string Name, EquatableArray<JsonTypeShape> Arguments, int Rank, bool NullableValue)
{
    internal static JsonTypeShape Of(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => new JsonTypeShape("", [Of(array.ElementType)], array.Rank, false),
        INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } nullable =>
            Of(nullable.TypeArguments[0]) with { NullableValue = true },
        INamedTypeSymbol named => new JsonTypeShape(NameOf(named), [.. named.TypeArguments.Select(Of)], 0, false),
        _ => new JsonTypeShape(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), [], 0, false),
    };

    private static string NameOf(INamedTypeSymbol named)
    {
        if (named.SpecialType != SpecialType.None) return named.ToDisplayString();
        var space = named.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." : "Fixture.";
        return SymbolFacts.GlobalPrefix + space + string.Join(".", SymbolFacts.EnclosingTypes(named).Reverse().Select(t => t.Name));
    }

    internal CsType ToCs()
    {
        if (Rank > 0) return Cs.Array(Arguments[0].ToCs(), Rank);
        var type = Arguments.IsEmpty ? Cs.Type(Name) : Cs.Generic(Name, [.. Arguments.Select(a => a.ToCs())]);
        return NullableValue ? Cs.Nullable(type) : type;
    }
}
