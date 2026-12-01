// Provenance (ORML-279, FULL, round 2): reviewer-authored, placed unchanged except this header. Admitted and fixed in this item:
// filter text with a NUL or a lone surrogate is refused by FilterOf (ParamName filter, index and condition position).
using System;
using System.Collections.Generic;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PartialIndexTextBoundaryAttackTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var sqlite in new[] { false, true })
        foreach (var unique in new[] { false, true })
        foreach (var terms in new[] { false, true })
        foreach (var text in new[]
                 {
                     "a\0b",
                     new string((char)0xD800, 1),
                     new string((char)0xDC00, 1)
                 })
        {
            yield return new object[] { sqlite, unique, terms, text };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Invalid_SQL_text_is_rejected_before_recording_the_index(
        bool sqlite, bool unique, bool terms, string text)
    {
        ISqlProvider provider = sqlite
            ? SqliteProvider.Instance
            : PostgresProvider.Instance;

        var builder = new MigrationBuilder(provider).DropIndex("earlier");
        var earlier = Assert.Single(builder.Nodes);

        IndexCondition[] filter =
        {
            IndexCondition.NotNull("ready"),
            IndexCondition.Of("status", IndexFilterOp.Equal, text)
        };

        // Current code fails here: no exception is thrown.
        Assert.ThrowsAny<ArgumentException>(
            () => Add(builder, unique, terms, filter));

        Assert.Same(earlier, Assert.Single(builder.Nodes));
    }

    private static void Add(
        MigrationBuilder builder,
        bool unique,
        bool terms,
        IndexCondition[] filter)
    {
        if (terms)
        {
            IndexTerm[] key = { IndexTerm.Asc("email") };
            if (unique)
                builder.CreateUniqueIndex("ix", "members", key, filter);
            else
                builder.CreateIndex("ix", "members", key, filter);
        }
        else
        {
            string[] key = { "email" };
            if (unique)
                builder.CreateUniqueIndex("ix", "members", key, filter);
            else
                builder.CreateIndex("ix", "members", key, filter);
        }
    }
}
