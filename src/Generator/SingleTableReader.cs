using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Composed = Neemle.OrmLite.Generator.OrmGenerator.Composed;
using Entity = Neemle.OrmLite.Generator.OrmGenerator.Entity;
using Family = Neemle.OrmLite.Generator.OrmGenerator.Family;
using FamilyMember = Neemle.OrmLite.Generator.OrmGenerator.FamilyMember;
using MappingIssue = Neemle.OrmLite.Generator.OrmGenerator.MappingIssue;
using static Neemle.OrmLite.Generator.SymbolFacts;

namespace Neemle.OrmLite.Generator;

/// <summary>
/// Reads single-table families: an abstract [SingleTable(table, column)] root and its sealed [Variant(value)]
/// subclasses become ONE managed root entity over the union of all columns (each variant's own columns nullable) and one
/// unmanaged entity per variant over the same table. Both carry the Family that the emitters turn into the
/// discriminator column, its value and the read dispatch. A root that is not abstract, a variant that is not sealed or
/// not a direct subclass of a root, a value two variants share and a column two members share are errors.
/// </summary>
internal static class SingleTableReader
{
    internal const string Id = "ORMLITE052";

    internal const string UnsupportedId = "ORMLITE055";

    private const string RootAttribute = "Neemle.OrmLite.SingleTableAttribute";

    private const string VariantAttribute = "Neemle.OrmLite.VariantAttribute";

    internal sealed record Root(Entity Entity, string Column, bool Abstract, bool Tabled);

    internal sealed record Variant(Entity Entity, string Value, string? Base, bool Sealed, bool Tabled);

    internal static IncrementalValueProvider<Composed> Families(IncrementalGeneratorInitializationContext context)
    {
        var roots = context.SyntaxProvider.ForAttributeWithMetadataName(RootAttribute,
            static (n, _) => n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
            static (ctx, _) => ReadRoot((INamedTypeSymbol)ctx.TargetSymbol)).Collect();
        var variants = context.SyntaxProvider.ForAttributeWithMetadataName(VariantAttribute,
            static (n, _) => n is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
            static (ctx, _) => ReadVariant((INamedTypeSymbol)ctx.TargetSymbol)).Collect();
        return roots.Combine(variants).Select(static (pair, _) => Compose(pair.Left, pair.Right));
    }

    private static Root ReadRoot(INamedTypeSymbol s)
    {
        var args = FirstAttr(s, RootAttribute)!.ConstructorArguments;
        var entity = EntityReader.ReadEntity(s, false, table: args[0].Value as string ?? "") with { TypeIssue = null };
        return new Root(entity, args[1].Value as string ?? "", s.IsAbstract, Tabled(s));
    }

    private static Variant ReadVariant(INamedTypeSymbol s) => new(
        EntityReader.ReadEntity(s, false) with { Managed = false }, AttrArg(s, VariantAttribute) ?? "",
        s.BaseType is { } b && HasAttr(b, RootAttribute) ? FullNameOf(b) : null, s.IsSealed, Tabled(s));

    /// <summary>A class that is also a [Table] or [View] is read as that entity too: a family member cannot be one.</summary>
    private static bool Tabled(INamedTypeSymbol s) =>
        HasAttr(s, "Neemle.OrmLite.TableAttribute") || HasAttr(s, "Neemle.OrmLite.ViewAttribute");

    internal static Composed Compose(ImmutableArray<Root> roots, ImmutableArray<Variant> variants)
    {
        var entities = new List<Entity>();
        var issues = roots.Where(r => r.Tabled).Select(r => r.Entity)
            .Concat(variants.Where(v => v.Tabled).Select(v => v.Entity))
            .Select(e => Issue(e, "'" + e.Type + "' is a [SingleTable] root or [Variant] and also a [Table] or [View]; "
                + "a family member lives in its root's table, so remove the [Table] or [View]"))
            .ToList();
        roots = roots.Where(r => !r.Tabled).ToImmutableArray();
        variants = variants.Where(v => !v.Tabled).ToImmutableArray();
        issues.AddRange(variants.Where(v => roots.All(r => r.Entity.Full != v.Base))
            .Select(v => Issue(v.Entity, "[Variant] class '" + v.Entity.Type
                + "' must derive directly from a [SingleTable] root declared in this compilation")));
        foreach (var root in roots.OrderBy(r => r.Entity.Full, StringComparer.Ordinal))
        {
            var members = variants.Where(v => v.Base == root.Entity.Full)
                .OrderBy(v => v.Entity.Full, StringComparer.Ordinal).Select(v => Inheriting(root, v)).ToList();
            var union = Union(root, members);
            issues.AddRange(IssuesOf(root, members, union));
            var family = members.Select(v => new FamilyMember(v.Value, v.Entity.Type, v.Entity.Full)).ToImmutableArray();
            entities.Add(root.Entity with { Props = union.ToImmutableArray(), Family = new Family(root.Column, null, family) });
            entities.AddRange(members.Select(v =>
                v.Entity with { Table = root.Entity.Table, Family = new Family(root.Column, v.Value, default) }));
        }
        return new Composed(entities.ToImmutableArray(), issues.ToImmutableArray());
    }

    /// <summary>
    /// The variant with each property the root declares mapped to the root's column: an override of an abstract or
    /// virtual root property carries no attribute of its own, yet it is the same column.
    /// </summary>
    private static Variant Inheriting(Root root, Variant v) => v with
    {
        Entity = v.Entity with
        {
            Props = v.Entity.Props.Select(p => root.Entity.Props.FirstOrDefault(r => r.Name == p.Name) is { } r
                ? p with { Column = r.Column } : p).ToImmutableArray(),
        },
    };

    private static List<OrmGenerator.Prop> Union(Root root, List<Variant> members)
    {
        var union = root.Entity.Props.ToList();
        foreach (var v in members)
            union.AddRange(v.Entity.Props.Where(p => root.Entity.Props.All(r => r.Name != p.Name))
                .Select(p => p with { Nullable = true, Variant = v.Entity.Full }));
        return union;
    }

    private static IEnumerable<MappingIssue> IssuesOf(Root root, List<Variant> members, List<OrmGenerator.Prop> union)
    {
        var name = root.Entity.Type;
        if (root.Entity.Table.Length == 0 || root.Column.Length == 0)
            yield return Issue(root.Entity, "[SingleTable] on '" + name + "' needs a table and a discriminator column name");
        foreach (var v in members.Where(v => v.Value.Length == 0))
            yield return Issue(v.Entity, "[Variant] on '" + v.Entity.Type + "' needs a non-empty discriminator value");
        if (!root.Abstract)
            yield return Issue(root.Entity, "[SingleTable] root '" + name + "' must be abstract; each row is one of its "
                + "[Variant] subclasses");
        foreach (var v in members.Where(v => !v.Sealed))
            yield return Issue(v.Entity, "[Variant] class '" + v.Entity.Type + "' must be sealed, so a row maps to "
                + "exactly one class");
        foreach (var value in members.GroupBy(v => v.Value, StringComparer.Ordinal).Where(g => g.Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' declares the discriminator value '" + value.Key
                + "' on more than one [Variant] (" + string.Join(", ", value.Select(v => v.Entity.Type)) + ")");
        foreach (var e in members.Select(v => v.Entity).Prepend(root.Entity).Where(Combined))
            yield return Unsupported(e, "declares soft delete or a relation (navigation, collection, many-to-many, "
                + "one-to-one or foreign key)");
        foreach (var v in members.Where(v => !v.Entity.Indexes.IsEmpty))
            yield return Unsupported(v.Entity, "declares an [Index]; a variant creates no table, so declare the index "
                + "on the root");
        foreach (var twice in union.GroupBy(p => p.Name, StringComparer.Ordinal)
                     .Where(g => g.Select(p => p.Column).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' has more than one variant property '" + twice.Key + "' on "
                + "different columns (" + string.Join(", ", twice.Select(p => p.Column)) + "); a property name maps one "
                + "column across the family, so rename one property");
        foreach (var column in union.Select(p => p.Column).Append(root.Column)
                     .GroupBy(c => c, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' maps column '" + column.Key + "' more than once across "
                + "its root, its variants and its discriminator; rename one with [Column]");
    }

    /// <summary>
    /// A navigation of any entity that targets a family member: refused, a family takes part in no relation. (A
    /// collection or many-to-many of family members is no relation at all: its element type carries no [Table].)
    /// </summary>
    internal static IEnumerable<MappingIssue> Inbound(ImmutableArray<Entity> entities)
    {
        var family = new HashSet<string>(entities.Where(e => e.Family is not null).Select(e => e.Full));
        return entities.Where(e => e.Relations.Any(r => family.Contains(r.TargetFull)))
            .Select(e => new MappingIssue(UnsupportedId, "'" + e.Type + "' has a relation to a single-table family "
                + "member, which is not supported: a family takes part in no relation. Map the key as a plain column "
                + "and query the family directly.", e.Location!));
    }

    private static bool Combined(Entity e) => e.Soft is not null || !e.Relations.IsEmpty || !e.Collections.IsEmpty
        || !e.ManyToMany.IsEmpty || !e.OneToOneIntents.IsEmpty || !e.ForeignKeyIntents.IsEmpty;

    private static MappingIssue Unsupported(Entity e, string what) =>
        new(UnsupportedId, "'" + e.Type + "' is part of a single-table family and " + what + ", which a family does not "
            + "support.", e.Location!);

    /// <summary>The family with each variant's class name token after the generator disambiguated shared names.</summary>
    internal static Family Renamed(Family family, Func<string, string> token) => family with
    {
        Members = family.Members.Select(m => m with { Type = token(m.Full) is { Length: > 0 } t ? t : m.Type })
            .ToImmutableArray(),
    };

    private static MappingIssue Issue(Entity e, string message) =>
        new(Id, message + ".", e.Location!);
}
