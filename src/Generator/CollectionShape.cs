using System.Linq;
using Microsoft.CodeAnalysis;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// What the entity scan knows about a property whose type is a collection (ORML-178): which element type is an entity
/// of the generated model, and why a collection navigation that cannot be loaded is refused. A property that names its
/// inverse key with [Reference] and is not one of these is never a to-one relation to a type named "List".
/// </summary>
internal static class CollectionShape
{
    private const string TableAttribute = "Neemle.OrmLite.TableAttribute";

    private const string ViewAttribute = "Neemle.OrmLite.ViewAttribute";

    private const string FrameworkList = "System.Collections.Generic.List<T>";

    private const string Way = ", or mark the property [NotAColumn]";

    /// <summary>
    /// Whether the type is an entity of the generated model, so that a collection of it is a navigation the generated
    /// code loads. The one place a new kind of entity is admitted as a collection element.
    /// </summary>
    internal static bool IsEntity(INamedTypeSymbol type) => HasAttr(type, TableAttribute);

    /// <summary>The element entity of a List, IList or IReadOnlyList property type, or null when it is none.</summary>
    internal static INamedTypeSymbol? EntityElementOf(ITypeSymbol type) =>
        ListElementOf(type) is INamedTypeSymbol element && IsEntity(element) ? element : null;

    /// <summary>
    /// Why a property of this type cannot be a collection navigation, or null when it is not one the generated code
    /// has to refuse: a view element is refused with or without [Reference], any other element or shape only when the
    /// property names its inverse key (keyless, it is a column and the column mapping reports it). An entity that is
    /// itself enumerable, a [Table] one or a single-table family root or variant, is a to-one target, never refused.
    /// </summary>
    internal static string? Refusal(ITypeSymbol type, bool keyed)
    {
        if (type is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String || IsEntity(named)
            || SingleTableReader.IsMember(named) || !IsEnumerable(named)) return null;
        var element = ListElementOf(type);
        if (element is INamedTypeSymbol view && HasAttr(view, ViewAttribute))
            return "its element type '" + Name(view) + "' is a view, which has no inverse key to load a collection by, "
                + "so no loader is generated. Map the collection from a [Table] entity" + Way;
        if (!keyed) return null;
        return element is null
            ? "its type '" + Name(type) + "' is not a List<T>, IList<T> or IReadOnlyList<T>, the only shapes a collection "
                + "navigation can have, so no loader is generated. Declare it as a List of a [Table] entity" + Way
            : element is INamedTypeSymbol member && SingleTableReader.IsMember(member)
                ? "its element type '" + Name(element) + "' is not a [Table] entity (it belongs to a single-table family, "
                    + "which has no collection loader), so no loader is generated. Map the list as a JSON column with "
                    + "[JsonColumn]" + Way
                : "its element type '" + Name(element) + "' is not a [Table] entity, so there is no table for the collection "
                    + "to load from and no loader is generated. Put [Table] on the element type, map the list as a JSON "
                    + "column with [JsonColumn]" + Way;
    }

    private static ITypeSymbol? ListElementOf(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } coll && IsFrameworkList(coll) ? coll.TypeArguments[0] : null;

    /// <summary>
    /// Whether the type is the framework's List, IList or IReadOnlyList, read from the symbol: a type of the user's own
    /// that is named List, IList or IReadOnlyList is none of them.
    /// </summary>
    private static bool IsFrameworkList(INamedTypeSymbol coll) =>
        coll.OriginalDefinition.SpecialType is SpecialType.System_Collections_Generic_IList_T
            or SpecialType.System_Collections_Generic_IReadOnlyList_T
        || coll.OriginalDefinition.ToDisplayString() == FrameworkList;

    private static bool IsEnumerable(INamedTypeSymbol type) =>
        IsEnumerableDefinition(type) || type.AllInterfaces.Any(IsEnumerableDefinition);

    private static bool IsEnumerableDefinition(INamedTypeSymbol type) =>
        type.OriginalDefinition.SpecialType is SpecialType.System_Collections_Generic_IEnumerable_T
            or SpecialType.System_Collections_IEnumerable;

    private static string Name(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
}
