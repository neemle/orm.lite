using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration;

public sealed record Branch(long Id, long? ParentId, string Name, int Rank);

public sealed record Leaf(long Id, long BranchId, string Label);

// Registered by table and columns only: no descriptor, so no key to walk a hierarchy by.
public sealed record Loose(long Id, long? ParentId);

// A view row: a branch and one of its leaves (a view defined from a branch query with a Join).
public sealed record BranchLeaf(long Id, long LeafId);

// A row of a table named like the walk of a tree read (orm_hierarchy); never created, only refused.
public sealed record Walked(long Id);

// A branch read with three more mapped columns named like the walk of a tree read: orm_depth, orm_key, orm_parent.
public sealed record DeepBranch(long Id, long? ParentId, long OrmDepth, long OrmKey, long OrmParent);

// Tree rows whose read returns a name the walk would otherwise use: a calculated field read as orm_depth; a mapped
// orm_depth beside a calculated field read as orm_depth_1; mapped orm_key, orm_key_1 and a case variant ORM_DEPTH.
public sealed record CalcTree(long Id, long? ParentId, string Name, string Low);

public sealed record CalcTree2(long Id, long? ParentId, long OrmDepth, string Name, string Low);

public sealed record CollTree(long Id, long? ParentId, long K, long K1, long D);

// A descriptor with no [Key] column.
public sealed record Keyless(long Id, long? ParentId);

// A soft-deleted tree row: reads add "deleted_at IS NULL" unless IncludingDeleted.
public sealed record SoftBranch(long Id, long? ParentId, DateTime? DeletedAt);

internal static class QueryModel
{
    static QueryModel()
    {
        OrmMeta.Register<Branch>(EntityDescriptor.Of(typeof(Branch).FullName!, "branches", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Rank", "rank", ColumnType.Int32, false, false));
        OrmMeta.Register<Leaf>(EntityDescriptor.Of(typeof(Leaf).FullName!, "leaves", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("BranchId", "branch_id", ColumnType.Int64, false, false)
            .Property("Label", "label", ColumnType.Text, false, false));
        OrmMeta.Register<SoftBranch>(EntityDescriptor.Of(typeof(SoftBranch).FullName!, "soft_branches", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "soft_branch"));
        OrmMeta.Register<Loose>("loose", p => p == "ParentId" ? "parent_id" : p.ToLowerInvariant(), ["id", "parent_id"]);
        OrmMeta.Register<BranchLeaf>("branch_leaf", p => p == "LeafId" ? "leaf_id" : "id", ["id", "leaf_id"]);
        OrmMeta.Register<Walked>("orm_hierarchy", _ => "id", ["id"]);
        OrmMeta.Register<DeepBranch>(EntityDescriptor.Of(typeof(DeepBranch).FullName!, "branches", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("OrmDepth", "orm_depth", ColumnType.Int64, false, false)
            .Property("OrmKey", "orm_key", ColumnType.Int64, false, false)
            .Property("OrmParent", "orm_parent", ColumnType.Int64, false, false));
        OrmMeta.Register<CalcTree>(EntityDescriptor.Of(typeof(CalcTree).FullName!, "calc_tree", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .CalculatedLower("Low", "orm_depth", "Name"));
        OrmMeta.Register<CalcTree2>(EntityDescriptor.Of(typeof(CalcTree2).FullName!, "calc_tree", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("OrmDepth", "orm_depth", ColumnType.Int64, false, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .CalculatedLower("Low", "orm_depth_1", "Name"));
        OrmMeta.Register<CollTree>(EntityDescriptor.Of(typeof(CollTree).FullName!, "coll_tree", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false)
            .Property("K", "orm_key", ColumnType.Int64, false, false)
            .Property("K1", "orm_key_1", ColumnType.Int64, false, false)
            .Property("D", "ORM_DEPTH", ColumnType.Int64, false, false));
        OrmMeta.Register<Keyless>(EntityDescriptor.Of(typeof(Keyless).FullName!, "keyless", true)
            .Property("Id", "id", ColumnType.Int64, false, false)
            .Property("ParentId", "parent_id", ColumnType.Int64, true, false));
    }

    internal static Query<Branch> Branches(OrmContext db) => new(db, MapBranch);

    internal static Query<Leaf> Leaves(OrmContext db) => new(db, MapLeaf);

    // A masked column reads as NULL; it maps to -1 so a masked read can be told from a stored value.
    internal static Query<DeepBranch> DeepBranches(OrmContext db) => new(db, r => new(
        Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))),
        r.IsDBNull(r.GetOrdinal("parent_id")) ? null : Convert.ToInt64(r.GetValue(r.GetOrdinal("parent_id"))),
        Long(r, "orm_depth"), Long(r, "orm_key"), Long(r, "orm_parent")));

    internal static Query<CalcTree> CalcTrees(OrmContext db) => new(db, r => new(
        Long(r, "id"), Parent(r), r.GetString(r.GetOrdinal("name")), r.GetString(r.GetOrdinal("orm_depth"))));

    internal static Query<CalcTree2> CalcTrees2(OrmContext db) => new(db, r => new(
        Long(r, "id"), Parent(r), Long(r, "orm_depth"), r.GetString(r.GetOrdinal("name")),
        r.GetString(r.GetOrdinal("orm_depth_1"))));

    internal static Query<CollTree> CollTrees(OrmContext db) => new(db, r => new(
        Long(r, "id"), Parent(r), Long(r, "orm_key"), Long(r, "orm_key_1"), Long(r, "ORM_DEPTH")));

    private static long? Parent(DbDataReader r) =>
        r.IsDBNull(r.GetOrdinal("parent_id")) ? null : Convert.ToInt64(r.GetValue(r.GetOrdinal("parent_id")));

    private static long Long(DbDataReader r, string column) =>
        r.IsDBNull(r.GetOrdinal(column)) ? -1 : Convert.ToInt64(r.GetValue(r.GetOrdinal(column)));

    internal static Query<SoftBranch> SoftBranches(OrmContext db) =>
        new(db, r => new(Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))),
            r.IsDBNull(r.GetOrdinal("parent_id")) ? null : Convert.ToInt64(r.GetValue(r.GetOrdinal("parent_id"))), null));

    internal static Query<Loose> Looses(OrmContext db) => new(db, _ => throw new NotSupportedException());

    internal static Query<Keyless> Keylesses(OrmContext db) => new(db, _ => throw new NotSupportedException());

    internal static Branch MapBranch(DbDataReader r)
    {
        var parent = r.GetOrdinal("parent_id");
        return new(Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))),
            r.IsDBNull(parent) ? null : Convert.ToInt64(r.GetValue(parent)),
            r.GetString(r.GetOrdinal("name")),
            Convert.ToInt32(r.GetValue(r.GetOrdinal("rank"))));
    }

    internal static Leaf MapLeaf(DbDataReader r) =>
        new(Convert.ToInt64(r.GetValue(r.GetOrdinal("id"))), Convert.ToInt64(r.GetValue(r.GetOrdinal("branch_id"))),
            r.GetString(r.GetOrdinal("label")));

    // Two trees and a two-row cycle:
    //   1 root ── 2 ── 4 ── 6
    //          │     └ 5
    //          └ 3
    //   10 second root ── 11
    //   20 ⇄ 21 (each the other's parent)
    internal static readonly Branch[] Forest =
    [
        new(1, null, "root", 1), new(2, 1, "left", 2), new(3, 1, "right", 3), new(4, 2, "left.a", 4),
        new(5, 2, "left.b", 5), new(6, 4, "left.a.x", 6), new(10, null, "second", 1), new(11, 10, "second.a", 2),
        new(20, 21, "loop.a", 1), new(21, 20, "loop.b", 1),
    ];

    internal static readonly Leaf[] Leaves3 = [new(1, 2, "hot"), new(2, 3, "cold"), new(3, 11, "hot")];

    internal static async Task SeedAsync(OrmContext db)
    {
        await Branches(db).InsertManyAsync(Forest.Select(b => new Row<Branch>()
            .With(x => x.Id, b.Id).With(x => x.ParentId, b.ParentId).With(x => x.Name, b.Name).With(x => x.Rank, b.Rank))
            .ToList());
        await Leaves(db).InsertManyAsync(Leaves3.Select(l => new Row<Leaf>()
            .With(x => x.Id, l.Id).With(x => x.BranchId, l.BranchId).With(x => x.Label, l.Label)).ToList());
    }
}
