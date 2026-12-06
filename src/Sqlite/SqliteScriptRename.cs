using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// ORML-386: a Script is planned in full against the catalog as it is before any member runs, so the history check of
// a RenameTable that is a member cannot see triggers an earlier member installs. On SQLite a RenameTable is therefore
// its own operation of a migration and is refused as a member of a Script, whatever its siblings and however deep the
// Script is nested. One refusal, called by the planner when it validates every pending operation (before any unit
// begins) and by the unit when it plans a Script (for a caller that reaches PlanAsync without validating), so that
// the backstop too refuses the outermost Script before any member is planned.
internal static class SqliteScriptRename
{
    internal static void Refuse(Script script)
    {
        if (Find(script) is { } rename)
            throw new NotSupportedException(string.Format(
                CultureInfo.InvariantCulture, SqliteHistoryDataLiterals.RefusedScriptRename, rename.From, rename.To));
    }

    private static RenameTable? Find(Node node) => node switch
    {
        RenameTable rename => rename,
        Script script => script.Statements.Select(Find).FirstOrDefault(found => found is not null),
        _ => null,
    };
}
