using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Reads of attributes, names, locations and member chains on Roslyn symbols that the entity reading, the naming and
/// the index reading share. Nothing here knows the entity model.
/// </summary>
internal static class SymbolFacts
{
    internal const string GlobalPrefix = "global::";

    internal static bool HasAttr(ISymbol s, string name) => AttrsOf(s, name).Any();

    /// <summary>The full name of an attribute's class.</summary>
    internal static string AttributeName(AttributeData a) => a.AttributeClass!.ToDisplayString();

    /// <summary>Whether an attribute is one of this library's own.</summary>
    internal static bool IsOrmAttribute(AttributeData a) =>
        AttributeName(a).StartsWith("Neemle.OrmLite.", StringComparison.Ordinal);

    /// <summary>
    /// ORML-119: whether the entity declares more than one [Key], read from its symbol so it also holds for an entity of
    /// a referenced assembly, whose model this compilation does not build.
    /// </summary>
    internal static bool SeveralKeys(INamedTypeSymbol t) => PropertiesOf(t).Count(IsMappedKey) > 1;

    /// <summary>
    /// A [Key] property that is a column: one marked [NotAColumn] (also through an override of a keyed property) is left
    /// out of the model and cannot be the key a link or a navigation targets (ORML-262).
    /// </summary>
    internal static bool IsMappedKey(IPropertySymbol p) =>
        HasAttr(p, "Neemle.OrmLite.KeyAttribute") && !HasAttr(p, "Neemle.OrmLite.NotAColumnAttribute");

    internal const string VersionAttribute = "Neemle.OrmLite.VersionAttribute";

    internal const string DatabaseGeneratedAttribute = "Neemle.OrmLite.DatabaseGeneratedAttribute";

    /// <summary>
    /// Whether the symbol itself carries the attribute, for the places that mean "declared on this member" (a variant's
    /// own [Index], ORML-262) and not "in effect on it": inheritance through an override does not count.
    /// </summary>
    internal static bool DeclaresAttr(ISymbol s, string name) => s.GetAttributes().Any(a => ClassNameOf(a) == name);

    internal static AttributeData? FirstAttr(ISymbol s, string name) => AttrsOf(s, name).FirstOrDefault();

    internal static IEnumerable<AttributeData> AttrsOf(ISymbol s, string name) =>
        EffectiveAttrs(s).Where(a => ClassNameOf(a) == name);

    // The full name of the attribute class; an attribute whose class does not resolve has none and matches no name
    // (Concat writes a null as an empty string).
    private static string ClassNameOf(AttributeData attribute) => string.Concat(attribute.AttributeClass);

    /// <summary>
    /// ORML-262 (ORML-254 for [Version] and [DatabaseGenerated]): the attributes in effect on a symbol, the one place that
    /// decides it. The mapping attributes are inherited (AttributeUsage Inherited, the default), so an override that does
    /// not repeat one has it, while Roslyn's GetAttributes reads only the declaration itself. Per attribute class the
    /// nearest declaration along the chain of overridden properties supplies all its instances, and a nearer one replaces
    /// a farther one whole (never merged, so an override that restates an [Index] does not add a second one). A symbol that
    /// is not an overriding property has no chain and keeps its own declaration. Every attribute read of a property goes
    /// through here; reading GetAttributes on a property directly brings the defect back.
    /// </summary>
    internal static IEnumerable<AttributeData> EffectiveAttrs(ISymbol s)
    {
        var seen = new HashSet<INamedTypeSymbol?>(SymbolEqualityComparer.Default);
        for (var d = s; d is not null; d = (d as IPropertySymbol)?.OverriddenProperty)
        {
            var nearer = d.GetAttributes().Where(a => !seen.Contains(a.AttributeClass)).ToList();
            foreach (var a in nearer) seen.Add(a.AttributeClass);
            foreach (var a in nearer) yield return a;
        }
    }

    internal static bool NamedBool(AttributeData a, string name) =>
        a.NamedArguments.Any(n => n.Key == name && n.Value.Value is true);

    internal static bool NamedBoolOrDefault(ISymbol s, string attribute, string name, bool fallback)
    {
        var a = FirstAttr(s, attribute);
        if (a is null) return fallback;
        foreach (var n in a.NamedArguments)
            if (n.Key == name && n.Value.Value is bool b) return b;
        return fallback;
    }

    internal static int NamedInt(AttributeData a, string name) =>
        a.NamedArguments.Where(n => n.Key == name).Select(n => n.Value.Value is int i ? i : 0).FirstOrDefault();

    internal static string? NamedString(AttributeData a, string name) =>
        a.NamedArguments.FirstOrDefault(n => n.Key == name).Value.Value as string;

    internal static (int Precision, int Scale) NumericShape(ISymbol s)
    {
        var a = FirstAttr(s, "Neemle.OrmLite.NumericAttribute");
        if (a is not { ConstructorArguments.Length: 2 }) return (0, 0);
        return (a.ConstructorArguments[0].Value is int p ? p : 0, a.ConstructorArguments[1].Value is int q ? q : 0);
    }

    internal static string? AttrArg(ISymbol s, string name)
    {
        var a = FirstAttr(s, name);
        return a is { ConstructorArguments.Length: > 0 } ? a.ConstructorArguments[0].Value as string : null;
    }

    internal static string Snake(string s)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (char.IsUpper(ch)) { if (i > 0) sb.Append('_'); sb.Append(char.ToLowerInvariant(ch)); }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    internal static string ColumnOf(ISymbol m) => AttrArg(m, "Neemle.OrmLite.ColumnAttribute") ?? Snake(m.Name);

    internal static Location LocationOf(ISymbol symbol) =>
        symbol.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None;

    /// <summary>Where an attribute is applied, falling back to the type and then to no location.</summary>
    internal static Location AttributeLocation(AttributeData a, INamedTypeSymbol type) =>
        a.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? type.Locations.FirstOrDefault() ?? Location.None;

    internal static string FullNameOf(INamedTypeSymbol type) =>
        GlobalPrefix + type.OriginalDefinition.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString();

    internal static bool IsUnresolved(ITypeSymbol t)
    {
        var u = t;
        if (t is INamedTypeSymbol nt && nt.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
            u = nt.TypeArguments[0];
        return u.TypeKind == TypeKind.Error;
    }

    internal static bool IsNullable(IPropertySymbol m) =>
        m.NullableAnnotation == NullableAnnotation.Annotated
        || (m.Type is INamedTypeSymbol nt && nt.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T);

    internal static IEnumerable<INamedTypeSymbol> EnclosingTypes(INamedTypeSymbol s)
    {
        for (var t = s; t is not null; t = t.ContainingType) yield return t;
    }

    internal static List<INamedTypeSymbol> ChainOf(INamedTypeSymbol s)
    {
        var chain = new List<INamedTypeSymbol>();
        for (var t = s; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType) chain.Add(t);
        return chain;
    }

    internal static List<IPropertySymbol> PropertiesOf(INamedTypeSymbol s)
    {
        var chain = ChainOf(s);
        var winners = new Dictionary<string, IPropertySymbol>();
        foreach (var t in chain)
            foreach (var p in t.GetMembers().OfType<IPropertySymbol>())
                if (!p.IsIndexer && !winners.ContainsKey(p.Name)) winners[p.Name] = p;
        var ordered = new List<IPropertySymbol>();
        for (var i = chain.Count - 1; i >= 0; i--)
            foreach (var p in chain[i].GetMembers().OfType<IPropertySymbol>())
                if (!p.IsIndexer && SymbolEqualityComparer.Default.Equals(winners[p.Name], p)) ordered.Add(p);
        return ordered;
    }

    /// <summary>The indexers of the type and its base classes: never columns, but a write mark on one is refused.</summary>
    internal static IEnumerable<IPropertySymbol> IndexersOf(INamedTypeSymbol s) =>
        ChainOf(s).SelectMany(t => t.GetMembers().OfType<IPropertySymbol>()).Where(p => p.IsIndexer);
}
