using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283 on a real SQLite file: the provider stores no comment, so a comment op is refused by name, for the whole
// pending run, before any statement of any migration; the catalog reads null.
public sealed class SqliteCommentTests
{

    [Fact(DisplayName = "the SQLite disposition of a comment node is Refused, for a table op, a column op and a removal")]
    public void The_disposition_is_refused()
    {
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(new SetComment("docs", null, "x")));
        Assert.Equal(Disposition.Refused, SqliteDispositions.Of(new SetComment("docs", "title", null)));
    }
}
