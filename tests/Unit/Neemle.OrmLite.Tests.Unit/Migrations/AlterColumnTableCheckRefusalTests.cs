using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-416 (finding F1): the refusal of a SQLite type change under a CHECK rule of the table that reads the column,
// on the splitter, for the class (any rule, any spelling of the name) and not the one instance the reproducing test names.
public sealed class AlterColumnTableCheckRefusalTests
{
    private static readonly AlterColumn ToText = new("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    private static void Refuse(AlterColumn change, string table)
    {
        var parsed = SqliteSqlText.ParseTable(table);
        SqliteColumnReaders.RefuseInDefinitions(parsed.Definitions, change.Column, "column 'c' of table 't'");
    }

    private static string Message(string table) =>
        Assert.Throws<NotSupportedException>(() => Refuse(ToText, table)).Message;

    [Theory(DisplayName = "a CHECK that reads the column is refused, whichever way the rule or the name is written")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (c > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CONSTRAINT big CHECK (c > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (\"c\" > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK ([c] > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (`c` > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (C > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (t.c > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (id < 5 AND ((c) > 10)))")]
    [InlineData("CREATE TABLE t (id integer, c integer, z text CHECK (z <> '' OR c > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, z text CONSTRAINT zr CHECK (\"c\" > 1))")]
    [InlineData("CREATE TABLE t (id integer, é integer, c integer, CHECK (\"c\" > 10))")]
    public void A_rule_that_reads_the_column_is_refused(string table) =>
        Assert.Contains("column 'c' of table 't'", Message(table), StringComparison.Ordinal);

    [Fact(DisplayName = "a column with a unicode name is found whichever way it is quoted and in whichever ASCII case, and a letter of another non-ASCII case is another name")]
    public void Unicode_names_are_found()
    {
        var change = new AlterColumn("t", "été", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));
        Assert.Throws<NotSupportedException>(() => Refuse(change, "CREATE TABLE t (id integer, \"été\" integer, CHECK ([éTé] > 10))"));
        Refuse(change, "CREATE TABLE t (id integer, \"été\" integer, CHECK ([ÉTÉ] > 10))");
        Assert.Throws<NotSupportedException>(() => Refuse(change, "CREATE TABLE t (id integer, \"été\" integer, CHECK (été > 10))"));
    }

    [Fact(DisplayName = "the refusal does not repeat the stored text, whatever the rule or a default holds")]
    public void Refusal_does_not_echo_stored_text()
    {
        var message = Message("CREATE TABLE t (id integer, c integer DEFAULT 'secret-token', z text DEFAULT 'other-token', CHECK (c > 7731))");

        Assert.DoesNotContain("secret-token", message, StringComparison.Ordinal);
        Assert.DoesNotContain("other-token", message, StringComparison.Ordinal);
        Assert.DoesNotContain("7731", message, StringComparison.Ordinal);
        Assert.Contains("CHECK", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a CHECK that does not read the column, or only a literal or another name that looks like it, leaves the change alone")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (id > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (z <> 'x'))")]
    [InlineData("CREATE TABLE t (id integer, c integer, cc integer, CHECK (cc > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer, CHECK (\"c2\" > 10))")]
    [InlineData("CREATE TABLE t (id integer, c integer DEFAULT 'CHECK (c > 1)', z text)")]
    [InlineData("CREATE TABLE t (id integer, c integer CHECK (c > 10), z text)")]
    [InlineData("CREATE TABLE t (id integer, c integer, z text, UNIQUE (c), FOREIGN KEY (z) REFERENCES p (id))")]
    public void A_rule_that_does_not_read_the_column_is_kept(string table) => Refuse(ToText, table);

    [Theory(DisplayName = "a CHECK the splitter cannot delimit is refused, since it cannot be told what it reads, and the message holds no stored text")]
    [InlineData("CREATE TABLE t (id integer, c integer, z text DEFAULT 'secret-token' CHECK z > 1)")]
    [InlineData("CREATE TABLE t (id integer, c integer, z text DEFAULT 'secret-token', CHECK)")]
    public void An_unreadable_rule_fails_closed(string table)
    {
        var refusal = Assert.Throws<NotSupportedException>(() => Refuse(ToText, table));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rule whose parenthesis is never closed is refused the same way")]
    public void An_unclosed_rule_fails_closed()
    {
        const string text = "CHECK (z > 'secret-token'";
        var definition = new TableDefinition(text, DefinitionKind.Constraint, null, SqliteSqlText.Tokenize(text));

        var refusal = Assert.Throws<NotSupportedException>(() => SqliteColumnReaders.RefuseInDefinitions([definition], "c", "column 'c' of table 't'"));

        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a change that is not a type change plans its rebuild and keeps the rule of the table as stored")]
    public async Task Other_changes_keep_the_rule_of_the_table()
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(
                [
                    [("cid", 0L), ("name", "id"), ("type", "integer"), ("notnull", 1L), ("dflt_value", null), ("pk", 1L), ("hidden", 0L)],
                    [("cid", 1L), ("name", "c"), ("type", "integer"), ("notnull", 0L), ("dflt_value", null), ("pk", 0L), ("hidden", 0L)],
                ]);
            return text.Contains("sqlite_schema", StringComparison.Ordinal)
                ? FakeDatabase.Rows([[("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, CHECK (\"c\" > 10))")]])
                : null;
        };
        var change = new AlterColumn("t", "c", Nullable: false);
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [change], CancellationToken.None);

        var planned = await unit.PlanAsync(change, new RoutedCatalog.Transaction(connection), CancellationToken.None);

        Assert.Contains(planned, s => s.Text.Contains("CHECK (\"c\" > 10)", StringComparison.Ordinal) && s.Text.Contains("\"c\" integer NOT NULL", StringComparison.Ordinal));
    }
}
