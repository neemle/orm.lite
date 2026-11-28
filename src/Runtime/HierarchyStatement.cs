#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// AncestorsAsync and DescendantsAsync as one statement on the database's own recursive common table expression:
//
//   WITH RECURSIVE orm_hierarchy AS (
//     SELECT t.key AS orm_key, t.parent AS orm_parent, 0 AS orm_depth FROM t WHERE t.key = @anchor
//     UNION ALL
//     SELECT t.key, t.parent, h.orm_depth + 1 FROM t JOIN orm_hierarchy h ON <the next row up or down>
//     WHERE h.orm_depth <= max)
//   SELECT ..., h.orm_depth FROM t JOIN orm_hierarchy h ON t.key = h.orm_key
//   WHERE h.orm_depth > max OR (<the query's filters> AND h.orm_depth >= first)
//   ORDER BY h.orm_depth, t.key
//
// The walk carries keys only, and the rows are read from the table itself, so the query's own filters (a correlated
// WhereExists included) mean what they mean in any other read. The walk stops one row past the depth bound. That row is
// always returned, filters or not, so a hierarchy deeper than the bound, or one with a cycle, is seen by the reader and
// refused instead of being cut short in silence.
internal static class HierarchyStatement
{
    internal const string Name = "orm_hierarchy";

    internal const string Depth = "orm_depth";

    private const string Key = "orm_key";

    private const string Parent = "orm_parent";

    internal const int DefaultMaxDepth = 1000;

    internal sealed record Shape(
        string Table,
        string KeyColumn,
        string ParentColumn,
        bool Ancestors,
        bool IncludeSelf,
        int MaxDepth);

    internal static Select Build(Shape shape, Param anchor, IEnumerable<Node> selected, IEnumerable<Node> filters,
        IEnumerable<CommonTable> outer)
    {
        var table = new TableRef(shape.Table);
        var walked = new TableRef(Name);
        var key = new ColumnRef(shape.KeyColumn, table);
        var seed = new Select(
            Walk(shape, table, new IntLit(0)),
            table,
            new Where(NodeList.Of([new Compare(CompareOp.Equal, key, anchor)])));
        var next = shape.Ancestors
            ? new Compare(CompareOp.Equal, key, new ColumnRef(Parent, walked))
            : new Compare(CompareOp.Equal, new ColumnRef(shape.ParentColumn, table), new ColumnRef(Key, walked));
        var depth = new ColumnRef(Depth, walked);
        var step = new Select(
            Walk(shape, table, new Plus(depth, new IntLit(1))),
            table,
            new Where(NodeList.Of([new Compare(CompareOp.LessOrEqual, depth, new IntLit(shape.MaxDepth))])),
            Joins: NodeList.Of([new InnerJoin(walked, next)]));
        var kept = filters.Append(new Compare(CompareOp.GreaterOrEqual, depth, new IntLit(shape.IncludeSelf ? 0 : 1)))
            .Aggregate((left, right) => new And(left, right));
        return new Select(
            NodeList.Of(selected.Append(depth)),
            table,
            new Where(NodeList.Of([new Or(new Compare(CompareOp.Greater, depth, new IntLit(shape.MaxDepth)), kept)])),
            new OrderBy(NodeList.Of([new OrderTerm(depth, false), new OrderTerm(key, false)])),
            Joins: NodeList.Of([new InnerJoin(walked, new Compare(CompareOp.Equal, key, new ColumnRef(Key, walked)))]),
            With: new With(NodeList.Of(outer.Append(new CommonTable(Name, new UnionAll(seed, step)))), Recursive: true));
    }

    private static NodeList Walk(Shape shape, TableRef table, Node depth) =>
        NodeList.Of([
            new Aliased(new ColumnRef(shape.KeyColumn, table), Key),
            new Aliased(new ColumnRef(shape.ParentColumn, table), Parent),
            new Aliased(depth, Depth),
        ]);

    internal static List<T> Checked<T>(List<(T Row, long Depth)> rows, Shape shape)
    {
        if (rows.Count > 0 && rows[^1].Depth > shape.MaxDepth)
            throw new InvalidOperationException(
                $"the {(shape.Ancestors ? "ancestors" : "descendants")} of the row read from {shape.Table} go deeper "
                + $"than {shape.MaxDepth} levels, or the rows form a cycle; no rows were returned. Pass a larger "
                + "maxDepth for a deeper hierarchy, or repair the cycle in the parent column.");
        return rows.Select(row => row.Row).ToList();
    }
}
