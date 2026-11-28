// What this file shows
//   A tree stored the plain way, one parent column per row, read whole in one statement each way: everything below a
//   row (DescendantsAsync) and the path from a row up to its root (AncestorsAsync). It is chapter 17a of the output.
//
// Library features exercised here
//   Query<T>.DescendantsAsync(parentKey, anchorKey) and AncestorsAsync(parentKey, anchorKey, includeSelf): one
//       WITH RECURSIVE statement on the database's own recursion (capability CommonTableExpression, Native on both
//       providers). Rows come back by depth (1 = the children, or the parent), then by key. A walk deeper than
//       maxDepth (1000 unless given), which is also what a cycle in the parent column looks like, is refused.
//   Query<T>.AsCte(name) and db.Query(cte): a filtered query named once and read as WITH name AS (...).
//
// What to notice in the output
//   - below books: the two children first (fiction, science), then the grandchildren (fantasy, poetry), then the one
//     great-grandchild; the second tree (music, jazz) never appears.
//   - above epic fantasy: the row itself (asked for with includeSelf), its parent, and so on to the root.
//   - 2 under fiction: the rows of this run's first tree named as one read (first_tree), then filtered by parent.

using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

// A category in a tree: ParentId is the key of the category above it, or null for a root. Table "categories".
[Table("categories")]
public sealed class Category
{
    [Key] public long Id { get; set; }

    public long? ParentId { get; set; }

    public string Name { get; set; } = "";
}

internal static class HierarchyChapter
{
    public static async Task<bool> RunAsync(OrmContext db)
    {
        // Keys from a random base, so a second run against a database that kept its rows inserts new ones; the order
        // inside a level is the order of these offsets on both providers.
        var root = Random.Shared.NextInt64(1, 1L << 40) * 100;
        (long Id, long? Parent, string Name)[] rows =
        [
            (root, null, "books"), (root + 1, root, "fiction"), (root + 2, root, "science"),
            (root + 3, root + 1, "fantasy"), (root + 4, root + 1, "poetry"), (root + 5, root + 3, "epic fantasy"),
            (root + 50, null, "music"), (root + 51, root + 50, "jazz"),
        ];
        foreach (var (id, parent, name) in rows)
            await CategoryOrm.InsertAsync(db, new Category { Id = id, ParentId = parent, Name = name });

        var below = await CategoryOrm.Query(db).DescendantsAsync(c => c.ParentId, root);
        var above = await CategoryOrm.Query(db).AncestorsAsync(c => c.ParentId, root + 5, includeSelf: true);
        // The rows of this run's first tree as a named read, then filtered: the children of fiction.
        var (fiction, secondTree) = (root + 1, root + 50);
        var firstTree = CategoryOrm.Query(db).Where(c => c.Id >= root && c.Id < secondTree).AsCte("first_tree");
        var underFiction = await db.Query(firstTree).Where(c => c.ParentId == fiction).CountAsync();

        var belowText = string.Join(", ", below.Select(c => c.Name));
        var aboveText = string.Join(", ", above.Select(c => c.Name));
        Console.WriteLine($"17a. hierarchy: below books {belowText}; above epic fantasy {aboveText}; {underFiction} under fiction");
        // Expected: the subtree level by level, the lineage nearest first, and fantasy and poetry under fiction.
        return belowText == "fiction, science, fantasy, poetry, epic fantasy"
            && aboveText == "epic fantasy, fantasy, fiction, books"
            && underFiction == 2;
    }
}
