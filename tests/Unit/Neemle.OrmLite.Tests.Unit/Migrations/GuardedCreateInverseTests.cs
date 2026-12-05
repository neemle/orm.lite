using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-509 (F3 ADR, D1): a conditional (IF NOT EXISTS) create keeps its derived inverse. CreateTable and CreateIndex
// carry no flag (the serializer always writes IF NOT EXISTS for them) and MigrationBuilder.AddColumn never passes
// false, so classing them Unknown, as ORML-277 did for a guarded AddForeignKey, would take the derived Down away from
// nearly every migration with no way to keep it. They stay Reversible with the plain inverse, and the build-time scan
// counts them reversible. The hazard that follows (a revert drops an object that the migration found already there)
// is documented in docs/migrations.md, "What a derived Down removes". These tests pin the decision so that a later
// change to it is a deliberate one. CreateSequence is the create made ownership-safe, and its tests are
// SequenceOwnershipTests (ORML-388).
public sealed class GuardedCreateInverseTests
{
    private const string Header =
        "using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private static readonly ColumnDef Id = new("id", new TypeRef(ColumnType.Int64));

    public static TheoryData<Node, Node> Creates => new()
    {
        { new CreateTable("t", NodeList.Of([Id])), new DropTable("t") },
        { new CreateIndex("i", "t", NodeList.Of([new ColumnRef("id")])), new DropIndex("i") },
        { new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Text))), new DropColumn("t", "c") },
        { new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Text)), false), new DropColumn("t", "c") },
    };

    [Theory(DisplayName = "CreateTable, CreateIndex and AddColumn, strict or not, are Reversible, and their "
        + "inverse is the plain drop")]
    [MemberData(nameof(Creates))]
    public void A_create_keeps_the_plain_inverse(Node create, Node drop)
    {
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(create));
        Assert.Equal(drop, MigrationOps.Inverse(create));
        Assert.Equal<Node[]>([drop], [.. MigrationOps.DeriveDown([create])!]);
    }

    [Fact(DisplayName = "the derived Down of the three creates runs backwards, and none of them makes a migration "
        + "Irreversible or Unknown")]
    public void The_three_creates_derive_a_down_together()
    {
        var up = new Node[]
        {
            new CreateTable("t", NodeList.Of([Id])),
            new AddColumn("t", new ColumnDef("c", new TypeRef(ColumnType.Text))),
            new CreateIndex("i", "t", NodeList.Of([new ColumnRef("id")])),
        };

        var down = MigrationOps.DeriveDown(up);

        Assert.Equal<Node[]>([new DropIndex("i"), new DropColumn("t", "c"), new DropTable("t")], [.. down!]);
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Reversible, false));
        var audit = MigrationOps.Audit(up, Reversibility.Irreversible, false);
        Assert.Equal(ReversibilityFinding.DeclaredIrreversibleButInvertible, audit);
    }

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "GuardedCreateFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
        new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static ImmutableArray<Diagnostic> Generate(string reversibility, string body) =>
        CSharpGeneratorDriver.Create(
                [new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()], [], null)
            .RunGenerators(Compile(
                $"[Migration(\"0001_m\", Reversibility.{reversibility})] public sealed class M : Migration " +
                $"{{ public override void Up(MigrationBuilder b) {body} }}"))
            .GetRunResult().Diagnostics;

    private static List<Diagnostic> Findings(ImmutableArray<Diagnostic> all) =>
        all.Where(d => d.Id == "ORMLITE017").ToList();

    [Theory(DisplayName = "the build-time scan counts CreateTable, AddColumn and CreateIndex as reversible: a "
        + "Reversible declaration agrees, an Irreversible one is reported as having an automatic inverse")]
    [InlineData("b.CreateTable(\"t\", t => t.Column(\"id\", ColumnType.Int64));")]
    [InlineData("b.AddColumn(\"t\", \"c\", ColumnType.Text);")]
    [InlineData("b.CreateIndex(\"i\", \"t\", \"id\");")]
    public void The_scan_counts_the_creates_reversible(string call)
    {
        Assert.Empty(Findings(Generate("Reversible", "{ " + call + " }")));

        var found = Assert.Single(Findings(Generate("Irreversible", "{ " + call + " }")));
        Assert.Contains(
            "every operation of its Up has an automatic inverse", found.GetMessage(), StringComparison.Ordinal);
    }
}
