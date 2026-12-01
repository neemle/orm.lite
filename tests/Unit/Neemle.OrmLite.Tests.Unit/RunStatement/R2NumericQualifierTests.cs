// Provenance (ORML-290, FULL, round 2): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed: ORML-383 owes the fix (a bare column name beside a ColumnRef owner cannot merge into a numeric literal).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// MINOR | INTRODUCED execution-boundary defect.
// Scenario: ColumnRef("e2", IntLit(1), Bare: true) becomes 1.e2:
// the requested column name becomes part of a numeric literal.
// The permissive serializer is PRE-EXISTING; the new runner stamps and
// executes this composition.
// Source: src/Runtime/StatementShape.cs:156;
//         src/Sql/StandardSerializer.cs:200.
// Smallest fix: validate numeric ColumnRef owners before granting the stamp,
// or delimit the owner so its text cannot merge with the column token.
// This test permits either refusal or safe serialization.
// No hidden write or lock is claimed.
public sealed class R2NumericQualifierTests
{
    private const string Held = "HELD (section 803.8): ORML-383 owes the fix: a bare column name beside a ColumnRef owner cannot merge into a numeric literal (ORML-290 FULL round 2).";

    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "postgres", "sqlite" })
        foreach (var where in engine == "postgres"
                     ? new[] { "context", "unit" }
                     : new[] { "context" })
        foreach (var compiled in new[] { false, true })
        foreach (var rows in new[] { false, true })
        foreach (var suffix in new[] { "e2", "E2" })
            yield return new object[] { engine, where, compiled, rows, suffix };
    }

    [Theory(Skip = Held)]
    [MemberData(nameof(Cases))]
    public async Task A_column_name_cannot_merge_into_a_numeric_literal(
        string engine, string where, bool compiled, bool rows, string suffix)
    {
        ISqlProvider provider = engine == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

        await using var open = await OpenTarget.OpenAsync(where, provider);
        var opened = open.Store.Opened;
        Node tree = new Select([
            new ColumnRef(suffix, new IntLit(1), Bare: true)
        ]);

        string? rendered = null;
        var error = await Record.ExceptionAsync(async () =>
        {
            rendered = provider.CreateSerializer().Serialize(tree).Text;

            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, provider, StatementKind.Read);
                if (rows)
                    await open.Target.RowsAsync(statement, _ => 0);
                else
                    await open.Target.ScalarAsync<long>(statement);
            }
            else
            {
                if (rows)
                    await open.Target.RowsAsync(tree, _ => 0);
                else
                    await open.Target.ScalarAsync<long>(tree);
            }
        });

        if (error is ArgumentException)
        {
            Assert.Empty(open.Store.Commands);
            Assert.Equal(opened, open.Store.Opened);
            return;
        }

        Assert.Null(error);
        var command = Assert.Single(open.Store.Commands);
        Assert.Equal(rendered, command.Text);

        // HEAD writes SELECT 1.e2 / SELECT 1.E2.
        Assert.DoesNotContain("1." + suffix, command.Text,
            StringComparison.Ordinal);
    }
}
