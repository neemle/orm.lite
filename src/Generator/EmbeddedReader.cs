using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using EmbeddedLeaf = Neemle.OrmLite.Generator.OrmGenerator.EmbeddedLeaf;
using MappingIssue = Neemle.OrmLite.Generator.OrmGenerator.MappingIssue;
using Prop = Neemle.OrmLite.Generator.OrmGenerator.Prop;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Reads an [Embedded(prefix)] property: the public scalar properties of its class become columns prefix_leaf of the
/// owning entity, each a Prop named Container.Leaf that remembers its container ([NotAColumn] leaves one out). One level
/// only: a leaf that is not a scalar column or carries an ORM attribute other than [Column], [Numeric] or [NotAColumn], a
/// class the generated code cannot build, or two columns with one name are generator errors, and so is
/// an [Index] on the embedded property or on a leaf (ORMLITE054): index leaves by name in an [Index] on the entity.
/// </summary>
internal static class EmbeddedReader
{
    internal const string Attribute = "Neemle.OrmLite.EmbeddedAttribute";

    internal const string ShapeId = "ORMLITE050";

    internal const string CollisionId = "ORMLITE051";

    internal const string LeafIndexId = "ORMLITE054";

    /// <summary>The ORM attributes a leaf takes: [Index] is judged on its own (ORMLITE054), [NotAColumn] leaves it out.</summary>
    private static readonly string[] LeafAttributes =
        ["Neemle.OrmLite.ColumnAttribute", "Neemle.OrmLite.NumericAttribute", IndexReader.IndexAttributeName];

    internal static void Visit(EntityScan scan, IPropertySymbol m)
    {
        var prefix = AttrArg(m, Attribute) ?? "";
        var type = m.Type.WithNullableAnnotation(NullableAnnotation.None) as INamedTypeSymbol;
        var issue = ShapeIssue(m, type, prefix, scan.Found.Home) ?? AccessRules.ColumnIssue(m, scan.View, scan.Found.Home);
        if (issue is not null)
        {
            Report(scan, m, issue);
            return;
        }
        var leaves = LeavesOf(type!).Select(p => p.Name).ToList();
        var bound = Buildability.BoundConstructor(type!, AccessRules.Reaches(type!, scan.Found.Home));
        if (RequiredOf(type!).FirstOrDefault(n => !leaves.Contains(n)) is { } unset
            && !Buildability.SetsRequiredMembers(bound))
        {
            Report(scan, m, "its member '" + unset + "' is required, and the generated code sets only the class's "
                + "public scalar properties; make it one, drop required, or give the class a [SetsRequiredMembers] "
                + "constructor");
            return;
        }
        if (HasAttr(m, IndexReader.IndexAttributeName))
            scan.MappingIssues.Add(new MappingIssue(LeafIndexId,
                "[Index] on embedded property '" + scan.Type.Name + "." + m.Name + "' is not read: it maps to several "
                + "columns. Name its leaves in an [Index] on '" + scan.Type.Name + "' instead, as [Index(\""
                + m.Name + ".Leaf\")].",
                LocationOf(m)));
        var nullable = IsNullable(m);
        var inInit = m.SetMethod!.IsInitOnly || (m.IsRequired && !scan.SetsRequired);
        foreach (var leaf in LeavesOf(type!))
        {
            var shape = ColumnTypes.Classify(leaf.Type);
            var leafIssue = shape is null
                ? "its leaf '" + leaf.Name + "' of type '" + leaf.Type.ToDisplayString()
                    + "' is not a scalar column type; an embedded class holds scalar leaves only (one level)"
                : leaf.GetAttributes().FirstOrDefault(a => IsOrmAttribute(a)
                    && !LeafAttributes.Contains(AttributeName(a))) is { } other
                    ? "its leaf '" + leaf.Name + "' carries [" + other.AttributeClass!.Name.Replace("Attribute", "")
                        + "], which a leaf of an embedded class does not take; only [Column], [Numeric] and [NotAColumn] "
                        + "apply to a leaf"
                : AccessRules.ColumnIssue(leaf, false, scan.Found.Home);
            if (leafIssue is not null)
            {
                Report(scan, m, leafIssue);
                continue;
            }
            if (HasAttr(leaf, IndexReader.IndexAttributeName))
                scan.MappingIssues.Add(new MappingIssue(LeafIndexId,
                    "[Index] on '" + leaf.ContainingType.Name + "." + leaf.Name + "' is not read: an embedded class has no "
                    + "table of its own. Declare the index on the entity instead, as [Index(\"" + m.Name + "." + leaf.Name
                    + "\")] on '" + scan.Type.Name + "'.",
                    LocationOf(leaf)));
            var (read, column, cs) = shape!.Value;
            var (precision, scale) = NumericShape(leaf);
            scan.Props.Add(new Prop(
                m.Name + "." + leaf.Name, prefix + "_" + ColumnOf(leaf), column, read, false,
                nullable || IsNullable(leaf), cs, precision, scale, false, inInit,
                NavigationFacts.IsNullableValue(leaf))
            {
                Embedded = new EmbeddedLeaf(m.Name, leaf.Name, FullNameOf(type!), nullable, IsNullable(leaf)),
            });
        }
    }

    /// <summary>
    /// The issues found while reading, and every column name that two mapped properties share. A single-table family
    /// member leaves its column clashes to the family, which judges them once over its whole name space (ORMLITE052).
    /// </summary>
    internal static ImmutableArray<MappingIssue> Issues(EntityScan scan)
    {
        var issues = scan.MappingIssues.ToList();
        if (SingleTableReader.IsMember(scan.Type)) return issues.ToImmutableArray();
        var clashes = ColumnClashes.DuplicateColumns(scan.Props).Where(g => g.Any(p => p.Embedded is not null));
        foreach (var clash in clashes)
            issues.Add(new MappingIssue(CollisionId,
                "Entity '" + scan.Type.Name + "' maps column '" + clash.Key + "' more than once ("
                + string.Join(", ", clash.Select(p => p.Name)) + "). Give the [Embedded] property another prefix "
                + "or rename the column with [Column].",
                LocationOf(scan.Type)));
        return issues.ToImmutableArray();
    }

    private static string? ShapeIssue(IPropertySymbol m, INamedTypeSymbol? type, string prefix, IAssemblySymbol? home) =>
        HasAttr(m, JsonCodecBinding.AttributeName)
            ? "it is also [JsonColumn]; a property is either embedded (one column per leaf) or one JSON column, so keep "
                + "one of the two attributes"
        : string.IsNullOrWhiteSpace(prefix) ? "[Embedded] needs a non-empty column prefix"
        : type is { IsGenericType: true }
            ? "its type '" + m.Type.ToDisplayString() + "' is generic; an embedded class is a non-generic class"
        : type is not { TypeKind: TypeKind.Class, IsAbstract: false }
          || (Buildability.BoundConstructor(type) is null && !Buildability.Ambiguous(type))
            ? "its type '" + m.Type.ToDisplayString() + "' is not a concrete class with a parameterless "
                + "constructor, so the generated code cannot build it from a row"
        : Buildability.Ambiguous(type, AccessRules.Reaches(type, home))
            ? "the class '" + type.ToDisplayString() + "' has " + Buildability.AmbiguousText + " and none is "
                + "parameterless, so the generated code cannot choose one; declare a parameterless constructor, or keep "
                + "one constructor whose parameters are all optional"
        : Buildability.BoundConstructor(type, AccessRules.Reaches(type, home)) is null
            ? "the parameterless constructor of '" + type.ToDisplayString() + "' is not accessible from this "
                + "assembly, so the generated code cannot build it from a row"
            : null;

    /// <summary>The public get/set properties of an embedded class that are not marked [NotAColumn].</summary>
    private static IEnumerable<IPropertySymbol> LeavesOf(INamedTypeSymbol type) =>
        PropertiesOf(type).Where(p => AccessRules.IsMappable(p) && !HasAttr(p, "Neemle.OrmLite.NotAColumnAttribute"));

    private static IEnumerable<string> RequiredOf(INamedTypeSymbol type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            foreach (var member in t.GetMembers())
                if (member is IFieldSymbol { IsRequired: true } or IPropertySymbol { IsRequired: true })
                    yield return member.Name;
    }

    private static void Report(EntityScan scan, IPropertySymbol m, string issue) =>
        scan.MappingIssues.Add(new MappingIssue(ShapeId,
            "Embedded property '" + scan.Type.Name + "." + m.Name + "' cannot be mapped: " + issue + ".",
            LocationOf(m)));
}
