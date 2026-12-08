namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521: a variant's upsert with RETURNING (a versioned Guid-key root and a generated-key root with a unique code)
// and a generated int key past its range on a variant insert, characterized on both providers. A scenario returns the
// lines of what docs/entities.md states (listed by hand in the test) and "obs: " lines for what no document states,
// which the test records and does not assert. Declarations only, appended to the one fixture compile by
// RootFamilyFixture.Model(); the text starts with a newline because the raw string it follows ends without one.
internal static class RootFamilyWriteModel
{
    internal const string Text = """

        public static class WriteScenarios
        {
            public static string Describe(List<object?[]> rows) =>
                rows.Count == 0 ? "no row" : rows.Count + " row " + string.Join(" ", rows[0]);
        }

        public static class VersionedUpsertScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Doc? d) => d switch
            {
                Memo m => "memo " + m.Title + " " + m.Author + " v" + m.Rev,
                Note n => "note " + n.Title + " " + n.Pages + " v" + n.Rev,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await MemoOrm.InsertAsync(db, new Memo { Id = Id(1), Title = "m", Author = "a" });
                await NoteOrm.InsertAsync(db, new Note { Id = Id(2), Title = "n", Pages = 3 });

                var own = await MemoOrm.Query(db).UpsertAsync(
                    new Row<Memo>().With(x => x.Id, Id(1)).With(x => x.Title, "m-up").With(x => x.Rev, 5L),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Memo>.Inserted(x => x.Title)],
                    [x => x.Title, x => x.Rev]);
                lines.Add("own-kind upsert: " + WriteScenarios.Describe(own));
                lines.Add("memo after: " + Show(await MemoOrm.GetAsync(db, Id(1))));

                var other = await NoteOrm.Query(db).UpsertAsync(
                    new Row<Note>().With(x => x.Id, Id(1)).With(x => x.Title, "hijack").With(x => x.Rev, 5L),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Note>.Inserted(x => x.Title)], [x => x.Title]);
                lines.Add("other-variant upsert: " + WriteScenarios.Describe(other));
                lines.Add("memo after the other-variant upsert: " + Show(await MemoOrm.GetAsync(db, Id(1))));
                lines.Add("rows: " + await DocOrm.Query(db).CountAsync()
                    + ", notes: " + await NoteOrm.Query(db).CountAsync());

                var fresh = await MemoOrm.Query(db).UpsertAsync(
                    new Row<Memo>().With(x => x.Id, Id(3)).With(x => x.Title, "f").With(x => x.Author, "z")
                        .With(x => x.Rev, 5L),
                    [x => x.Id], OnConflict.DoUpdate, [UpsertSet<Memo>.Inserted(x => x.Title)], [x => x.Rev]);
                lines.Add("obs: a new row upserted with version 5 returns " + WriteScenarios.Describe(fresh)
                    + ", stored " + Show(await MemoOrm.GetAsync(db, Id(3))));
                return lines;
            }
        }

        [SingleTable("m521_racks", "kind")]
        [Index("Code", Unique = true)]
        public abstract class Rack
        {
            [Key, DatabaseGenerated] public long Id { get; set; }
            public string Code { get; set; } = "";
            public string Title { get; set; } = "";
        }

        [Variant("small")] public sealed class RackSmall : Rack { public int Slots { get; set; } }

        [Variant("large")] public sealed class RackLarge : Rack { public int Bays { get; set; } }

        public static class GeneratedUpsertScenario
        {
            private static string Show(Rack? r) => r switch
            {
                RackSmall s => "small " + s.Title + " " + s.Slots,
                RackLarge l => "large " + l.Title + " " + l.Bays,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                var small = new RackSmall { Code = "c1", Title = "s", Slots = 2 };
                await RackSmallOrm.InsertAsync(db, small);
                await RackLargeOrm.InsertAsync(db, new RackLarge { Code = "c2", Title = "l", Bays = 4 });

                var own = await RackSmallOrm.Query(db).UpsertAsync(
                    new Row<RackSmall>().With(x => x.Code, "c1").With(x => x.Title, "s-up"),
                    [x => x.Code], OnConflict.DoUpdate, [UpsertSet<RackSmall>.Inserted(x => x.Title)], [x => x.Title]);
                lines.Add("own-kind upsert: " + WriteScenarios.Describe(own));
                lines.Add("small after: " + Show(await RackSmallOrm.GetAsync(db, small.Id)));

                var other = await RackLargeOrm.Query(db).UpsertAsync(
                    new Row<RackLarge>().With(x => x.Code, "c1").With(x => x.Title, "hijack"),
                    [x => x.Code], OnConflict.DoUpdate, [UpsertSet<RackLarge>.Inserted(x => x.Title)], [x => x.Title]);
                lines.Add("other-variant upsert: " + WriteScenarios.Describe(other));
                lines.Add("small after the other-variant upsert: "
                    + Show(await RackSmallOrm.GetAsync(db, small.Id)));
                lines.Add("rows: " + await RackOrm.Query(db).CountAsync());

                var key = await RackSmallOrm.Query(db).UpsertAsync(
                    new Row<RackSmall>().With(x => x.Code, "c1").With(x => x.Title, "s-key"),
                    [x => x.Code], OnConflict.DoUpdate, [UpsertSet<RackSmall>.Inserted(x => x.Title)], [x => x.Id]);
                lines.Add("obs: returning the generated key of an own-kind conflict gives "
                    + WriteScenarios.Describe(key) + " (the row's key is " + small.Id + ")");
                var fresh = await RackSmallOrm.Query(db).UpsertAsync(
                    new Row<RackSmall>().With(x => x.Code, "c3").With(x => x.Title, "n"),
                    [x => x.Code], OnConflict.DoUpdate, [UpsertSet<RackSmall>.Inserted(x => x.Title)], [x => x.Id]);
                lines.Add("obs: a new row upserted without its key returns " + WriteScenarios.Describe(fresh)
                    + ", rows now " + await RackOrm.Query(db).CountAsync());
                return lines;
            }
        }

        public static class OverflowScenario
        {
            private static async Task RawAsync(OrmContext db, string sql)
            {
                await using var command = db.DataSource.CreateCommand(sql);
                await command.ExecuteNonQueryAsync();
            }

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                if (db.Provider.Id == "postgres")
                {
                    await RawAsync(db, "ALTER TABLE m297_slips ALTER COLUMN id RESTART WITH 2147483647");
                    await RedOrm.InsertAsync(db, new Red { Title = "boundary", Level = 1 });
                }
                else
                {
                    await RawAsync(db,
                        "INSERT INTO m297_slips (id, title, kind, level) VALUES (2147483647, 'boundary', 'red', 1)");
                }

                var over = new Red { Title = "over", Level = 2 };
                Exception? error = null;
                try { await RedOrm.InsertAsync(db, over); }
                catch (Exception e) { error = e; }

                lines.Add("overflow insert threw: " + (error is not null));
                lines.Add("the failure is a DbException: " + (error is System.Data.Common.DbException)
                    + ", the entity's key is unchanged: " + (over.Id == 0));
                lines.Add("rows: " + await SlipOrm.Query(db).CountAsync()
                    + ", over: " + await RedOrm.Query(db).Where(x => x.Title == "over").CountAsync()
                    + ", earlier: " + await RedOrm.Query(db).Where(x => x.Title == "boundary").CountAsync());
                lines.Add("obs: the failure is " + error?.GetType().Name + ", the entity's key is " + over.Id);
                return lines;
            }
        }
        """;
}
