using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// Probe branch only, never merged. Each Probe test states the correct behaviour, so a failure confirms the candidate.
// Each Observe test always fails and prints what the generators do today with one input.
public sealed class ProbeTests
{
    private static (List<string> InputErrors, List<string> Diagnostics, List<string> OutputErrors, string Text) Run(
        string source)
    {
        var compilation = IndexRun.Compilation(source);
        var driver = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()],
                [], optionsProvider: IndexRun.Options())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = driver.GetRunResult();
        static List<string> Errors(Compilation c) => c.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(IndexRun.Line).ToList();
        var input = Errors(compilation);
        return (input, run.Diagnostics.Select(IndexRun.Line).ToList(), Errors(output).Except(input).ToList(),
            string.Join("\n", run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString())));
    }

    private static string Dump(string source)
    {
        var run = Run(source);
        var lines = run.Text.Split('\n').Where(l => l.Contains(".Index(", StringComparison.Ordinal)
            || l.Contains("SoftDelete(", StringComparison.Ordinal) || l.Contains(".Property(", StringComparison.Ordinal)
            || l.Contains("Contribution", StringComparison.Ordinal)
            || l.Contains("OneToOne", StringComparison.Ordinal) || l.Contains(".Owners(", StringComparison.Ordinal));
        return "\nSOURCE " + source + "\nINPUT " + string.Join("\n      ", run.InputErrors)
            + "\nGEN   " + string.Join("\n      ", run.Diagnostics)
            + "\nOUT   " + string.Join("\n      ", run.OutputErrors)
            + "\nTEXT  " + string.Join("\n      ", lines.Select(l => l.Trim()));
    }

    private const string Team = "[Table(\"team\")] public class Team { public Guid Id { get; set; } }\n";

    [Fact]
    public void P1_a_single_invalid_relation_load_mode_is_reported()
    {
        var run = Run(IndexRun.Usings + Team + "[Table(\"user_account\")] public class UserAccount { "
            + "public Guid Id { get; set; } public Guid TeamId { get; set; } "
            + "[RelationLoad((RelationLoadMode)7)] public Team? Team { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.Contains(run.Diagnostics, d => d.Contains("ORMLITE037", StringComparison.Ordinal));
    }

    [Fact]
    public void P1_control_the_same_mode_beside_limits_is_reported()
    {
        var run = Run(IndexRun.Usings + Team + "[RelationLoadLimits(MaxDepth = 1, MaxPaths = 2, MaxNodes = 3, "
            + "MaxRoots = 4, MaxRelatedRows = 5, MaxStatements = 6)] [Table(\"user_account\")] public class UserAccount { "
            + "public Guid Id { get; set; } public Guid TeamId { get; set; } "
            + "[RelationLoad((RelationLoadMode)7)] public Team? Team { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.Contains(run.Diagnostics, d => d.Contains("ORMLITE037", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Owners = null!")]
    [InlineData("Pinned = null!")]
    [InlineData("StatusColumns = null!")]
    [InlineData("Unversioned = null!")]
    [InlineData("Owners = new string[0]")]
    [InlineData("Owners = new string[] { null! }")]
    [InlineData("Pinned = new string[] { null! }")]
    [InlineData("StatusColumns = new string[] { null! }")]
    [InlineData("Unversioned = new string[] { null! }")]
    public void P2_a_null_soft_delete_list_does_not_crash_the_generator(string argument)
    {
        var run = Run(IndexRun.Usings + "[SoftDelete(Tenant = SoftDeleteAttribute.Platform, " + argument + ")] "
            + "[Table(\"note\")] public class Note { public Guid Id { get; set; } public DateTime? DeletedAt { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.DoesNotContain(run.Diagnostics, d => d.Contains("CS8785", StringComparison.Ordinal)
            || d.Contains("ORMLITE031", StringComparison.Ordinal));
        Assert.Contains("SoftDelete(", run.Text, StringComparison.Ordinal);
    }

    private static string Migration(string usings, string body, string extra = "") =>
        "using Neemle.OrmLite;\n" + usings + "namespace Fixture;\n" + extra
        + "[Migration(\"1\", Reversibility.Reversible)] public class M : Migration "
        + "{ public override void Up(MigrationBuilder b) { " + body + " } }";

    [Theory]
    [InlineData("", "b.Add(SoftDeleteColumnDdl.Up(\"t\", \"1\"));")]
    [InlineData("", "b.Add(Neemle.OrmLite.SoftDeleteColumnDdl.Up(\"t\", \"1\"));")]
    [InlineData("", "b.Add(global::Neemle.OrmLite.SoftDeleteColumnDdl.Up(\"t\", \"1\"));")]
    [InlineData("using Ddl = Neemle.OrmLite.SoftDeleteColumnDdl;\n", "b.Add(Ddl.Up(\"t\", \"1\"));")]
    [InlineData("using static Neemle.OrmLite.SoftDeleteColumnDdl;\n", "b.Add(Up(\"t\", \"1\"));")]
    public void P3_the_genuine_helper_is_reversible_however_it_is_named(string usings, string body)
    {
        var run = Run(Migration(usings, body));
        Assert.Empty(run.InputErrors);
        Assert.Empty(run.Diagnostics);
    }

    [Fact]
    public void P3_a_consumer_type_of_a_helper_name_is_not_taken_as_reversible()
    {
        var run = Run(Migration("", "b.Add(SoftDeleteColumnDdl.Up());",
            "public static class SoftDeleteColumnDdl { public static Neemle.OrmLite.Nodes.Node Up() => null!; }\n"));
        Assert.Empty(run.InputErrors);
        Assert.Contains(run.Diagnostics, d => d.Contains("ORMLITE017", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("public class Box<T> { public class Label { public string Text { get; set; } = \"\"; } }\n",
        "Box<int>.Label")]
    [InlineData("public class Box<T> { public enum Kind { One } }\n", "Box<int>.Kind")]
    public void P4_a_json_column_of_a_type_nested_in_a_generic_type_compiles(string declaration, string type)
    {
        var run = Run(IndexRun.Usings + declaration + "[Table(\"note\")] public class Note { "
            + "public Guid Id { get; set; } [JsonColumn] public " + type + "? Payload { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.Empty(run.OutputErrors);
    }

    [Theory]
    [InlineData("int", "long")]
    [InlineData("int", "double")]
    [InlineData("int", "decimal")]
    [InlineData("long", "decimal")]
    public void P5_a_collection_whose_inverse_key_is_wider_than_the_key_compiles(string key, string inverse)
    {
        var run = Run(IndexRun.Usings + "[Table(\"team\")] public class Team { public " + key + " Id { get; set; } "
            + "public List<Player> Players { get; set; } = new(); }\n"
            + "[Table(\"player\")] public class Player { public Guid Id { get; set; } public " + inverse
            + " TeamId { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.Empty(run.OutputErrors);
    }

    [Theory]
    [InlineData("@event")]
    [InlineData("@class")]
    public void P6_a_navigation_named_by_a_keyword_compiles(string name)
    {
        var run = Run(IndexRun.Usings + Team + "[Table(\"user_account\")] public class UserAccount { "
            + "public Guid Id { get; set; } public Guid? OwnerId { get; set; } [Reference(\"OwnerId\")] public Team? "
            + name + " { get; set; } }");
        Assert.Empty(run.InputErrors);
        Assert.Empty(run.OutputErrors);
    }

    [Fact]
    public void Observe_migration_attributes() => Assert.Fail(
        Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration] public class M : Migration "
            + "{ public override void Up(MigrationBuilder b) { } }")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(\"1\", \"Reversible\")] public class M : Migration "
            + "{ public override void Up(MigrationBuilder b) { } }")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(\"1\", null)] public class M : Migration "
            + "{ public override void Up(MigrationBuilder b) { } }")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(null!, Reversibility.Reversible)] "
            + "public class M : Migration { public override void Up(MigrationBuilder b) { } }")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(\"1\", Reversibility.Reversible)] "
            + "public record struct M;")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(\"1\", Reversibility.Reversible)] "
            + "public record M;")
        + Dump("using Neemle.OrmLite;\nnamespace Fixture;\n[Migration(\"1\", Reversibility.Irreversible)] "
            + "public class M : Migration { public override void Up(MigrationBuilder b) { b.DropTable(\"t\"); "
            + "Factory().Add(1); this.Log.Add(2); new List<int>().Add(3); } "
            + "private System.Collections.Generic.List<int> Log = new(); private System.Collections.Generic.List<int> Factory() => Log; }"));

    [Fact]
    public void Observe_soft_delete_attributes() => Assert.Fail(
        Dump(IndexRun.Usings + Note("SoftDelete(\"a\", \"b\")"))
        + Dump(IndexRun.Usings + Note("SoftDelete(null!)"))
        + Dump(IndexRun.Usings + Note("SoftDelete(colum: \"x\")"))
        + Dump(IndexRun.Usings + Note("SoftDelete(1)"))
        + Dump(IndexRun.Usings + Note("SoftDelete(Owners = new[] { \"Id\", \"Id\" }, Unversioned = new[] { \"Id\" })")));

    private static string Note(string attribute) => "[" + attribute + "] [Table(\"note\")] public class Note "
        + "{ public Guid Id { get; set; } public Guid ScopeId { get; set; } public DateTime? DeletedAt { get; set; } }";

    private static string Item(string member, string onClass = "") => onClass + "[Table(\"item\")] public class Item "
        + "{ public Guid Id { get; set; } " + member + " }";

    [Fact]
    public void Observe_index_and_numeric_arguments() => Assert.Fail(
        Dump(IndexRun.Usings + Item("[Numeric(\"a\", \"b\")] public decimal Price { get; set; }"))
        + Dump(IndexRun.Usings + Item("[Numeric(null, null)] public decimal Price { get; set; }"))
        + Dump(IndexRun.Usings + Item("[Index(Nulls = null)] public int Rank { get; set; }"))
        + Dump(IndexRun.Usings + Item("[Index(Unique = null)] public int Rank { get; set; }"))
        + Dump(IndexRun.Usings + Item("public int Rank { get; set; }", "[Index((string[])null!)] "))
        + Dump(IndexRun.Usings + Item("public int Rank { get; set; }", "[Index(null!)] "))
        + Dump(IndexRun.Usings + Item("public int Rank { get; set; }", "[Index(new string[] { null! })] "))
        + Dump(IndexRun.Usings + Item("public int Rank { get; set; }", "[Index(Nope)] "))
        + Dump(IndexRun.Usings + Item("public int Rank { get; set; }", "[Index(\"Rank\", Where = null)] ")));

    [Fact]
    public void Observe_generated_text() => Assert.Fail(
        Run(IndexRun.Usings
            + "[Index(\"Rank desc nulls last\", \"lower(Code)\", Where = \"Rank >= -5 and Code = 'a''b' and Done = true and Code is not null\")] "
            + "[Table(\"parent_row\")] public class ParentRow { public Guid Id { get; set; } public int Rank { get; set; } "
            + "public string Code { get; set; } = \"\"; public bool Done { get; set; } "
            + "[RelationLoad(RelationLoadMode.Explicit)] public List<ChildRow> ChildRows { get; set; } = new(); "
            + "[OneToOne(\"TwinRowId\", \"ParentRow\"), OneToOneUnique(\"ux_parent_twin\"), ForeignKey(\"fk_parent_twin\", ReferentialAction.SetNull)] "
            + "public TwinRow? TwinRow { get; set; } public Guid? TwinRowId { get; set; } }\n"
            + "[Table(\"child_row\")] public class ChildRow { public Guid Id { get; set; } public Guid ParentRowId { get; set; } "
            + "[ForeignKey(\"fk_child_parent\", ReferentialAction.Cascade)] public ParentRow? ParentRow { get; set; } "
            + "public Guid? TwinRowId { get; set; } public TwinRow? TwinRow { get; set; } }\n"
            + "[Table(\"twin_row\")] public class TwinRow { public Guid Id { get; set; } "
            + "[InverseOneToOne(\"TwinRow\")] public ParentRow? ParentRow { get; set; } }\n"
            + "[Migration(\"2\", Reversibility.Reversible)] public class Second : Migration { public override void Up(MigrationBuilder b) { } }\n"
            + "[Migration(\"1\", Reversibility.Irreversible)] public class First : Migration { public override void Up(MigrationBuilder b) { b.DropTable(\"t\"); } }")
            .Text);

    [Fact]
    public void Observe_declarations() => Assert.Fail(
        Dump(IndexRun.Usings + Item("[OneToOne(null!, null!)] public Item? Peer { get; set; }"))
        + Dump(IndexRun.Usings + Item("[Key] private int Code { get; set; }"))
        + Dump(IndexRun.Usings + Item("[Key] public static int Code { get; set; }"))
        + Dump(IndexRun.Usings + Item("public System.Nullable<int> Rank { get; set; }"))
        + Dump(IndexRun.Usings + Item("[JsonColumn] public dynamic? Payload { get; set; } "
            + "[JsonColumn] public List<int?> Ranks { get; set; } = new(); [JsonColumn] public int[,] Grid { get; set; } = new int[0, 0];"))
        + Dump(IndexRun.Usings + Item("[RelationLoad(RelationLoadMode.Eager)] public string Code { get; set; } = \"\";"))
        + Dump(IndexRun.Usings + Item("[RelationLoad(RelationLoadMode.Eager), RelationLoad(RelationLoadMode.Lazy)] public string Code { get; set; } = \"\";")));
}
