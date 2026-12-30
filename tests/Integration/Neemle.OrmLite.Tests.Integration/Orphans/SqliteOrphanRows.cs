using Neemle.OrmLite.Tests.Orphans;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Orphans;

internal static class SqliteOrphanRows
{
    internal static Query<OrphanReadRow<T>> Query<T>(OrphanReadDatabase database) =>
        new Query<OrphanReadRow<T>>(database.Context, OrphanReadModel<T>.Map)
            .Where(row => row.Id == OrphanReadDatabase.Root);

    internal static void Root<T>(OrphanReadRow<T> row, string name = "root") =>
        Stored(row, OrphanReadDatabase.Root, null, name);

    internal static void Child<T>(OrphanReadRow<T> row, string name = "child") =>
        Stored(row, OrphanReadDatabase.Child, OrphanReadDatabase.Root, name);

    internal static async Task<T> One<T>(IAsyncEnumerable<T> stream)
    {
        var rows = new List<T>();
        await foreach (var row in stream) rows.Add(row);
        return Assert.Single(rows);
    }

    private static void Stored<T>(OrphanReadRow<T> row, Guid id, Guid? parent, string name)
    {
        Assert.Equal(id, row.Id);
        Assert.Equal(parent, row.ParentId);
        Assert.Equal(name, row.Name);
    }
}
