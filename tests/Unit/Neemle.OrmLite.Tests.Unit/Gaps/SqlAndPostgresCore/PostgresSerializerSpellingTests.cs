using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresSerializerSpellingTests
{
    private static string Written(Node node) => PostgresProvider.Instance.CreateSerializer().Serialize(node).Text;

    [Theory(DisplayName = "each session lock operation calls its own advisory lock function on the key")]
    [InlineData(SessionLockOp.Wait, "SELECT pg_advisory_lock(42)")]
    [InlineData(SessionLockOp.TryAcquire, "SELECT pg_try_advisory_lock(42)")]
    [InlineData(SessionLockOp.Release, "SELECT pg_advisory_unlock(42)")]
    public void Session_locks_are_spelled(SessionLockOp operation, string text) =>
        Assert.Equal(text, Written(new SessionLock(operation, new IntLit(42))));

    [Fact(DisplayName = "a session lock operation outside the set is refused")]
    public void An_unknown_session_lock_operation_is_refused()
    {
        var refusal = Assert.Throws<NotSupportedException>(
            () => Written(new SessionLock((SessionLockOp)99, new IntLit(42))));

        Assert.Equal("no spelling for the session lock operation 99.", refusal.Message);
    }

    [Fact(DisplayName = "a comment names its object, and a trigger comment names the table the trigger is on")]
    public void Comments_are_spelled()
    {
        var table = new PgComment("TABLE", new TableRef("gap_t"), null, new StringLit("v"));
        var trigger = new PgComment("TRIGGER", new PgName("trg"), new TableRef("gap_t"), new StringLit("v"));

        Assert.Equal("COMMENT ON TABLE \"gap_t\" IS 'v'", Written(table));
        Assert.Equal("COMMENT ON TRIGGER trg ON \"gap_t\" IS 'v'", Written(trigger));
    }

    [Fact(DisplayName = "a comment over a word that is no object kind is refused before it reaches the text")]
    public void A_foreign_object_kind_is_refused()
    {
        var comment = new PgComment("TABLE x; DROP", new TableRef("gap_t"), null, new StringLit("v"));

        var refusal = Assert.Throws<ArgumentException>(() => Written(comment));

        Assert.Contains("is not an object kind a comment names", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a trigger fires for every update, or only when the row changed")]
    [InlineData(false, "")]
    [InlineData(true, " WHEN (OLD IS DISTINCT FROM NEW)")]
    public void Triggers_are_spelled(bool onlyWhenChanged, string condition)
    {
        var trigger = new PgCreateTrigger("trg", "UPDATE", "gap_t", onlyWhenChanged, "touch", [new StringLit("a")]);

        Assert.Equal(
            "CREATE OR REPLACE TRIGGER trg AFTER UPDATE ON \"gap_t\" FOR EACH ROW" + condition
            + " EXECUTE FUNCTION touch('a')",
            Written(trigger));
    }

    [Theory(DisplayName = "a strict create names the not-null and primary-key constraint of each column that needs one")]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, true)]
    public void A_strict_create_names_its_constraints(bool nullable, bool primaryKey, bool notNull, bool key)
    {
        var create = new CreateTable(
            "gap_t", [new ColumnDef("a", new TypeRef(ColumnType.Int64), nullable, primaryKey)]);

        var text = new PostgresSerializer().SerializeStrictCreate(create).Text;

        Assert.Matches(
            "^CREATE TABLE \"gap_t\" \\(\"a\" bigint"
            + (notNull ? " CONSTRAINT \"__orml_sd_nn_[0-9a-f]{40}\" NOT NULL" : "")
            + (key ? " CONSTRAINT \"__orml_sd_pk_[0-9a-f]{40}\" PRIMARY KEY" : "")
            + "\\)$",
            text);
    }

    [Theory(DisplayName = "a strict create constraint is named by its role and a digest of table, column and role, the same on every call")]
    [InlineData("gap_t", "a", "f3433b5bf30dfca8bf1d900774b97cb72cba95b4", "74510fac75599135de56403c29a618effd8921b2")]
    [InlineData("gap_t", "b", "08468fd881b3669e3c6c8ccc7859889610dae910", "d93db5b0bd9475aed99d586609ebeb5a080630ea")]
    [InlineData("gap_u", "a", "f52869fab5491f9c4b7f627550e0ec7ee0fbc822", "4e69dfc38303090016a10a271655f19dda89a983")]
    public void Strict_constraint_names_are_fixed(string table, string column, string notNull, string key)
    {
        var create = new CreateTable(table, [new ColumnDef(column, new TypeRef(ColumnType.Int64), false, true)]);
        var expected =
            $"CREATE TABLE \"{table}\" (\"{column}\" bigint CONSTRAINT \"__orml_sd_nn_{notNull}\" NOT NULL "
            + $"CONSTRAINT \"__orml_sd_pk_{key}\" PRIMARY KEY)";

        Assert.Equal(expected, new PostgresSerializer().SerializeStrictCreate(create).Text);
        Assert.Equal(expected, new PostgresSerializer().SerializeStrictCreate(create).Text);
    }

    [Fact(DisplayName = "a strict create keeps the identity and the default of a column")]
    public void A_strict_create_keeps_identity_and_default()
    {
        var create = new CreateTable(
            "gap_t",
            [
                new ColumnDef("a", new TypeRef(ColumnType.Int64)) { Generated = true },
                new ColumnDef("b", new TypeRef(ColumnType.Int64), Default: new IntLit(7)),
            ]);

        var text = new PostgresSerializer().SerializeStrictCreate(create).Text;

        Assert.Equal(
            "CREATE TABLE \"gap_t\" (\"a\" bigint GENERATED BY DEFAULT AS IDENTITY, \"b\" bigint DEFAULT 7)", text);
    }
}
