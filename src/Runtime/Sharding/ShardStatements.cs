using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>The four statements of a sharded table, built as nodes (never as text) with BOTH keys bound: a row is
/// addressed by its routing key and its primary key together, so the same Guid in two slots, or two keys in one slot,
/// never meet.</summary>
internal static class ShardStatements
{
    private const string ShardAlias = "ks";

    private const string IdAlias = "ki";

    internal static Node Insert<T>(ShardBinding<T> binding, object?[] values) where T : class =>
        EntityStatements.Insert(binding.Descriptor, values);

    internal static Node Get<T>(ShardBinding<T> binding, long shard, Guid id) where T : class
    {
        var d = binding.Descriptor;
        var columns = NodeList.Of(d.Columns.Select(c => (Node)new ColumnRef(c.Column)));
        return new Select(columns, new TableRef(d.Table), KeyWhere(binding, 0, shard, id));
    }

    internal static Node Update<T>(ShardBinding<T> binding, long shard, Guid id, object?[] values) where T : class
    {
        var d = binding.Descriptor;
        var assignments = new List<Node>();
        for (var i = 0; i < d.Columns.Count; i++)
        {
            var column = d.Columns[i];
            if (column.Key || column.Property == binding.ShardColumn.Property) continue;
            var parameter = new Param(assignments.Count, values[i], "s" + assignments.Count);
            assignments.Add(new Assignment(new ColumnRef(column.Column), parameter));
        }
        return new Update(new TableRef(d.Table), NodeList.Of(assignments), KeyWhere(binding, assignments.Count, shard,
            id));
    }

    internal static Node Delete<T>(ShardBinding<T> binding, long shard, Guid id) where T : class =>
        new Delete(new TableRef(binding.Descriptor.Table), KeyWhere(binding, 0, shard, id));

    private static Where KeyWhere<T>(ShardBinding<T> binding, int first, long shard, Guid id) where T : class =>
        new(NodeList.Of(
        [
            new Compare(CompareOp.Equal, new ColumnRef(binding.ShardColumn.Column), new Param(first, shard,
                ShardAlias)),
            new Compare(CompareOp.Equal, new ColumnRef(binding.IdColumn.Column), new Param(first + 1, id, IdAlias)),
        ]));
}
