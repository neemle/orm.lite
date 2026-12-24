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
//   SELECT <the mapped columns, or the query's column list>, h.orm_depth
//   FROM t JOIN orm_hierarchy h ON t.key = h.orm_key
//   WHERE h.orm_depth > max OR (<the query's filters> AND h.orm_depth >= first)
//   ORDER BY h.orm_depth, t.key
//
// The walk carries keys only, and the rows are read from the table itself, so the query's own filters (a correlated
// WhereExists included) mean what they mean in any other read. The walk stops one row past the depth bound. That row is
// always returned, filters or not, so a hierarchy deeper than the bound, or one with a cycle, is seen by the reader and
// refused instead of being cut short in silence. The walk's columns take names the read does not return (orm_key_1 when
// the entity maps orm_key or a calculated field is read as orm_key, and so on), and the read lists the mapped columns
// instead of *, so a filter, a mask or a returned column never meets a walk column of the same name; the reader takes
// the depth by position.
internal static class HierarchyStatement
{
    internal const string Name = "orm_hierarchy";

    internal const int DefaultMaxDepth = 1000;

    internal sealed record Shape(
        string Table,
        string KeyColumn,
        string ParentColumn,
        bool Ancestors,
        bool IncludeSelf,
        int MaxDepth,
        IReadOnlyCollection<string> Mapped);

    internal static Select Build(Shape shape, Param anchor, IEnumerable<Node> selected, IEnumerable<Node> filters,
        IEnumerable<CommonTable> outer, QueryScope scope = QueryScope.None)
    {
        var walkScope = scope | QueryScope.IncludeDeleted;
        var table = new TableRef(shape.Table);
        var walked = new TableRef(Name);
        // What the read returns: the mapped columns, or the query's list (mapped columns, masks and calculated fields
        // under their aliases). The walk's names avoid every one of those names.
        var columns = selected
            .SelectMany(n => n is Star ? shape.Mapped.Select(c => (Node)new ColumnRef(c)) : new[] { n }).ToList();
        var taken = shape.Mapped.Concat(columns.OfType<Aliased>().Select(a => a.Alias)).ToList();
        var names = new WalkNames(Free("orm_key", taken), Free("orm_parent", taken), Free("orm_depth", taken));
        var key = new ColumnRef(shape.KeyColumn, table);
        var seed = new Select(
            Walk(shape, table, new IntLit(0), names),
            table,
            new Where(NodeList.Of([new Compare(CompareOp.Equal, key, anchor)]))) { Scope = walkScope };
        var next = shape.Ancestors
            ? new Compare(CompareOp.Equal, key, new ColumnRef(names.Parent, walked))
            : new Compare(CompareOp.Equal, new ColumnRef(shape.ParentColumn, table), new ColumnRef(names.Key, walked));
        var depth = new ColumnRef(names.Depth, walked);
        var step = new Select(
            Walk(shape, table, new Plus(depth, new IntLit(1)), names),
            table,
            new Where(NodeList.Of([new Compare(CompareOp.LessOrEqual, depth, new IntLit(shape.MaxDepth))])),
            Joins: NodeList.Of([new InnerJoin(walked, next)])) { Scope = walkScope };
        var kept = filters.Append(new Compare(CompareOp.GreaterOrEqual, depth, new IntLit(shape.IncludeSelf ? 0 : 1)))
            .Aggregate((left, right) => new And(left, right));
        return new Select(
            NodeList.Of(columns.Append(depth)),
            table,
            new Where(NodeList.Of([new Or(new Compare(CompareOp.Greater, depth, new IntLit(shape.MaxDepth)), kept)])),
            new OrderBy(NodeList.Of([new OrderTerm(depth, false), new OrderTerm(key, false)])),
            Joins: NodeList.Of([
                new InnerJoin(walked, new Compare(CompareOp.Equal, key, new ColumnRef(names.Key, walked)))]),
            With: new With(NodeList.Of(outer.Append(new CommonTable(Name, new UnionAll(seed, step)))), Recursive: true));
    }

    // The name, or the first of name_1, name_2, ... that the read does not already return (ignoring case).
    private static string Free(string name, IReadOnlyCollection<string> taken)
    {
        var free = name;
        for (var n = 1; taken.Contains(free, StringComparer.OrdinalIgnoreCase); n++) free = name + "_" + n;
        return free;
    }

    private sealed record WalkNames(string Key, string Parent, string Depth);

    private static NodeList Walk(Shape shape, TableRef table, Node depth, WalkNames names) =>
        NodeList.Of([
            new Aliased(new ColumnRef(shape.KeyColumn, table), names.Key),
            new Aliased(new ColumnRef(shape.ParentColumn, table), names.Parent),
            new Aliased(depth, names.Depth),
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
