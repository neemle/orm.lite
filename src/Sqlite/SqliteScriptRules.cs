using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// ORML-386 (ADR a4b0ba86 v3): a Script is planned in full against the catalog as it is before any member runs, and the
// unit then runs the members in order. A member whose plan read a family of state that an earlier member of the same
// Script writes was planned from a state that no longer exists, so its plan is stale and the result silently differs
// from the members run one by one. Two refusals, one rule each, called by the planner when it validates every pending
// operation (before any unit begins) and by the unit when it plans a Script (for a caller that reaches PlanAsync
// without validating):
//  - a RenameTable is refused in any Script, whatever its siblings and however deep the Script is nested (its history
//    check cannot see triggers an earlier member installs);
//  - the members of a Script (nested Scripts flattened depth first) are refused when an earlier member writes a family
//    that a later member reads (SqliteFootprints), naming both members, the family and the remedy.
internal static class SqliteScriptRules
{
    internal static void Refuse(Script script)
    {
        if (Find(script) is { } rename)
            throw new NotSupportedException(string.Format(
                CultureInfo.InvariantCulture, SqliteHistoryDataLiterals.RefusedScriptRename, rename.From, rename.To));
        var members = new List<Node>();
        Flatten(script, members);
        var footprints = members.Select(SqliteFootprints.Of).ToList();
        for (var later = 1; later < members.Count; later++)
            for (var earlier = 0; earlier < later; earlier++)
            {
                var shared = footprints[earlier].Writes & footprints[later].Reads;
                if (shared == SqliteState.None) continue;
                throw new NotSupportedException(string.Format(
                    CultureInfo.InvariantCulture,
                    SqliteHistoryDataLiterals.RefusedScriptOverlap,
                    members[later].Name,
                    members[earlier].Name,
                    Family(shared)));
            }
    }

    private static void Flatten(Node node, List<Node> members)
    {
        if (node is Script script)
            foreach (var statement in script.Statements) Flatten(statement, members);
        else
            members.Add(node);
    }

    private static string Family(SqliteState shared) => string.Join(
        SqliteDataLiterals.ListSeparator,
        Enum.GetValues<SqliteState>().Where(s => s != SqliteState.None && shared.HasFlag(s)).Select(Describe));

    private static string Describe(SqliteState state) => state switch
    {
        SqliteState.Shape => SqliteHistoryDataLiterals.FamilyShape,
        SqliteState.Objects => SqliteHistoryDataLiterals.FamilyObjects,
        SqliteState.History => SqliteHistoryDataLiterals.FamilyHistory,
        SqliteState.Markers => SqliteHistoryDataLiterals.FamilyMarkers,
        _ => SqliteHistoryDataLiterals.FamilyRows,
    };

    private static RenameTable? Find(Node node) => node switch
    {
        RenameTable rename => rename,
        Script script => script.Statements.Select(Find).FirstOrDefault(found => found is not null),
        _ => null,
    };
}
