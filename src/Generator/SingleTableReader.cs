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

    private const string RootAttribute = "Neemle.OrmLite.SingleTableAttribute";

    private const string VariantAttribute = "Neemle.OrmLite.VariantAttribute";

    internal sealed record Root(Entity Entity, string Column, bool Abstract);

    internal sealed record Variant(Entity Entity, string Value, string? Base, bool Sealed);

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
        var entity = EntityReader.ReadEntity(s, false) with { Table = args[0].Value as string ?? "", TypeIssue = null };
        return new Root(entity, args[1].Value as string ?? "", s.IsAbstract);
    }

    private static Variant ReadVariant(INamedTypeSymbol s) => new(
        EntityReader.ReadEntity(s, false) with { Managed = false }, AttrArg(s, VariantAttribute) ?? "",
        s.BaseType is { } b && HasAttr(b, RootAttribute) ? FullNameOf(b) : null, s.IsSealed);

    internal static Composed Compose(ImmutableArray<Root> roots, ImmutableArray<Variant> variants)
    {
        var entities = new List<Entity>();
        var issues = variants.Where(v => roots.All(r => r.Entity.Full != v.Base))
            .Select(v => Issue(v.Entity, "[Variant] class '" + v.Entity.Type
                + "' must derive directly from a [SingleTable] root declared in this compilation"))
            .ToList();
        foreach (var root in roots.OrderBy(r => r.Entity.Full, StringComparer.Ordinal))
        {
            var members = variants.Where(v => v.Base == root.Entity.Full)
                .OrderBy(v => v.Entity.Full, StringComparer.Ordinal).ToList();
            var union = Union(root, members);
            issues.AddRange(IssuesOf(root, members, union));
            var family = members.Select(v => new FamilyMember(v.Value, v.Entity.Type, v.Entity.Full)).ToImmutableArray();
            entities.Add(root.Entity with { Props = union.ToImmutableArray(), Family = new Family(root.Column, null, family) });
            entities.AddRange(members.Select(v =>
                v.Entity with { Table = root.Entity.Table, Family = new Family(root.Column, v.Value, default) }));
        }
        return new Composed(entities.ToImmutableArray(), issues.ToImmutableArray());
    }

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
        foreach (var column in union.Select(p => p.Column).Append(root.Column)
                     .GroupBy(c => c, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' maps column '" + column.Key + "' more than once across "
                + "its root, its variants and its discriminator; rename one with [Column]");
    }

    /// <summary>The family with each variant's class name token after the generator disambiguated shared names.</summary>
    internal static Family Renamed(Family family, Func<string, string> token) => family with
    {
        Members = family.Members.Select(m => m with { Type = token(m.Full) is { Length: > 0 } t ? t : m.Type })
            .ToImmutableArray(),
    };

    private static MappingIssue Issue(Entity e, string message) =>
        new(Id, message + ".", e.Location!);
}
