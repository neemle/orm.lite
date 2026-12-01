// Provenance (ORML-279, FULL, round 1): reviewer-authored, placed unchanged except this header, one added
// `using Neemle.OrmLite.Nodes;` and the Skip constant with its use. Undefined_operator_is_rejected and
// Default_condition_is_rejected are admitted (fixed in this item). Different_predicates_have_different_reconcile_versions
// is HELD (section 803.8): the identity text of an entity index filter is ambiguous in code this item does not touch
// (IndexFilter.cs Identity, EntityDescriptor.cs Shape); routed to ORML-353 (D3), allow-listed in tests/unit-allowlist.txt.
using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PartialIndexAttackTests
{
    private const string Held = "HELD (section 803.8): ORML-353 owes an index filter identity that tells different "
        + "predicates apart (ORML-279 FULL round 1, finding F6, D3).";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Undefined_operator_is_rejected(bool unique, bool terms)
    {
        foreach (ISqlProvider provider in new ISqlProvider[]
                 { SqliteProvider.Instance, PostgresProvider.Instance })
        {
            var builder = new MigrationBuilder(provider);
            var condition = new IndexCondition("rank", (IndexFilterOp)999, 10L);

            var error = Assert.ThrowsAny<ArgumentException>(
                () => Add(builder, unique, terms, condition));

            Assert.Equal("filter", error.ParamName);
            Assert.Empty(builder.Nodes);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Default_condition_is_rejected(bool unique, bool terms)
    {
        foreach (ISqlProvider provider in new ISqlProvider[]
                 { SqliteProvider.Instance, PostgresProvider.Instance })
        {
            var builder = new MigrationBuilder(provider);

            var error = Assert.ThrowsAny<ArgumentException>(
                () => Add(builder, unique, terms, default(IndexCondition)));

            Assert.Equal("filter", error.ParamName);
            Assert.Empty(builder.Nodes);
        }
    }

    [Fact(Skip = Held)]
    public void Different_predicates_have_different_reconcile_versions()
    {
        var one = Schema(
            IndexCondition.Of(
                "status", IndexFilterOp.Equal, "a and status Equal b"));

        var two = Schema(
            IndexCondition.Of("status", IndexFilterOp.Equal, "a"),
            IndexCondition.Of("status", IndexFilterOp.Equal, "b"));

        // Establish that these are different predicates, then check the
        // actual identity used to name reconciliation contributions.
        Assert.NotEqual(
            Assert.Single(one.Indexes()),
            Assert.Single(two.Indexes()));

        Assert.NotEqual(one.IndexSetHash, two.IndexSetHash);
    }

    private static OrmSchema Schema(params IndexCondition[] filter)
    {
        var entity = EntityDescriptor.Of("Review.Member", "members", true)
            .Property("Email", "email", ColumnType.Text, false, false)
            .Property("Status", "status", ColumnType.Text, false, false)
            .Index("uq", true, false, "email")
            .Filter(filter);

        return OrmSchema.Of("review", entity);
    }

    private static void Add(
        MigrationBuilder builder,
        bool unique,
        bool terms,
        IndexCondition condition)
    {
        IndexCondition[] filter = { condition };

        if (terms)
        {
            IndexTerm[] key = { IndexTerm.Asc("email") };
            if (unique)
                builder.CreateUniqueIndex("uq", "members", key, filter);
            else
                builder.CreateIndex("ix", "members", key, filter);
        }
        else
        {
            string[] key = { "email" };
            if (unique)
                builder.CreateUniqueIndex("uq", "members", key, filter);
            else
                builder.CreateIndex("ix", "members", key, filter);
        }
    }
}
