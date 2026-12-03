// Origin (803 provenance): (ORML-285, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

public sealed class InsertSelectMigrationInjectionTests
{
    private static ISqlProvider Provider(string id) =>
        id == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

    private static Node Attack(bool scripted)
    {
        Node insert = new InsertSelect(
            "dst",
            [new ColumnRef("a")],
            new Select(
                [new IntLit(1)],
                new TableRef(
                    "src",
                    "s; DELETE FROM \"victim\"; --")));

        return scripted ? new Script([insert]) : insert;
    }

    [Theory]
    [InlineData("postgres", false)]
    [InlineData("postgres", true)]
    [InlineData("sqlite", false)]
    [InlineData("sqlite", true)]
    public void Migration_validation_refuses_alias_injection(
        string provider, bool scripted)
    {
        Assert.Throws<ArgumentException>(() =>
            DdlCompiler.Validate(
                Attack(scripted), Provider(provider)));
    }

    [Theory]
    [InlineData("postgres", false)]
    [InlineData("postgres", true)]
    [InlineData("sqlite", false)]
    [InlineData("sqlite", true)]
    public void Migration_compilation_refuses_alias_injection(
        string provider, bool scripted)
    {
        Assert.Throws<ArgumentException>(() =>
        {
            DdlCompiler.Compile(
                Attack(scripted), Provider(provider));
        });
    }
}
