// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S6: hostile text, a hostile column name and a hostile JSON key stay inside their quotes in the SQLite text.
public sealed class AttackHostileTextRenderTests
{
    [Fact(DisplayName = "ATTACK S6 hostile text, name and key stay inside their quotes")]
    public void Hostile_text_name_and_key_stay_inside_their_quotes()
    {
        const string hostile = "x'); DROP TABLE t; --{0}@p0:x$1?\\";
        var equal = ColumnPredicate.Equal(ColumnValue.Column("a\"b"), ColumnValue.Text(hostile));
        var sql = SqliteProvider.Instance.CreateSerializer().Fragment(equal.ToNode());
        Assert.Equal("\"a\"\"b\" = 'x''); DROP TABLE t; --{0}@p0:x$1?\\'", sql);

        var key = ColumnValue.JsonKeyValue("doc", new JsonKey("k'}\"\\{0}"));
        var read = SqliteProvider.Instance.CreateSerializer().Fragment(ColumnPredicate.Equal(key, ColumnValue.Text("v")).ToNode());
        Assert.Contains("'k''}\"\\{0}'", read, StringComparison.Ordinal);
    }
}
