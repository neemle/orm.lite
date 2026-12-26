namespace Neemle.OrmLite.Tests.Unit.SingleTable;

internal static class GeneratedTokenFixtures
{
    private const string Lists = "using System.Collections.Generic; ";

    private const string Limits = "[RelationLoadLimits(MaxDepth = 3, MaxPaths = 8, MaxNodes = 100, MaxRoots = 10, "
        + "MaxRelatedRows = 1000, MaxStatements = 20)] ";

    private const string Restrict = "Neemle.OrmLite.Nodes.ReferentialAction.Restrict";

    private const string NullableLoaders =
        "[Table(\"n_lefts\")] public class Left { public Guid Id { get; set; } } "
        + "[Table(\"n_mids\")] public class Mid { public Guid Id { get; set; } } "
        + "[Table(\"n_codes\")] public class CodeEntry { [Key] public string Value { get; set; } = \"\"; } "
        + "[Table(\"n_items\")] public class Item { public Guid Id { get; set; } "
        + "public Guid? LeftId { get; set; } [Reference(\"LeftId\")] public Left? Left { get; set; } "
        + "public Guid MidId { get; set; } [Reference(\"MidId\")] public Mid? Mid { get; set; } "
        + "public string? CodeValue { get; set; } [Reference(\"CodeValue\")] public CodeEntry? Code { get; set; } }";

    private const string DeclaredPolicy = Lists
        + Limits + "[Table(\"p_posts\")] public class Post { public Guid Id { get; set; } "
        + "public Guid AuthorId { get; set; } "
        + "[Reference(\"AuthorId\")] [RelationLoad(RelationLoadMode.Eager)] public Author? Author { get; set; } "
        + "[Reference(\"PostId\")] [RelationLoad(RelationLoadMode.Explicit)] "
        + "public List<Comment> Comments { get; set; } = new(); "
        + "[ManyToMany(\"p_post_tags\", \"post_id\", \"tag_id\")] [RelationLoad(RelationLoadMode.Lazy)] "
        + "public List<Tag> Tags { get; set; } = new(); } "
        + "[Table(\"p_authors\")] public class Author { public Guid Id { get; set; } } "
        + "[Table(\"p_comments\")] public class Comment { public Guid Id { get; set; } public Guid PostId { get; set; } } "
        + "[Table(\"p_tags\")] public class Tag { public Guid Id { get; set; } }";

    private const string Mixed = Lists
        + Limits + "[Table(\"m_posts\")] public class Post { public Guid Id { get; set; } "
        + "public Guid AuthorId { get; set; } "
        + "[Reference(\"AuthorId\")] [RelationLoad(RelationLoadMode.Eager)] public Author? Author { get; set; } } "
        + "[Table(\"m_authors\")] public class Author { public Guid Id { get; set; } "
        + "[Reference(\"OwnerId\")] [ForeignKey(\"fk_m_items\", " + Restrict + ")] "
        + "public List<Item> Items { get; set; } = new(); } "
        + "[Table(\"m_items\")] public class Item { public Guid Id { get; set; } public Guid OwnerId { get; set; } } ";

    private const string QuotedColumns =
        "[Table(\"u_heads\")] public class Head { [Key, Column(\"head\\\"\\\\id\\U0001D518\")] "
        + "public int Id { get; set; } [InverseOneToOne(\"Head\")] public Tail? Tail { get; set; } } "
        + "[Table(\"u_tails\")] public class Tail { [Key] public int Id { get; set; } "
        + "[Column(\"head\\\"\\\\ref\\U0001D518\")] public int? HeadId { get; set; } "
        + "[OneToOne(\"HeadId\", \"Tail\")] [OneToOneUnique(\"uq_u_tail\")] "
        + "[ForeignKey(\"fk_u_tail\", " + Restrict + ")] public Head? Head { get; set; } }";

    private const string ReservedNames =
        "[Table(\"r_tokens\")] public class Tokens { public Guid Id { get; set; } "
        + "public string __GraphSaveTokens { get; set; } = \"\"; } "
        + "[Table(\"r_binds\")] public class BindOrphan0 { public Guid Id { get; set; } } "
        + "[Table(\"r_registers\")] public class RegisterOrphanEntities0 { public Guid Id { get; set; } }";

    private const string PhaseParent = Lists
        + "[Table(\"x_phases\")] public class InitOrphanPhase0 { public Guid Id { get; set; } "
        + "[Reference(\"OwnerId\")] [ForeignKey(\"fk_x_phases\", " + Restrict + ")] "
        + "public List<PhaseItem> Items { get; set; } = new(); } "
        + "[Table(\"x_phase_items\")] public class PhaseItem { public Guid Id { get; set; } "
        + "public Guid OwnerId { get; set; } } ";

    private static string Head(int i) =>
        "[Table(\"heads" + i + "\")] public class Head" + i + " { [Key] public int Id { get; set; } "
        + "[InverseOneToOne(\"Head\")] public Tail" + i + "? Tail { get; set; } } ";

    private static string Tail(string name, int head, string inverse) =>
        "[Table(\"t_" + name.ToLowerInvariant() + "\")] public class " + name + " { [Key] public int Id { get; set; } "
        + "public int? HeadId { get; set; } [OneToOne(\"HeadId\", \"" + inverse + "\")] "
        + "[OneToOneUnique(\"uq_" + name.ToLowerInvariant() + "\")] "
        + "[ForeignKey(\"fk_" + name.ToLowerInvariant() + "\", " + Restrict + ")] "
        + "public Head" + head + "? Head { get; set; } } ";

    private static string Pairs(int pairs) => string.Concat(Enumerable.Range(0, pairs)
        .Select(i => Head(i) + Tail("Tail" + i, i, "Tail")));

    private static string Triple() =>
        "[Table(\"heads_shared\")] public class Head100 { [Key] public int Id { get; set; } "
        + "[InverseOneToOne(\"Head\")] public Left100? Left { get; set; } "
        + "[InverseOneToOne(\"Head\")] public Right100? Right { get; set; } } "
        + Tail("Left100", 100, "Left") + Tail("Right100", 100, "Right");

    private static string Collections(int collections)
    {
        var numbers = Enumerable.Range(0, collections).ToArray();
        return Lists + "[Table(\"c_hubs\")] public class Hub { public Guid Id { get; set; } "
            + string.Concat(numbers.Select(i => "[Reference(\"Owner" + i + "Id\")] "
                + "[ForeignKey(\"fk_c_" + i + "\", " + Restrict + ")] "
                + "public List<Spoke> Spokes" + i + " { get; set; } = new(); "))
            + "} [Table(\"c_spokes\")] public class Spoke { public Guid Id { get; set; } "
            + string.Concat(numbers.Select(i => "public Guid Owner" + i + "Id { get; set; } ")) + "}";
    }

    internal static readonly SortedDictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["one-to-one-20-statements"] = Pairs(9),
        ["one-to-one-21-statements"] = Pairs(8) + Triple(),
        ["one-to-one-quoted-columns"] = QuotedColumns,
        ["orphan-20-statements"] = Pairs(8),
        ["orphan-21-collections"] = Collections(21),
        ["orphan-21-statements"] = PhaseParent + Pairs(8),
        ["policy-declared"] = DeclaredPolicy,
        ["policy-mixed"] = Mixed + Pairs(1),
        ["policy-nullable-loaders"] = NullableLoaders,
        ["reserved-names"] = ReservedNames,
    };
}
