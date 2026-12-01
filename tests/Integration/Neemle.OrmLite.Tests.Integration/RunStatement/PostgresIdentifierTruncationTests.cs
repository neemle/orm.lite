// Provenance (ORML-290, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a PostgreSQL identifier over 63 bytes is truncated by the server and changes the prefix-named table, a defect of the parent too; ORML-376 owes the byte-limit refusal.
using System.Text;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// MAJOR | PRE-EXISTING compiler/serializer omission, newly reachable through
// typed execution. Query.AsCte already checks the provider's byte limit.
// Source: src/Runtime/StatementCompiler.cs:7;
//         src/Runtime/StatementShape.cs:96;
//         src/Runtime/Query.cs:90.
// An oversized table identifier resolves to its 63-byte prefix on PostgreSQL,
// so a DELETE can affect a differently named existing table.
// Fix: enforce MaxIdentifierBytes for identifier-bearing members before
// compilation/execution; count UTF-8 bytes, not UTF-16 code units.
public sealed class PostgresIdentifierTruncationTests
{
    private const string Held = "HELD (section 803.8): ORML-376 owes the identifier byte-limit refusal (ORML-290 FULL round 1).";

    [SkippableTheory(Skip = Held)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task An_oversized_name_cannot_delete_from_its_truncated_prefix(
        bool multibyte, bool compiled)
    {
        await using var run = await RunDatabase.OpenAsync("postgres");

        var existingName = multibyte
            ? new string('é', 31) + "x"
            : new string('t', 63);
        var requestedName = existingName + "_different";

        Assert.Equal(63, Encoding.UTF8.GetByteCount(existingName));
        Assert.True(Encoding.UTF8.GetByteCount(requestedName) > 63);

        // These generated names contain no quote characters.
        await using var raw = run.Raw();
        await raw.OpenAsync();

        await using (var create = raw.CreateCommand())
        {
            create.CommandText =
                "CREATE TABLE \"" + existingName + "\" (id bigint)";
            await create.ExecuteNonQueryAsync();
        }

        await using (var seed = raw.CreateCommand())
        {
            seed.CommandText =
                "INSERT INTO \"" + existingName + "\" (id) VALUES (1)";
            await seed.ExecuteNonQueryAsync();
        }

        Node tree = new Delete(new TableRef(requestedName));
        var error = await Record.ExceptionAsync(async () =>
        {
            if (compiled)
            {
                var statement = StatementCompiler.Compile(
                    tree, run.Provider, StatementKind.Write);
                await run.Db.ExecuteAsync(statement);
            }
            else
            {
                await run.Db.ExecuteAsync(tree);
            }
        });

        await using var count = raw.CreateCommand();
        count.CommandText = "SELECT count(*) FROM \"" + existingName + "\"";

        // On HEAD the requested overlong name deletes this row.
        Assert.Equal(1L, Convert.ToInt64(await count.ExecuteScalarAsync()));
        Assert.Empty(run.Sink.Statements);
        Assert.True(
            error is IdentifierTooLongException or ArgumentException,
            error?.ToString() ?? "The oversized identifier was accepted.");
    }
}
