// Origin (803 provenance): (ORML-286, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SeamReview;

// Placed here: T1 and T5, which failed on the delivered code and now pass. T2, T3 and T4 of the same proposal are withheld (SYNTHETIC, see the 803 record).
public sealed class CrossCuttingSeamAttackTests
{
    private static ISqlProvider Provider(string id) =>
        id == "postgres"
            ? PostgresProvider.Instance
            : SqliteProvider.Instance;

    // T1 / X-1
    [Theory]
    [InlineData("postgres", "schema_migrations", false)]
    [InlineData("postgres", "schema_migrations", true)]
    [InlineData("sqlite", "schema_migrations", false)]
    [InlineData("sqlite", "schema_migrations", true)]
    [InlineData("sqlite", "SCHEMA_MIGRATIONS", false)]
    [InlineData("sqlite", "SCHEMA_MIGRATIONS", true)]
    public void Checked_add_column_on_owned_table_is_refused(
        string providerId,
        string table,
        bool inScript)
    {
        var check = new CheckDef(
            "ck_history_version",
            new Compare(
                CompareOp.NotEqual,
                new ColumnRef(MigrationRunner.VersionColumn),
                new StringLit("9000_blocked")));

        var column = new ColumnDef(
            "review_guard",
            new TypeRef(ColumnType.Bool))
        {
            Check = check,
        };

        Node operation = new AddColumn(table, column);
        if (inScript)
            operation = new Script([operation]);

        var refusal = Assert.Throws<LibraryOwnedObjectException>(
            () => DdlCompiler.Validate(operation, Provider(providerId)));

        Assert.Equal(table, refusal.Name);
    }

    // T5 / X-12
    [Theory]
    [InlineData("postgres", "builder")]
    [InlineData("postgres", "add")]
    [InlineData("postgres", "table")]
    [InlineData("postgres", "column")]
    [InlineData("postgres", "script")]
    [InlineData("sqlite", "builder")]
    [InlineData("sqlite", "add")]
    [InlineData("sqlite", "table")]
    [InlineData("sqlite", "column")]
    [InlineData("sqlite", "script")]
    public void Random_uuid_is_refused_in_check(
        string providerId,
        string route)
    {
        var provider = Provider(providerId);
        var predicate = ColumnPredicate.Less(
            ColumnValue.NewUuid(),
            ColumnValue.Uuid(
                new Guid("80000000-0000-0000-0000-000000000000")));

        Assert.Throws<ArgumentException>(() =>
        {
            if (route == "builder")
            {
                new MigrationBuilder(provider)
                    .AddCheckConstraint("t", "ck_random", predicate);
                return;
            }

            var check = new CheckDef("ck_random", predicate.ToNode());

            Node operation = route switch
            {
                "add" => new AddConstraint("t", check),

                "table" => new CreateTable(
                    "t",
                    [new ColumnDef("flag", new TypeRef(ColumnType.Bool))],
                    [check]),

                "column" => new AddColumn(
                    "t",
                    new ColumnDef("flag", new TypeRef(ColumnType.Bool))
                    {
                        Check = check,
                    }),

                "script" => new Script(
                    [new AddConstraint("t", check)]),

                _ => throw new ArgumentOutOfRangeException(nameof(route)),
            };

            DdlCompiler.Validate(operation, provider);
        });
    }
}
