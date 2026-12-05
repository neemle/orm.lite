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
/// not a direct subclass of a root, a value two variants share and a name the family's table reads twice are errors. A
/// variant only adds members: one that declares a name its root's chain already has is refused (ORMLITE055). A variant the
/// generated code cannot name (generic, file-local, inaccessible) is refused as any entity is (ORMLITE025) and is left out
/// of its family: the root's value, dispatch and union columns name only the variants the generated code can name.
/// </summary>
internal static class SingleTableReader
{
    internal const string Id = "ORMLITE052";

    internal const string UnsupportedId = "ORMLITE055";

    private const string RootAttribute = "Neemle.OrmLite.SingleTableAttribute";

    private const string VariantAttribute = "Neemle.OrmLite.VariantAttribute";

    internal sealed record Root(Entity Entity, string Column, bool Abstract, bool Tabled);

    /// <summary>
    /// A variant, with the names its own class declares: the instance properties and fields whose name its root's chain
    /// already has (each one is refused, see <see cref="HidesOf"/>), its property overrides, and the overrides that carry
    /// an ORM attribute other than [NotAColumn] or [Index] (those two are judged on their own).
    /// </summary>
    internal sealed record Variant(Entity Entity, string Value, string? Base, bool Sealed, bool Tabled,
        EquatableArray<string> Hides, EquatableArray<string> Overrides, bool OwnIndex, EquatableArray<string> Attributed);

    private static readonly string[] Judged = ["Neemle.OrmLite.NotAColumnAttribute", IndexReader.IndexAttributeName];

    internal static IncrementalValueProvider<Composed> Families(IncrementalGeneratorInitializationContext context)
    {
        var roots = context.SyntaxProvider.ForAttributeWithMetadataName(RootAttribute,
            static (n, _) => OrmGenerator.IsEntityDeclaration(n),
            static (ctx, _) => ReadRoot((INamedTypeSymbol)ctx.TargetSymbol)).Collect();
        var variants = context.SyntaxProvider.ForAttributeWithMetadataName(VariantAttribute,
            static (n, _) => OrmGenerator.IsEntityDeclaration(n),
            static (ctx, _) => ReadVariant((INamedTypeSymbol)ctx.TargetSymbol, ctx.SemanticModel.Compilation)).Collect();
        return roots.Combine(variants).Select(static (pair, _) => Compose(pair.Left, pair.Right));
    }

    private static Root ReadRoot(INamedTypeSymbol s)
    {
        var args = FirstAttr(s, RootAttribute)!.ConstructorArguments;
        var entity = EntityReader.ReadEntity(s, false, table: args[0].Value as string ?? "") with { TypeIssue = null };
        return new Root(entity, args[1].Value as string ?? "", s.IsAbstract, Tabled(s));
    }

    private static Variant ReadVariant(INamedTypeSymbol s, Compilation compilation)
    {
        var own = s.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic).ToList();
        return new Variant(
            EntityReader.ReadEntity(s, false) with { Managed = false }, AttrArg(s, VariantAttribute) ?? "",
            s.BaseType is { } b && HasAttr(b, RootAttribute) ? FullNameOf(b) : null, s.IsSealed, Tabled(s),
            HidesOf(s, compilation),
            own.Where(p => p.IsOverride).Select(p => p.Name).ToImmutableArray(),
            HasAttr(s, IndexReader.IndexAttributeName) || own.Any(p => DeclaresAttr(p, IndexReader.IndexAttributeName)),
            own.Where(p => p.IsOverride
                    && p.GetAttributes().Any(a => IsOrmAttribute(a) && !Judged.Contains(AttributeName(a))))
                .Select(p => p.Name).ToImmutableArray());
    }

    /// <summary>
    /// The names of the variant's own instance properties and fields (not overrides, not compiler-generated) that an
    /// instance property or field of its root or the root's bases already has, mapped or not, and that the variant can
    /// see. A variant only adds members: such a member, declared with `new` or not, would read or write something other
    /// than the root's member of that name. A root member the variant cannot see (private, or internal to another
    /// assembly) is not hidden by it; a column the two might share is still judged by the family's name space (ORMLITE052).
    /// </summary>
    private static ImmutableArray<string> HidesOf(INamedTypeSymbol s, Compilation compilation)
    {
        var taken = new HashSet<string>(ChainOf(s.BaseType!).SelectMany(t => t.GetMembers())
            .Where(m => Instance(m) && compilation.IsSymbolAccessibleWithin(m, s)).Select(m => m.Name),
            StringComparer.Ordinal);
        return s.GetMembers().Where(m => Instance(m) && !m.IsOverride && taken.Contains(m.Name)).Select(m => m.Name)
            .ToImmutableArray();
    }

    private static bool Instance(ISymbol m) => m is IPropertySymbol or IFieldSymbol && !m.IsStatic && !m.IsImplicitlyDeclared;

    /// <summary>
    /// The root members a variant overrides and maps otherwise than the root: as a column the root leaves out, left out
    /// ([NotAColumn]) where the root maps a column, or with ORM attributes of its own that map a root column differently
    /// from the root. Each would make the root's reads and writes of the variant's rows disagree with the variant's own.
    /// <paramref name="v"/> is the variant as read, before <see cref="Inheriting"/> gives it the root's mapping, so an
    /// attributed override of a root column is judged by its own mapping. Navigations are judged by
    /// <see cref="Redeclared"/>.
    /// </summary>
    private static IEnumerable<string> Remapped(Entity root, Variant v)
    {
        var redeclared = Redeclared(root, v);
        return v.Overrides.Where(n => !redeclared.Contains(n) && Differs(root.Props.FirstOrDefault(p => p.Name == n),
            v.Entity.Props.FirstOrDefault(p => p.Name == n), v.Attributed.Contains(n)));
    }

    /// <summary>
    /// Whether an override maps its root member otherwise than the root. One that maps no column where the root maps one
    /// does. An attributed override of a root column does when its own mapping is not the root's, compared whole (column,
    /// type, read, key, nullability, precision and scale, embedded leaf) apart from how the variant's constructor sets it
    /// and whether its key is one by name: an override that repeats the root's mapping exactly is the root's member. Of a
    /// root member that is no column ([NotAColumn] or calculated), only an attributed override does; a plain one keeps the
    /// root's mapping (ORML-257, see <see cref="Inheriting"/>).
    /// </summary>
    private static bool Differs(OrmGenerator.Prop? root, OrmGenerator.Prop? own, bool attributed)
    {
        if (root is null) return attributed;
        if (own is null) return true;
        return attributed && own with { InInit = root.InInit, KeyByName = root.KeyByName } != root;
    }

    /// <summary>
    /// The root members a variant declares again, which a family does not support: every name its root's chain already
    /// has that the variant declares other than by override, and every navigation or embedded container of the root it
    /// overrides (an override of a scalar root property is the root's column, see <see cref="Inheriting"/>).
    /// </summary>
    private static HashSet<string> Redeclared(Entity root, Variant v)
    {
        var navigations = root.Relations.Select(r => r.Nav).Concat(root.Collections.Select(c => c.Nav))
            .Concat(root.ManyToMany.Select(m => m.Nav)).Concat(root.OneToOneIntents.Select(o => o.Navigation))
            .Concat(root.Props.Where(p => p.Embedded is not null).Select(p => p.Embedded!.Container)).ToList();
        return new HashSet<string>(v.Overrides.Where(navigations.Contains).Concat(v.Hides), StringComparer.Ordinal);
    }

    /// <summary>Whether the class is declared a family member: a [SingleTable] root or a [Variant].</summary>
    internal static bool IsMember(INamedTypeSymbol s) => HasAttr(s, RootAttribute) || HasAttr(s, VariantAttribute);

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
            var own = variants.Where(v => v.Base == root.Entity.Full)
                .OrderBy(v => v.Entity.Full, StringComparer.Ordinal).ToList();
            var members = own.Select(v => Inheriting(root, v)).ToList();
            var union = Union(root, members);
            issues.AddRange(IssuesOf(root, own, members, union));
            members = members.Select(v => Stripped(root, v)).ToList();
            var named = members.Where(v => v.Entity.NameIssue is null).ToList();
            var family = named.Select(v => new FamilyMember(v.Value, v.Entity.Type, v.Entity.Full)).ToImmutableArray();
            entities.Add(root.Entity with
            {
                Props = Union(root, named).ToImmutableArray(), Family = new Family(root.Column, null, family),
            });
            entities.AddRange(members.Select(v =>
                v.Entity with { Table = root.Entity.Table, Family = new Family(root.Column, v.Value, default) }));
        }
        return new Composed(entities.ToImmutableArray(), issues.ToImmutableArray());
    }

    /// <summary>
    /// ORMLITE055 refuses relationship constraints declared by a family variant. Keep these intents out of the
    /// generic analyzers, including an exact reciprocal one-to-one declared on another entity.
    /// </summary>
    internal static ImmutableArray<Entity> WithoutRefusedRelationships(ImmutableArray<Entity> entities)
    {
        var variants = entities.Where(e => e.Family?.Value is not null
                && (!e.ForeignKeyIntents.IsEmpty || !e.OneToOneIntents.IsEmpty))
            .ToDictionary(e => e.Full, StringComparer.Ordinal);
        if (variants.Count == 0) return entities;

        return entities.Select(e =>
        {
            if (e.Family?.Value is not null)
                return WithoutOneToOnes(e with { ForeignKeyIntents = default }, e.OneToOneIntents);

            var counterparts = e.OneToOneIntents.Where(intent => variants.TryGetValue(intent.Target, out var variant)
                && variant.OneToOneIntents.Any(other => other.Target == e.Full
                    && (Reciprocal(intent, other) || Reciprocal(other, intent)))).ToImmutableArray();
            return WithoutOneToOnes(e, counterparts);
        }).ToImmutableArray();
    }

    private static bool Reciprocal(OneToOneIntent owner, OneToOneIntent inverse) =>
        owner.Owner && !inverse.Owner && owner.Navigation == inverse.ForeignKey && owner.Inverse == inverse.Navigation;

    private static Entity WithoutOneToOnes(Entity entity, EquatableArray<OneToOneIntent> refused)
    {
        if (refused.IsEmpty) return entity;

        return entity with
        {
            OneToOneIntents = entity.OneToOneIntents.Where(i => !refused.Contains(i)).ToImmutableArray(),
            Relations = entity.Relations.Where(r => !refused.Any(i => i.Navigation == r.Nav)).ToImmutableArray(),
            ForeignKeyIntents = entity.ForeignKeyIntents.Where(f => f.End is not null
                || !refused.Any(i => i.Owner && i.Navigation == f.Navigation)).ToImmutableArray(),
        };
    }

    /// <summary>
    /// The variant with each property the root declares mapped exactly as the root maps it (an override of an abstract or
    /// virtual root property carries no attribute of its own, yet it is the same column of the same shape; only how the
    /// variant's own constructor sets it stays the variant's), each plain override of a root member that is no column
    /// left out as the root leaves it out, taking the root's calculated field where the root's member is one (ORML-257),
    /// and each collection the root declares keyed as the root's (its default inverse key is named after the root, not the
    /// variant).
    /// </summary>
    private static Variant Inheriting(Root root, Variant v)
    {
        var plain = new HashSet<string>(v.Overrides.Where(n => !v.Attributed.Contains(n)
            && root.Entity.Props.All(r => r.Name != n)), StringComparer.Ordinal);
        var calculated = root.Entity.Calculated.Where(c => plain.Contains(c.Property.Name)
            && v.Entity.Calculated.All(o => o.Property.Name != c.Property.Name));
        return v with
        {
            Entity = v.Entity with
            {
                Props = v.Entity.Props.Where(p => !plain.Contains(p.Name))
                    .Select(p => root.Entity.Props.FirstOrDefault(r => r.Name == p.Name) is { } r
                        ? r with { InInit = p.InInit } : p).ToImmutableArray(),
                Calculated = v.Entity.Calculated.Concat(calculated).ToImmutableArray(),
                Collections = v.Entity.Collections.Select(c => root.Entity.Collections.FirstOrDefault(r => r.Nav == c.Nav)
                    is { } r ? c with { InverseFk = r.InverseFk } : c).ToImmutableArray(),
            },
        };
    }

    /// <summary>
    /// Drop follow-on findings for redeclared navigations and mapped embedded containers already refused by ORMLITE055,
    /// and for the write marks ORMLITE055 refuses on a variant's own property: its [Version], its key (see
    /// <see cref="Unmarked"/>) and its generated key. The root owns a family's write marks, so the refusal is the one
    /// finding of such a mark. A variant's own non-key [DatabaseGenerated] is no root mark either (it is invalid on a root
    /// too) and stays for the generic ORMLITE041.
    /// </summary>
    private static Variant Stripped(Root root, Variant v)
    {
        var redeclared = Redeclared(root.Entity, v);
        var refusedContainers = v.Entity.Unmapped.Select(u => u.Property)
            .Where(name => redeclared.Contains(name)
                && root.Entity.Props.Any(p => p.Embedded?.Container == name))
            .ToImmutableArray();
        return v with
        {
            Entity = v.Entity with
            {
                Props = v.Entity.Props.Select(p => root.Entity.Props.Any(r => r.Name == p.Name) ? p
                    : Unmarked(p with { Version = false, Generated = p.Generated && !p.IsKey },
                        v.Overrides.Contains(p.Name))).ToImmutableArray(),
                Relations = v.Entity.Relations.Where(r => !redeclared.Contains(r.Nav)).ToImmutableArray(),
                Collections = v.Entity.Collections.Where(c => !redeclared.Contains(c.Nav)).ToImmutableArray(),
                ManyToMany = v.Entity.ManyToMany.Where(m => !redeclared.Contains(m.Nav)).ToImmutableArray(),
                Unmapped = v.Entity.Unmapped.Where(u => !refusedContainers.Contains(u.Property)).ToImmutableArray(),
                ExcludedMembers = v.Entity.ExcludedMembers.Union(refusedContainers, StringComparer.Ordinal)
                    .ToImmutableArray(),
            },
        };
    }

    /// <summary>
    /// A property the variant declares itself without its key marks: ORMLITE055 has refused them, and the root's key is the
    /// key of every row, so a second key on the variant's entity or on the root's union copy of it would only add findings
    /// (the part is nullable, a second key) that name no cause. An override is the root's member and keeps what it has.
    /// </summary>
    private static OrmGenerator.Prop Unmarked(OrmGenerator.Prop p, bool overridden) => overridden ? p
        : p with { IsKey = false, KeyOrder = 0, KeyByName = false };

    private static List<OrmGenerator.Prop> Union(Root root, List<Variant> members)
    {
        var union = root.Entity.Props.ToList();
        foreach (var v in members)
            union.AddRange(v.Entity.Props.Where(p => root.Entity.Props.All(r => r.Name != p.Name))
                .Select(p => p with { Nullable = true, Variant = v.Entity.Full, Version = false, Generated = false }));
        return union;
    }

    private static IEnumerable<MappingIssue> IssuesOf(Root root, List<Variant> own, List<Variant> members,
        List<OrmGenerator.Prop> union)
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
        foreach (var e in members.Select(v => v.Entity).Prepend(root.Entity).Where(e => Combined(e, root.Entity)))
            yield return Unsupported(e, "declares [SoftDelete], a [ForeignKey] or a one-to-one, which a family does "
                + "not support");
        foreach (var v in members)
            foreach (var member in Redeclared(root.Entity, v).OrderBy(n => n, StringComparer.Ordinal))
                yield return Unsupported(v.Entity, "declares '" + member + "' again, which its root '" + name
                    + "' already maps or declares. A variant only adds members of its own: remove '" + member
                    + "' from the variant, or give it another name");
        foreach (var v in own)
            foreach (var member in Remapped(root.Entity, v).OrderBy(n => n, StringComparer.Ordinal))
                yield return Unsupported(v.Entity, "maps '" + member + "' otherwise than its root '" + name + "'. An "
                    + "override is the root's member and keeps the root's mapping: declare the mapping on the root "
                    + "alone, and mark the override [NotAColumn] only where the root's member is one");
        foreach (var v in members)
            foreach (var field in v.Entity.Calculated
                         .Where(c => root.Entity.Calculated.All(r => r.Property.Name != c.Property.Name)))
                yield return Unsupported(v.Entity, "declares the calculated field '" + field.Property.Name + "' of its "
                    + "own. The root reads every row of the family and has no such field: declare it on the root");
        foreach (var v in members.Where(v => v.Entity.ManyToMany.Any(m => root.Entity.ManyToMany.All(r => r.Nav != m.Nav))))
            yield return Unsupported(v.Entity, "declares a [ManyToMany] of its own. A variant has no table of its own, "
                + "so the link table would never be created: declare the many-to-many on the root");
        foreach (var v in members)
            foreach (var key in v.Entity.Props.Where(p => p.IsKey && root.Entity.Props.All(r => r.Name != p.Name)))
                yield return Unsupported(v.Entity, key.Generated
                    ? "has a key of its own, '" + key.Name + "', marked [DatabaseGenerated]. The root's key, and whether "
                        + "the database generates it, is that of every row of the family: declare [Key, DatabaseGenerated] "
                        + "on the root '" + name + "', or drop both"
                    : "has a key of its own, '" + key.Name + "'. The root's key is the key of every row of the family: "
                        + "drop the [Key], or rename the property if the name Id makes it a key");
        foreach (var v in members)
            foreach (var version in v.Entity.Props.Where(p => p.Version && root.Entity.Props.All(r => r.Name != p.Name)))
                yield return Unsupported(v.Entity, "declares the [Version] '" + version.Name + "' of its own. A row "
                    + "version belongs to every row of the family's one table, and a variant has no table of its own: "
                    + (root.Entity.Props.FirstOrDefault(r => r.Version) is { } rooted
                        ? "the root '" + name + "' already has its [Version] '" + rooted.Name + "' (a second one is "
                            + "ORMLITE042), so remove [Version] from the variant"
                        : "declare [Version] on the root '" + name + "'"));
        foreach (var v in members)
            foreach (var bag in v.Entity.Props.Where(p => CustomFieldsBinding.IsCustom(p)
                         && root.Entity.Props.All(r => r.Name != p.Name)))
                yield return Unsupported(v.Entity, "declares the CustomFields property '" + bag.Name + "' of its own. A "
                    + "variant's own columns are nullable and its row would leave the bag NULL where every row of the family's "
                    + "table must hold one (the column is NOT NULL): declare the CustomFields property on the root '" + name
                    + "', where every variant reads and writes it");
        foreach (var v in members.Where(v => v.OwnIndex))
            yield return Unsupported(v.Entity, "declares an [Index] of its own. A variant has no table of its own, so "
                + "the index would never be created: declare it on the root");
        foreach (var twice in union.GroupBy(p => p.Name, StringComparer.Ordinal)
                     .Where(g => g.Select(p => p.Column).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' has more than one variant property '" + twice.Key + "' on "
                + "different columns (" + string.Join(", ", twice.Select(p => p.Column)) + "); a property name maps one "
                + "column across the family, so rename one property");
        foreach (var column in Occupied(root, union).GroupBy(c => c, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
            yield return Issue(root.Entity, "'" + name + "' maps column '" + column.Key + "' more than once across "
                + "its root, its variants, its calculated fields' read aliases and its discriminator; rename one with "
                + "[Column]");
    }

    /// <summary>
    /// Every name the family's one table is read and written under: each column of the union, each read alias of the
    /// root's calculated fields (a variant inherits them, and declares none of its own) and the discriminator. They share
    /// one name space, compared as the databases do, case-insensitively; a projected name goes here and nowhere else.
    /// </summary>
    private static IEnumerable<string> Occupied(Root root, List<OrmGenerator.Prop> union) =>
        union.Select(p => p.Column).Concat(root.Entity.Calculated.Select(c => c.Property.Column)).Append(root.Column);

    /// <summary>
    /// What a member declares that a family cannot honour: soft delete (a variant's own delete and its queries would not
    /// see the root's), and a [ForeignKey] or one-to-one, whose constraint would point at or from a variant that owns no
    /// table. A variant inherits the root's declarations; only its own are reported on it.
    /// </summary>
    private static bool Combined(Entity e, Entity root) => e.Soft is not null
        || e.ForeignKeyIntents.Any(f => ReferenceEquals(e, root) || root.ForeignKeyIntents.All(r => r.Navigation != f.Navigation))
        || e.OneToOneIntents.Any(o => ReferenceEquals(e, root) || root.OneToOneIntents.All(r => r.Navigation != o.Navigation));

    private static MappingIssue Unsupported(Entity e, string what) =>
        new(UnsupportedId, "'" + e.Type + "' is part of a single-table family and " + what + ".", e.Location!);

    /// <summary>The family with each variant's class name token after the generator disambiguated shared names.</summary>
    internal static Family Renamed(Family family, Func<string, string> token) => family with
    {
        Members = family.Members.Select(m => m with { Type = token(m.Full) is { Length: > 0 } t ? t : m.Type })
            .ToImmutableArray(),
    };

    private static MappingIssue Issue(Entity e, string message) =>
        new(Id, message + ".", e.Location!);
}
