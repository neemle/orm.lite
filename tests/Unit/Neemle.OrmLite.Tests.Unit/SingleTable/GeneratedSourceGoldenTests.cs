using System.Security.Cryptography;
using System.Text;
using Neemle.OrmLite.Tests.Unit.Gates;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-516, ORML-517 and ORML-518 change how src/Generator reads and rewrites a family, and none may change the code
// it generates for a declaration that was valid before (Architecture Decision 0e5edb0e v1, AC3 of each item). The
// golden is the SHA-256 and the length of the generated source of each fixture below, recorded from origin/main
// BEFORE the changes (generated-source-golden.txt, one line per fixture: name, hash, length): a family of 80 variants
// and smaller ones, valid families that own the root's marks, a wide entity, many entities, an entity with a
// collection and a one-to-one pair.
public sealed class GeneratedSourceGoldenTests
{
    private const string GoldenFile = "generated-source-golden.txt";

    private const string Root =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } ";

    internal static string Family(int variants, bool column) => Root + string.Concat(Enumerable.Range(0, variants)
        .Select(i => "[Variant(\"v" + i + "\")] public sealed class V" + i + " : R { "
            + (column ? "public string C" + i + " { get; set; } = \"\"; " : "") + "} "));

    internal static string Columns(int columns) => "[Table(\"wide\")] public class W { public Guid Id { get; set; } "
        + string.Concat(Enumerable.Range(0, columns)
            .Select(i => "public string C" + i + " { get; set; } = \"\"; ")) + "}";

    internal static string Entities(int entities) => string.Concat(Enumerable.Range(0, entities).Select(i =>
        "[Table(\"t" + i + "\")] public class E" + i + " { public Guid Id { get; set; } } "));

    // A one-to-one pair makes the generator lay the whole document out again, and a document with a family in it too.
    private const string OneToOne =
        "[Table(\"owners\")] public class Owner { [Key] public int Id { get; set; } "
        + "[InverseOneToOne(\"Owner\")] public Row? Row { get; set; } } "
        + "[Table(\"rows\")] public class Row { [Key] public int Id { get; set; } public int? OwnerId { get; set; } "
        + "[OneToOne(\"OwnerId\", \"Row\")] [OneToOneUnique(\"uq_rows_owner\")] "
        + "[ForeignKey(\"fk_rows_owner\", Neemle.OrmLite.Nodes.ReferentialAction.Restrict)] "
        + "public Owner? Owner { get; set; } }";

    private const string KeyAndVersion =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { "
        + "[Key, DatabaseGenerated] public long Id { get; set; } [Version] public long Rev { get; set; } } "
        + "[Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } "
        + "[Variant(\"b\")] public sealed class B : R { public int Num { get; set; } }";

    private const string CompositeKey =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key(Order = 2)] public int No { get; set; } "
        + "[Key(Order = 1)] public Guid Tenant { get; set; } } "
        + "[Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } "
        + "[Variant(\"b\")] public sealed class B : R { public int N { get; set; } }";

    private const string PlainOverride =
        "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } "
        + "[NotAColumn] public virtual long Rev { get; set; } } "
        + "[Variant(\"a\")] public sealed class A : R { public override long Rev { get; set; } "
        + "public string Own { get; set; } = \"\"; }";

    private const string WithCollection =
        "using System.Collections.Generic; [Table(\"g_owners\")] public class Owner { public Guid Id { get; set; } "
        + "[Reference(\"OwnerId\")] public List<Item> Items { get; set; } = new(); } "
        + "[Table(\"g_items\")] public class Item { public Guid Id { get; set; } public Guid OwnerId { get; set; } }";

    private static readonly SortedDictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["one-to-one-pair"] = OneToOne,
        ["family-beside-one-to-one"] = Family(3, true) + OneToOne,
        ["family-80-variants"] = Family(80, false),
        ["family-80-variants-one-column-each"] = Family(80, true),
        ["family-3-variants-one-column-each"] = Family(3, true),
        ["family-root-key-and-version"] = KeyAndVersion,
        ["family-composite-key"] = CompositeKey,
        ["family-plain-override"] = PlainOverride,
        ["entity-20-columns"] = Columns(20),
        ["entities-30"] = Entities(30),
        ["entity-with-collection"] = WithCollection,
        ["family-80-variants-one-column-each-beside-one-to-one"] = Family(80, true) + OneToOne,
    };

    // The one-to-one pass lays the whole document out again; a wide entity beside the pair must not change that. The
    // descriptor of N columns is N + 2 calls, so 62 to 65 are the sizes around the 64 links an earlier change cut at.
    private static readonly int[] WideBesidePair = [62, 63, 64, 65, 100, 200];

    internal static IReadOnlyDictionary<string, string> Fixtures => Sources;

    static GeneratedSourceGoldenTests()
    {
        foreach (var columns in WideBesidePair)
            Sources["columns-" + columns.ToString("D3") + "-beside-one-to-one"] = OneToOne + " " + Columns(columns);
    }

    internal static string Describe(string source)
    {
        // GeneratorRun names its compilation, so the generated source (which names its schema by it, and wraps its
        // lines by that name's length) is the same in every run; MappingGenerator numbers its compilations.
        return DescribeGenerated(GeneratorRun.Generated(source));
    }

    internal static string DescribeGenerated(string generated)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(generated))) + "\t" + generated.Length;
    }

    private static string[] Recorded() => File.ReadAllLines(Path.Combine(GeneratorRoslynParseCensusTests.Root(),
            "tests", "Unit", "Neemle.OrmLite.Tests.Unit", "SingleTable", GoldenFile))
        .Where(l => l.Length > 0 && !l.StartsWith('#')).ToArray();

    public static IEnumerable<object[]> Names() => Sources.Keys.Select(name => new object[] { name });

    [Theory(DisplayName = "the generated source of a fixture is byte-identical to origin/main before ORML-516 to 518")]
    [MemberData(nameof(Names))]
    public void Generated_source_is_unchanged(string name)
    {
        var recorded = Recorded().Single(line => line.StartsWith(name + "\t", StringComparison.Ordinal));

        Assert.Equal(recorded, name + "\t" + Describe(Sources[name]));
    }

    [Fact(DisplayName = "every line of the golden names a fixture and every fixture has its line")]
    public void The_golden_and_the_fixtures_match() =>
        Assert.Equal(Sources.Keys.Order(StringComparer.Ordinal), Recorded().Select(line => line.Split('\t')[0]));
}
