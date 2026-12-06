using System.Text;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-376 AC2 (narrow variant): the source of a RenameTable and the name of a DropSequence are held to the identifier
// limit by DdlCompiler.Validate and Compile alike, since PostgreSQL cuts an over-long name to the object that starts
// with the same bytes.
public sealed class ReferenceNameLimitTests
{
    private static Node Operation(bool sequence, string name) =>
        sequence ? new DropSequence(name) : new RenameTable(name, "moved");

    public static TheoryData<bool, bool> Cases() =>
        new() { { true, false }, { false, false }, { true, true }, { false, true } };

    [Theory(DisplayName = "ORML-376 Validate and Compile refuse an over-long RenameTable source and DropSequence name "
        + "alike")]
    [MemberData(nameof(Cases))]
    public void Validate_and_compile_refuse_alike(bool sequence, bool multibyte)
    {
        var prefix = multibyte ? new string('é', 31) + "a" : new string('a', 63);
        var supplied = prefix + "x";
        var operation = Operation(sequence, supplied);

        var validated = Assert.Throws<IdentifierTooLongException>(
            () => DdlCompiler.Validate(operation, PostgresProvider.Instance));
        var compiled = Assert.Throws<IdentifierTooLongException>(
            () => DdlCompiler.Compile(operation, PostgresProvider.Instance));

        Assert.Equal(63, Encoding.UTF8.GetByteCount(prefix));
        foreach (var refusal in new[] { validated, compiled })
            Assert.Equal(("postgres", sequence ? "sequence" : "table", supplied, 64, 63),
                (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Contains(
            prefix,
            Assert.Single(DdlCompiler.Compile(Operation(sequence, prefix), PostgresProvider.Instance)).Text,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-376 SQLite states no limit, so an over-long RenameTable source compiles (it has no "
        + "sequences)")]
    public void Sqlite_states_no_limit() =>
        DdlCompiler.Validate(Operation(sequence: false, new string('a', 200)), SqliteProvider.Instance);

    [Fact(DisplayName = "ORML-376 a rename whose target and source are both over-long names the target, as before")]
    public void The_target_is_named_first()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(
            new RenameTable(new string('a', 70), new string('b', 64)), PostgresProvider.Instance));

        Assert.Equal(new string('b', 64), refusal.Name);
    }
}
