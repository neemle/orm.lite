// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: an overlong RenameTable source or DropSequence name is truncated by PostgreSQL and addresses the 63-byte object (pre-existing class); ORML-376 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionIdentifierAliasTests
{
    private const string Held = "HELD (section 803.8): ORML-376 owes the fix or the decision (ORML-287 FULL round 1).";

    // L6: MAJOR, INTRODUCED for these operations.
    // src/Runtime/DeclaredIdentifiers.cs:20
    // The declaration-only validation policy is PRE-EXISTING.
    // Smallest fix: validate RenameTable.From and DropSequence.Sequence too,
    // using the same UTF-8 byte limit before executing migration statements.
    [SkippableTheory(Skip = Held)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task An_overlong_source_cannot_address_an_existing_shorter_object(
        bool sequence, bool multibyte)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        // Both prefixes are exactly 63 UTF-8 bytes.
        var prefix = multibyte ? new string('é', 31) + "a" : new string('a', 63);
        var supplied = prefix + "x";
        var kind = sequence ? "sequence" : "table";

        await scratch.ExecuteAsync(sequence
            ? "CREATE SEQUENCE \"" + prefix + "\" START 100"
            : "CREATE TABLE \"" + prefix + "\"(id integer)");

        var oid = await scratch.ScalarAsync(
            "SELECT oid::text FROM pg_catalog.pg_class " +
            "WHERE relnamespace = 'public'::regnamespace AND relname = '" + prefix + "'");
        Assert.NotNull(oid);

        Node operation = sequence
            ? new DropSequence(supplied)
            : new RenameTable(supplied, "moved");

        var refusal = await Record.ExceptionAsync(() =>
            MigrationRunner.ApplyAsync(
                scratch.Db.DataSource, scratch.Db.Provider, [operation]));

        // HEAD either deletes this OID or changes its name through truncation.
        Assert.Equal(prefix, await scratch.ScalarAsync(
            "SELECT relname FROM pg_catalog.pg_class WHERE oid = " + oid));

        var lengthError = Assert.IsType<IdentifierTooLongException>(refusal);
        Assert.Equal(kind, lengthError.Kind);
        Assert.Equal(supplied, lengthError.Name);
        Assert.Equal(64, lengthError.Bytes);
        Assert.Equal(63, lengthError.Limit);
    }
}
