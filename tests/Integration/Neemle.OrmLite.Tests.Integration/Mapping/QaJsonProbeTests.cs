namespace Neemle.OrmLite.Tests.Integration.Mapping;

// QA probe for ORML-309 (not part of the delivery): nested and scalar [JsonColumn] shapes, text escaping, and what a stored
// JSON null does to a non-nullable and a nullable column, on SQLite and PostgreSQL.
public sealed class QaJsonProbeTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Nested_scalar_and_null_documents(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            public enum Kind { A, B }

            public sealed record Inner(string Name, decimal Price, double Ratio, DateTime At, DateTimeOffset Off, Guid Key, Kind Kind, long Big, int[] Arr);

            public sealed record Outer(Inner Main, List<Inner> Items, Dictionary<string, Inner> ByName, Inner? Maybe,
                List<List<int>> Matrix, Dictionary<string, List<string>> Tags);

            public struct Pt { public int X { get; set; } public int Y { get; set; } }

            [Table("qa_docs")]
            public class Doc
            {
                public Guid Id { get; set; }

                [JsonColumn] public Outer Body { get; set; } = null!;

                [JsonColumn] public Outer? BodyOrNull { get; set; }

                [JsonColumn] public string Note { get; set; } = "";

                [JsonColumn] public int Count { get; set; }

                [JsonColumn] public Pt? Pin { get; set; }
            }

            public static class Scenario
            {
                private static Inner MakeInner(string name) => new(name, 12345.6789m, 0.1 + 0.2, new DateTime(2026, 12, 1, 3, 4, 5, DateTimeKind.Utc),
                    new DateTimeOffset(2026, 12, 1, 3, 4, 5, TimeSpan.FromHours(2)), new Guid(7, 0, 0, new byte[8]), Kind.B, long.MaxValue, [1, 2, 3]);

                private static async Task Exec(OrmContext db, string sql)
                {
                    await using var conn = await db.DataSource.OpenConnectionAsync();
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = sql;
                    await cmd.ExecuteNonQueryAsync();
                }

                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var lines = new List<string>();
                    var id = new Guid(1, 0, 0, new byte[8]);
                    var body = new Outer(MakeInner("m"), [MakeInner("i1"), MakeInner("i2")], new() { ["k"] = MakeInner("d") }, null,
                        [[1, 2], [], [3]], new() { ["t"] = ["a", "b"] });
                    const string note = "quote\" back\\slash\nline é \U0001F600 </script> \t tab";
                    await DocOrm.InsertAsync(db, new Doc { Id = id, Body = body, Note = note, Count = 42, Pin = new Pt { X = 1, Y = 2 } });
                    var read = (await DocOrm.GetAsync(db, id))!;
                    var w = (Outer o) => Neemle.JsonLite.JsonCodec.Write(o);
                    lines.Add("nested " + (w(read.Body) == w(body) ? "same" : "DIFF " + w(read.Body)));
                    lines.Add("note " + (read.Note == note ? "same" : "DIFF " + read.Note));
                    lines.Add("count " + read.Count + " pin " + read.Pin!.Value.X + "," + read.Pin.Value.Y);
                    lines.Add("bodyOrNull " + (read.BodyOrNull is null ? "null" : "set"));

                    await Exec(db, "UPDATE qa_docs SET body = 'null'");
                    try { var r = await DocOrm.GetAsync(db, id); lines.Add("json-null in non-null record: returned " + (r!.Body is null ? "null body" : "body")); }
                    catch (Exception e) { lines.Add("json-null in non-null record: threw " + e.GetType().Name); }

                    await Exec(db, "UPDATE qa_docs SET body = '{}'");
                    try { var r = await DocOrm.GetAsync(db, id); lines.Add("empty object in record: returned " + (r!.Body is null ? "null body" : "body")); }
                    catch (Exception e) { lines.Add("empty object in record: threw " + e.GetType().Name); }

                    await Exec(db, "UPDATE qa_docs SET body = '1'");
                    try { var r = await DocOrm.GetAsync(db, id); lines.Add("scalar in record: returned"); }
                    catch (Exception e) { lines.Add("scalar in record: threw " + e.GetType().Name); }

                    await Exec(db, "UPDATE qa_docs SET pin = 'null'");
                    try { var r = await DocOrm.GetAsync(db, id); lines.Add("json-null in nullable struct: returned " + (r!.Pin is null ? "null" : "value")); }
                    catch (Exception e) { lines.Add("json-null in nullable struct: threw " + e.GetType().Name); }
                    return lines;
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(string.Join("\n", [
            "nested same", "note same", "count 42 pin 1,2", "bodyOrNull null",
            "json-null in non-null record: returned null body", "empty object in record: returned body",
            "scalar in record: threw JsonLiteException", "json-null in nullable struct: threw JsonLiteException"]), string.Join("\n", actual));
    }
}
