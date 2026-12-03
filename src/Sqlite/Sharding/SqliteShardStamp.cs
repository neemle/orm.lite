using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The one-row stamp each shard file owns: the set id, the slot, the routing version and the slot count. It is what makes
/// a reopened file provably the file the layout names (a file of another set, slot or version, or an unstamped file, is
/// refused before a row is read), and it is written in the same transaction that creates the file's tables. Statements
/// are nodes; the table is the library's own, never the application's.
/// </summary>
internal static class SqliteShardStamp
{
    internal const string Table = "orm_shard_stamp";

    private static readonly string[] Columns = ["set_id", "slot", "route_version", "shard_count"];

    internal static IReadOnlyList<Node> Create(ShardSnapshot snapshot, int slot)
    {
        var defs = new Node[]
        {
            new ColumnDef(Columns[0], new TypeRef(ColumnType.Text), false),
            new ColumnDef(Columns[1], new TypeRef(ColumnType.Int32), false),
            new ColumnDef(Columns[2], new TypeRef(ColumnType.Int32), false),
            new ColumnDef(Columns[3], new TypeRef(ColumnType.Int32), false),
        };
        var row = new DataRow([
            new StringLit(snapshot.SetId.ToString("D", CultureInfo.InvariantCulture)), new IntLit(slot),
            new IntLit(snapshot.RoutingVersion), new IntLit(snapshot.Count),
        ]);
        var refs = Columns.Select(c => (Node)new ColumnRef(c)).ToArray();
        return [new CreateTable(Table, NodeList.Create(defs)), new InsertData(Table, NodeList.Create(refs), [row])];
    }

    internal static Node Read() =>
        new Select(NodeList.Of(Columns.Select(c => (Node)new ColumnRef(c))), new TableRef(Table));

    internal static (string Set, long Slot, long Version, long Count) Map(DbDataReader r) =>
        (r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3));

    /// <summary>Throws the identity refusal unless <paramref name="rows"/> is exactly the stamp this layout and slot expect.</summary>
    internal static void Require(
        IReadOnlyList<(string Set, long Slot, long Version, long Count)> rows, ShardSnapshot snapshot, int slot)
    {
        var expected = (snapshot.SetId, (long)slot, (long)snapshot.RoutingVersion, (long)snapshot.Count);
        var found = rows.Count == 1 && Guid.TryParse(rows[0].Set, out var set)
            && (set, rows[0].Slot, rows[0].Version, rows[0].Count) == expected;
        if (!found) throw Mismatch(slot, "the file's stamp does not name this set, slot, routing version and slot count.");
    }

    internal static ShardingRefusedException Mismatch(int slot, string reason) =>
        new(ShardingRefusalKind.IdentityMismatch, "open", reason, ShardSnapshot.IdOf(slot));
}
