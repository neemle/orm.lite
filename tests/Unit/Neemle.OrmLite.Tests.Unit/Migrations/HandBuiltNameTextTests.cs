using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-399 (F6-B7, section 803 FULL): a name a hand-built node holds, declared or only looked up, is held to what a
// SQL name can carry (the shared TextDefects through NameRules.Text) by DdlCompiler.Check, so Validate refuses it as
// Compile does, with the member named by the node and the kind of the name. Validate never serializes, so the SQL
// writer backstop could not be what it relied on.
public sealed class HandBuiltNameTextTests
{
    private static readonly ColumnDef Id = new("id", new TypeRef(ColumnType.Int64), false, true);

    private static readonly Dictionary<string, (Func<string, Node> Build, string Member)> Cases = new()
    {
        ["DropTable"] = (n => new DropTable(n), "DropTable.table"),
        ["DropColumn table"] = (n => new DropColumn(n, "c"), "DropColumn.table"),
        ["DropColumn column"] = (n => new DropColumn("t", n), "DropColumn.column"),
        ["RenameColumn table"] = (n => new RenameColumn(n, "f", "t"), "RenameColumn.table"),
        ["RenameColumn from"] = (n => new RenameColumn("t", n, "to"), "RenameColumn.column"),
        ["RenameColumn to"] = (n => new RenameColumn("t", "from", n), "RenameColumn.column"),
        ["RenameTable from"] = (n => new RenameTable(n, "to"), "RenameTable.table"),
        ["RenameTable to"] = (n => new RenameTable("from", n), "RenameTable.table"),
        ["AddColumn table"] = (n => new AddColumn(n, Id), "AddColumn.table"),
        ["DropIndex"] = (n => new DropIndex(n), "DropIndex.index"),
        ["DropView"] = (n => new DropView(n), "DropView.view"),
        ["DropSequence"] = (n => new DropSequence(n), "DropSequence.sequence"),
        ["CreateSequence"] = (n => new CreateSequence(n), "CreateSequence.sequence"),
        ["DropForeignKey table"] = (n => new DropForeignKey("fk", n), "DropForeignKey.table"),
        ["DropConstraint table"] = (n => new DropConstraint(n, "ck"), "DropConstraint.table"),
        ["AddConstraint table"] = (n => AddUniqueOn(n), "AddConstraint.table"),
        ["DropTrigger table"] = (n => new DropTrigger(n, "tg"), "DropTrigger.table"),
        ["DropTrigger trigger"] = (n => new DropTrigger("t", n), "DropTrigger.trigger"),
        ["DropFunction"] = (n => new DropFunction(n), "DropFunction.function"),
        ["CreateTable"] = (n => new CreateTable(n, NodeList.Of([Id])), "CreateTable.table"),
        ["CreateTable column"] = (n => new CreateTable("t", NodeList.Of([Id with { Column = n }])), "ColumnDef.column"),
        ["CreateIndex table"] = (n => CreateIndexOn(n), "CreateIndex.table"),
    };

    public static TheoryData<string, string> Refused
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var label in Cases.Keys)
                foreach (var name in new[] { "a\0b", "a\uD800b", "\0" })
                    data.Add(label, name);
            return data;
        }
    }

    // A lone surrogate does not survive an attribute argument (it reads back as U+FFFD), so it comes as theory data.
    public static TheoryData<string> Defects => ["a\0b", "a\uD800b"];

    public static TheoryData<string> Labels
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var label in Cases.Keys) data.Add(label);
            return data;
        }
    }

    private static CreateIndex CreateIndexOn(string table) =>
        new("ix", table, NodeList.Of([new ColumnRef("c")]));

    private static AddConstraint AddUniqueOn(string table) =>
        new(table, new UniqueDef("uq", NodeList.Of([new ColumnRef("c")])));

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    [Theory(DisplayName = "Validate and Compile refuse a name with a NUL or lone surrogate by node and kind")]
    [MemberData(nameof(Refused))]
    public void A_defective_name_is_refused_by_validate_and_compile(string label, string name)
    {
        var (build, member) = Cases[label];
        var node = build(name);

        foreach (var provider in Providers)
        {
            var validate = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider));
            var compile = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider));

            Assert.Equal(member, validate.ParamName);
            Assert.Equal(member, compile.ParamName);
            Assert.DoesNotContain('\0', validate.Message);
        }
    }

    [Theory(DisplayName = "a well-formed name (quotes, a surrogate pair, 63 bytes) passes Validate")]
    [MemberData(nameof(Labels))]
    public void A_well_formed_name_passes(string label)
    {
        foreach (var name in new[] { "a\"b", "a😀b", new string('n', 63) })
            foreach (var provider in Providers)
            {
                var node = Cases[label].Build(name);
                // SQLite has no sequences or stored functions: its capability refusal comes after the name check.
                try { DdlCompiler.Validate(node, provider); }
                catch (CapabilityNotSupportedException) when (provider == SqliteProvider.Instance) { }
            }
    }

    [Fact(DisplayName = "the text rule comes before the length rule: a NUL name over 63 bytes is an ArgumentException")]
    public void The_text_rule_comes_first()
    {
        var name = new string('n', 70) + "\0";
        Node[] nodes = [new CreateTable(name, NodeList.Of([Id])), new RenameTable(name, "to"), new DropSequence(name)];

        foreach (var node in nodes)
        {
            var refusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            Assert.Contains(".", refusal.ParamName, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "a looked-up name over 63 bytes is refused as a declared one is, and SQLite states no limit")]
    public void A_looked_up_name_is_held_to_the_limit()
    {
        var name = new string('n', 64);
        Node[] nodes = [new DropTable(name), new DropIndex(name), new CreateTable(name, NodeList.Of([Id]))];

        foreach (var node in nodes)
        {
            Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }

        DdlCompiler.Validate(new DropTable(name[1..]), PostgresProvider.Instance);
        DdlCompiler.Validate(new DropIndex(name[1..]), PostgresProvider.Instance);
    }

    [Theory(DisplayName = "a hand-built PgComment addressing a defective table or column is refused by Validate")]
    [MemberData(nameof(Defects))]
    public void A_pg_comment_subject_is_refused_by_validate(string name)
    {
        Node[] subjects = [new TableRef(name), new ColumnRef(name, new TableRef("docs"))];

        foreach (var subject in subjects)
        {
            var node = new PgComment("TABLE", subject, null, new StringLit("x"));

            Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, PostgresProvider.Instance));
        }
    }

    [Fact(DisplayName = "MigrationBuilder.Add does not check; Render refuses the node by the same member")]
    public void Add_defers_the_refusal_to_render()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).Add(new DropTable("a\0b"));

        var refusal = Assert.ThrowsAny<ArgumentException>(() => builder.Render(PostgresProvider.Instance));

        Assert.Equal("DropTable.table", refusal.ParamName);
    }
}
