using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresLongNameWitnessTests
{
    private static readonly string Kept = new('k', 63);

    private static readonly string Cut = Kept + "z";

    private static readonly NodeList Referencing = NodeList.Of([new ColumnRef("r")]);

    private static readonly NodeList Referenced = NodeList.Of([new ColumnRef("id")]);

    private sealed record Witness(string Kind, string Setup, Node Operation, string Count);

    private static readonly Dictionary<string, Witness> Witnesses = new()
    {
        ["table"] = new(
            "table", $"CREATE TABLE \"{Kept}\"(id integer)", new DropTable(Cut),
            $"SELECT count(*) FROM pg_class WHERE relname = '{Kept}'"),
        ["column"] = new(
            "column", $"CREATE TABLE w(\"{Kept}\" integer)", new DropColumn("w", Cut),
            $"SELECT count(*) FROM pg_attribute WHERE attname = '{Kept}' AND NOT attisdropped"),
        ["index"] = new(
            "index", $"CREATE TABLE w(a integer); CREATE INDEX \"{Kept}\" ON w(a)", new DropIndex(Cut),
            $"SELECT count(*) FROM pg_class WHERE relname = '{Kept}'"),
        ["view"] = new(
            "view", $"CREATE VIEW \"{Kept}\" AS SELECT 1 AS a", new DropView(Cut),
            $"SELECT count(*) FROM pg_class WHERE relname = '{Kept}'"),
        ["function"] = new(
            "function", $"CREATE FUNCTION \"{Kept}\"() RETURNS integer LANGUAGE sql AS 'SELECT 1'",
            new DropFunction(Cut), $"SELECT count(*) FROM pg_proc WHERE proname = '{Kept}'"),
        ["constraint table"] = new(
            "table", $"CREATE TABLE \"{Kept}\"(id integer CONSTRAINT ck CHECK (id > 0))", new DropConstraint(Cut, "ck"),
            "SELECT count(*) FROM pg_constraint WHERE conname = 'ck'"),
        ["referenced table"] = new(
            "table", $"CREATE TABLE \"{Kept}\"(id integer PRIMARY KEY); CREATE TABLE w(r integer)",
            new AddForeignKey("fk", "w", Referencing, Cut, Referenced),
            "SELECT 1 - count(*) FROM pg_constraint WHERE conname = 'fk'"),
        ["converted constraint"] = new(
            "constraint",
            $"CREATE TABLE p(id integer PRIMARY KEY); CREATE TABLE w(r integer CONSTRAINT \"{Kept}\" REFERENCES p(id))",
            new ConvertForeignKeyAction(
                "w", Cut, Referencing, "p", Referenced, ReferentialAction.Cascade, ReferentialAction.NoAction,
                ReferentialAction.NoAction),
            $"SELECT count(*) FROM pg_constraint WHERE conname = '{Kept}' AND confdeltype = 'a'"),
    };

    public static TheoryData<string> Labels => [.. Witnesses.Keys];

    [SkippableTheory(DisplayName = "an over-long drop or reference name is refused before any statement and the object "
        + "with the 63-byte name is untouched on PostgreSQL")]
    [MemberData(nameof(Labels))]
    public async Task An_over_long_name_touches_nothing(string label)
    {
        var witness = Witnesses[label];
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(witness.Setup);
        var earlier = new CreateTable("late", NodeList.Of([new ColumnDef("id", new TypeRef(ColumnType.Int64))]));

        var refusal = await Assert.ThrowsAsync<IdentifierTooLongException>(() => MigrationRunner.ApplyAsync(
            scratch.Db.DataSource, scratch.Db.Provider, [earlier, witness.Operation]));

        Assert.Equal((witness.Kind, Cut, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Equal("1", await scratch.ScalarAsync(witness.Count));
        Assert.Equal("0", await scratch.ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'late'"));
    }

    private static readonly Dictionary<string, (string Kind, Action<ISqlProvider> Route)> Direct = new()
    {
        ["the compiler on a root that does not run"] = (
            "table", provider => StatementCompiler.Compile(new DropTable(Cut), provider, StatementKind.Ddl)),
        ["the serializer on its own"] = (
            "identifier", provider => provider.CreateSerializer().Serialize(new DropTable(Cut))),
        ["the lowering on its own"] = ("table", provider => provider.Lower(new RenameTable(Cut, "u"))),
        ["a hand-built trigger node"] = (
            "trigger", provider => DdlCompiler.Compile(
                new PgCreateTrigger(Cut, "INSERT", "w", false, "f", NodeList.Empty), provider)),
        ["a hand-built index node"] = (
            "index", provider => DdlCompiler.Compile(
                new PgPlainIndex(Cut, "w", NodeList.Of([new ColumnRef("a")])), provider)),
        ["a hand-built constraint replacement"] = (
            "constraint", provider => DdlCompiler.Compile(
                new PgReplaceConstraint("w", Cut, new AddForeignKey("fk", "w", Referencing, "p", Referenced)),
                provider)),
        ["a hand-built comment on a named view"] = (
            "view", provider => DdlCompiler.Compile(
                new PgComment("MATERIALIZED VIEW", new PgName(Cut), null, new NullLit()), provider)),
    };

    public static TheoryData<string> Routes => [.. Direct.Keys];

    [SkippableTheory(DisplayName = "a statement made without the runner is refused for an over-long name too, and the "
        + "table with the 63-byte name is untouched on PostgreSQL")]
    [MemberData(nameof(Routes))]
    public async Task A_direct_route_is_refused(string label)
    {
        var (kind, route) = Direct[label];
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync($"CREATE TABLE \"{Kept}\"(id integer)");

        var refusal = Assert.Throws<IdentifierTooLongException>(() => route(scratch.Db.Provider));

        Assert.Equal((kind, Cut), (refusal.Kind, refusal.Name));
        Assert.Equal("1", await scratch.ScalarAsync($"SELECT count(*) FROM pg_class WHERE relname = '{Kept}'"));
    }

    [SkippableFact(DisplayName = "hand-built trigger and index nodes with 63-byte names are written and the server "
        + "keeps the names whole on PostgreSQL")]
    public async Task A_63_byte_name_is_written()
    {
        var index = new string('i', 63);
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(
            $"CREATE TABLE \"{Kept}\"(a integer); CREATE FUNCTION \"{Kept}\"() RETURNS trigger LANGUAGE plpgsql "
            + "AS 'BEGIN RETURN NEW; END'");
        Node[] nodes =
        [
            new PgCreateTrigger(Kept, "INSERT", Kept, false, Kept, NodeList.Empty),
            new PgPlainIndex(index, Kept, NodeList.Of([new ColumnRef("a")])),
        ];

        foreach (var statement in nodes.SelectMany(node => DdlCompiler.Compile(node, scratch.Db.Provider)))
            await scratch.ExecuteAsync(statement.Text);

        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid JOIN pg_class c ON c.oid = t.tgrelid "
            + $"WHERE t.tgname = '{Kept}' AND p.proname = '{Kept}' AND c.relname = '{Kept}'"));
        Assert.Equal("1", await scratch.ScalarAsync(
            $"SELECT count(*) FROM pg_indexes WHERE indexname = '{index}' AND tablename = '{Kept}'"));
    }

    [SkippableFact(DisplayName = "a hand-written quoted name that holds a dot or a quote is one name: written and kept "
        + "whole at 63 bytes and refused at 64 on PostgreSQL")]
    public async Task A_quoted_name_is_held_as_one_name()
    {
        var table = new string('d', 31) + "." + new string('d', 31);
        var index = new string('q', 62) + "\"";
        var columns = NodeList.Of([new ColumnRef("a")]);
        await using var scratch = await Scratch.OpenAsync("postgres");
        var provider = scratch.Db.Provider;
        await scratch.ExecuteAsync($"CREATE TABLE \"{table}\"(a integer)");
        var written = new PgPlainIndex("\"" + new string('q', 62) + "\"\"\"", "public.\"" + table + "\"", columns);

        foreach (var statement in DdlCompiler.Compile(written, provider)) await scratch.ExecuteAsync(statement.Text);
        var longTable = new PgPlainIndex("i", "public.\"" + table + "e\"", columns);
        var atNode = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Compile(longTable, provider));
        var atWriter = Assert.Throws<IdentifierTooLongException>(() => provider.CreateSerializer().Serialize(longTable));
        var onTrigger = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Compile(
            new PgCreateTrigger("g", "INSERT", table + "e", false, "f", NodeList.Empty), provider));

        Assert.Equal("1", await scratch.ScalarAsync(
            $"SELECT count(*) FROM pg_indexes WHERE indexname = '{index}' AND tablename = '{table}'"));
        Assert.Equal(("table", table + "e", 64), (atNode.Kind, atNode.Name, atNode.Bytes));
        Assert.Equal(("identifier", table + "e", 64), (atWriter.Kind, atWriter.Name, atWriter.Bytes));
        Assert.Equal(("table", table + "e", 64), (onTrigger.Kind, onTrigger.Name, onTrigger.Bytes));
    }

    [SkippableFact(DisplayName = "a hand-built sequence draw with an over-long name is refused and the sequence with "
        + "the 63-byte name still gives its first value on PostgreSQL")]
    public async Task A_hand_built_sequence_draw_is_held_to_the_limit()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync($"CREATE SEQUENCE \"{Kept}\"");

        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => DdlCompiler.Validate(new NextValue(Cut, 1), scratch.Db.Provider));

        Assert.Equal(("sequence", Cut, 64, 63), (refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        var draw = Assert.Single(DdlCompiler.Compile(new NextValue(Kept, 1), scratch.Db.Provider));
        await using var server = new NpgsqlConnection(scratch.PostgresConnection);
        await server.OpenAsync();
        await using var command = new NpgsqlCommand(draw.Text, server);
        foreach (var parameter in draw.Parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value!);
        Assert.Equal(1L, await command.ExecuteScalarAsync());
    }
}
