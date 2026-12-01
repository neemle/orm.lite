// Provenance (ORML-290, FULL, round 2): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed: ORML-385 owes the fix (a parameter named as a secret label has its value redacted in diagnostics).
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

// MAJOR | PRE-EXISTING diagnostic redaction gap, exposed through the new API.
// Scenario: Param.Alias = "password" labels a short secret, but diagnostics
// passes only its value to the redactor. The event records password=rosebud.
// A secret-shaped value in another parameter is correctly redacted.
// Source: src/Runtime/Diagnostics/OrmDiagnostics.cs:195.
// Confirmed unchanged against 416d7df.
// Smallest fix: consider the parameter name as a secret label when describing
// its value, using the existing secret-label vocabulary.
// HEAD fails the final assertion for Node and Statement forms.
public sealed class R2SecretParameterAliasTests
{
    private const string Held = "HELD (section 803.8): ORML-385 owes the fix: a parameter named as a secret label has its value redacted in diagnostics (ORML-290 FULL round 2).";

    public static IEnumerable<object[]> Cases()
    {
        foreach (var engine in new[] { "sqlite", "postgres" })
        foreach (var inUnit in new[] { false, true })
        foreach (var compiled in new[] { false, true })
        foreach (var member in new[] { "execute", "scalar", "rows" })
            yield return new object[] { engine, inUnit, compiled, member };
    }

    [SkippableTheory(Skip = Held)]
    [MemberData(nameof(Cases))]
    public async Task A_secret_parameter_label_redacts_its_short_value(
        string engine, bool inUnit, bool compiled, string member)
    {
        await using var run = await RunDatabase.OpenAsync(engine);
        await run.SeedAsync((1, "original", 1, null));

        Node tree = new Update(
            new TableRef(RunItem.Table),
            [
                new Assignment(
                    new ColumnRef("name"),
                    new Param(0, "rosebud", "password")),
                new Assignment(
                    new ColumnRef("code"),
                    new Param(
                        1,
                        "Bearer abcdefghijklmnopqrstuvwxyz0123456789",
                        "control"))
            ],
            Returning: new Returning([new ColumnRef("id")]));

        var statement = compiled
            ? StatementCompiler.Compile(tree, run.Provider, StatementKind.Write)
            : null;

        await using var unit = inUnit
            ? await UnitOfWork.BeginAsync(run.Db)
            : null;

        Task operation = member switch
        {
            "execute" => statement is null
                ? (unit is null
                    ? run.Db.ExecuteAsync(tree)
                    : unit.ExecuteAsync(tree))
                : (unit is null
                    ? run.Db.ExecuteAsync(statement)
                    : unit.ExecuteAsync(statement)),

            "scalar" => statement is null
                ? (unit is null
                    ? run.Db.ScalarAsync<long>(tree)
                    : unit.ScalarAsync<long>(tree))
                : (unit is null
                    ? run.Db.ScalarAsync<long>(statement)
                    : unit.ScalarAsync<long>(statement)),

            "rows" => statement is null
                ? (unit is null
                    ? run.Db.RowsAsync(tree, r => r.GetInt64(0))
                    : unit.RowsAsync(tree, r => r.GetInt64(0)))
                : (unit is null
                    ? run.Db.RowsAsync(statement, r => r.GetInt64(0))
                    : unit.RowsAsync(statement, r => r.GetInt64(0))),

            _ => throw new ArgumentOutOfRangeException(nameof(member))
        };

        await operation;

        var recorded = Assert.Single(
            run.Sink.Statements,
            s => s.Text.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(StatementKind.Write, recorded.Kind);
        Assert.Null(recorded.Error);
        Assert.NotNull(recorded.Parameters);

        var control = Assert.Single(
            recorded.Parameters!, p => p.Name == "control");
        Assert.Equal("[redacted]", control.Value);

        var password = Assert.Single(
            recorded.Parameters!, p => p.Name == "password");
        Assert.Equal("[redacted]", password.Value);
    }
}
