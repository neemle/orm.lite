using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

internal static class StreamingDemo
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var scratch = await GraphDemoDatabase.OpenAsync(args.FirstOrDefault() ?? "sqlite");
        bool ok;
        await using (scratch)
        {
            var db = scratch.Context;
            await db.MigrateAsync();
            ok = await StreamAsync(db);
        }

        ok &= scratch.CleanupSucceeded;
        Console.WriteLine(ok ? "streaming chapter ok; scratch removed" : "streaming chapter FAILED");
        return ok ? 0 : 1;
    }

    private static async Task<bool> StreamAsync(OrmContext db)
    {
        foreach (var word in new[] { "a", "b", "c", "d", "e" })
            await NoteOrm.InsertAsync(db, new Note { Id = Guid.NewGuid(), Title = "stream " + word, Body = word });
        var mapped = 0;
        var stream = NoteOrm.Query(db).Where(n => n.Title.StartsWith("stream "))
            .OrderBy(n => n.Title).StreamProjectAsync([n => n.Body], reader =>
            {
                mapped++;
                return reader.GetString(0);
            });
        var cursor = stream.GetAsyncEnumerator();
        var first = await cursor.MoveNextAsync() && cursor.Current == "a";
        var early = mapped == 1 && !cursor.Completion.IsCompleted;
        await cursor.DisposeAsync();
        var stopped = await cursor.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        var released = stopped is { Reason: QueryStreamStopReason.Disposed, RowsYielded: 1, CleanupSucceeded: true }
            && await NoteOrm.Query(db).Where(n => n.Title.StartsWith("stream ")).CountAsync()
                .WaitAsync(TimeSpan.FromSeconds(10)) == 5;
        var all = new List<string>();
        await foreach (var body in stream) all.Add(body);
        var ok = first && early && released && string.Concat(all) == "abcde";
        Console.WriteLine($"35. streaming: the first of 5 rows arrives alone and an early stop releases: {Word(ok)}");
        return ok;
    }

    private static string Word(bool ok) => ok ? "ok" : "FAILED";
}
