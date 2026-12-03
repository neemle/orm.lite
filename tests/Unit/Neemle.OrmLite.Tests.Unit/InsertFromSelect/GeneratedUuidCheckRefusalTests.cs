// Origin (803 provenance): (ORML-285, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

public sealed class GeneratedUuidCheckRefusalTests
{
    private static ISqlProvider Provider(string id) =>
        id == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

    private static ColumnPredicate RandomCheck() =>
        ColumnPredicate.And(
            ColumnPredicate.Always(),
            ColumnPredicate.Less(
                ColumnValue.NewUuid(),
                ColumnValue.Uuid(Guid.Parse(
                    "80000000-0000-0000-0000-000000000000"))));

    [Theory]
    [InlineData("postgres", "add")]
    [InlineData("postgres", "table")]
    [InlineData("postgres", "column")]
    [InlineData("sqlite", "add")]
    [InlineData("sqlite", "table")]
    [InlineData("sqlite", "column")]
    public void Builders_refuse_generated_uuid_in_checks(
        string provider, string route)
    {
        var builder = new MigrationBuilder(Provider(provider));
        var predicate = RandomCheck();

        Action build = route switch
        {
            "add" => () =>
            {
                builder.AddCheckConstraint(
                    "t", "coin_flip", predicate);
            },
            "table" => () =>
            {
                builder.CreateTable("t", t => t
                    .Column("a", ColumnType.Int32)
                    .Check("coin_flip", predicate));
            },
            "column" => () =>
            {
                builder.CreateTable("t", t => t
                    .Column("a", ColumnType.Int32)
                    .ColumnCheck("a", "coin_flip", predicate));
            },
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };

        Assert.Throws<ArgumentException>(build);
        Assert.Empty(builder.Nodes);
    }

    [Theory]
    [InlineData("postgres", "add")]
    [InlineData("postgres", "table")]
    [InlineData("postgres", "column")]
    [InlineData("postgres", "script")]
    [InlineData("sqlite", "add")]
    [InlineData("sqlite", "table")]
    [InlineData("sqlite", "column")]
    [InlineData("sqlite", "script")]
    public void Compiler_validation_refuses_generated_uuid_in_checks(
        string provider, string route)
    {
        var check = new CheckDef(
            "coin_flip", RandomCheck().ToNode());

        Node node = route switch
        {
            "add" => new AddConstraint("t", check),
            "table" => new CreateTable(
                "t",
                [new ColumnDef("a", new TypeRef(ColumnType.Int32))],
                [check]),
            "column" => new CreateTable(
                "t",
                [new ColumnDef("a", new TypeRef(ColumnType.Int32))
                    { Check = check }]),
            "script" => new Script(
                [new AddConstraint("t", check)]),
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };

        Assert.Throws<ArgumentException>(() =>
            DdlCompiler.Validate(node, Provider(provider)));
    }
}
