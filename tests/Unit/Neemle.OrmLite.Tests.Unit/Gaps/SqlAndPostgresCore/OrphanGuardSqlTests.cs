using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Tests.Orphans;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class OrphanGuardSqlTests
{
    private static readonly OrphanGuardTables Tables = new("\"app\".\"parents\"", "\"app\".\"children\"");

    private static readonly ISqlProvider Provider = PostgresProvider.Instance;

    private static void AssertOwnerRead(string text, Statement statement)
    {
        Assert.Equal(text, statement.Text);
        Assert.Equal(StatementKind.Read, statement.Kind);
        Assert.Equal(new StatementParameter(0, "owner", GuardNativeModel.Key(1)), Assert.Single(statement.Parameters));
    }

    [Fact(DisplayName = "the parent observation selects the parent's key by the bound key, with the provider's lock suffix")]
    public void The_parent_row_is_read()
    {
        var shape = new OrphanGuardShape(OrdinaryOrphanProfiles.Request(false));

        var statement = OrphanGuardSql.Parent(Provider, shape, " FOR UPDATE", Tables);

        AssertOwnerRead("SELECT \"id\" FROM \"app\".\"parents\" WHERE \"id\" = @owner FOR UPDATE", statement);
    }

    [Fact(DisplayName = "the children observation selects key and owner by the bound key, in key order, one past the limit")]
    public void The_children_are_read()
    {
        var shape = new OrphanGuardShape(OrdinaryOrphanProfiles.Request(false));

        var statement = OrphanGuardSql.Children(Provider, shape, " FOR UPDATE", Tables);

        AssertOwnerRead(
            "SELECT \"id\", \"parent_id\" FROM \"app\".\"children\" WHERE \"parent_id\" = @owner "
            + "ORDER BY \"id\" LIMIT 11 FOR UPDATE",
            statement);
    }

    [Fact(DisplayName = "the children observation of a soft-deleting child reads its live rows only")]
    public void Only_live_children_are_read()
    {
        var shape = new OrphanGuardShape(OrdinaryOrphanProfiles.Request(true));

        var statement = OrphanGuardSql.Children(Provider, shape, "", Tables);

        AssertOwnerRead(
            "SELECT \"id\", \"parent_id\" FROM \"app\".\"children\" WHERE \"parent_id\" = @owner "
            + "AND \"deleted_at\" IS NULL ORDER BY \"id\" LIMIT 11",
            statement);
    }

    [Fact(DisplayName = "the limit one past the largest observation does not wrap")]
    public void The_largest_limit_does_not_wrap()
    {
        var shape = new OrphanGuardShape(GuardNativeModel.Request(observed: int.MaxValue));

        var statement = OrphanGuardSql.Children(Provider, shape, "", Tables);

        Assert.EndsWith(" LIMIT 2147483648", statement.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a column name is quoted by the provider, its quote doubled")]
    public void Names_are_quoted() => Assert.Equal("\"we\"\"ird\"", OrphanGuardSql.Name(Provider, "we\"ird"));
}
