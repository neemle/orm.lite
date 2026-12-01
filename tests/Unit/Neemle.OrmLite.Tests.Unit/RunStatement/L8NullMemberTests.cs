// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header. Admitted FAILS of an INTRODUCED
// defect (finding L8): DEV fixes the implementation, never this test, and re-runs it to a pass.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MINOR | INTRODUCED in the new argument-validation boundary.
// The older public compiler also mishandled malformed null-bearing trees.
// Source: src/Runtime/StatementShape.cs:108 and :116.
// Fix: validate required members and children before dereferencing them;
// retain the owning node/member in the refusal.
public sealed class L8NullMemberTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var where in engine == "sqlite"
                     ? new[] { "context" }
                     : new[] { "context", "unit" })
        foreach (var member in new[] { "AliasRef.Alias", "Group.Inner" })
        foreach (var rows in new[] { false, true })
            yield return new object[] { engine, where, member, rows };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_null_required_member_gets_a_named_argument_refusal(
        string engine, string where, string member, bool rows)
    {
        ISqlProvider provider = engine == "sqlite"
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;

        await using var open = await OpenTarget.OpenAsync(where, provider);
        var connectionsBefore = open.Store.Opened;

        Node malformed = member == "AliasRef.Alias"
            ? new AliasRef(null!)
            : new Group(null!);
        Node tree = new Select([malformed]);

        var error = await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
        {
            if (rows)
                await open.Target.RowsAsync(tree, _ => 0);
            else
                await open.Target.ScalarAsync<long>(tree);
        });

        Assert.Equal("statement", error.ParamName);
        Assert.Contains(member, error.Message, StringComparison.Ordinal);
        Assert.Empty(open.Store.Commands);
        Assert.Equal(connectionsBefore, open.Store.Opened);
    }
}
