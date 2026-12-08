namespace Neemle.OrmLite.Tests.Integration.SingleTable;

// ORML-521: a single-table family whose root has a composite key of THREE and of FOUR parts (the family of
// RootFamilyFixture has two), each with a variant pair. Declarations only, appended to the one fixture compile by
// RootFamilyFixture.Model(); the text starts with a newline because the raw string it follows ends without one.
internal static class RootFamilyKeyPartsModel
{
    internal const string Text = """

        [SingleTable("m521_shelves", "kind")]
        public abstract class Shelf
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int Year { get; set; }
            [Key(Order = 3)] public string Code { get; set; } = "";
            public string Label { get; set; } = "";
        }

        [Variant("book")] public sealed class ShelfBook : Shelf { public int Pages { get; set; } }

        [Variant("tape")] public sealed class ShelfTape : Shelf { public int Minutes { get; set; } }

        public static class ThreePartScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Shelf? s) => s switch
            {
                ShelfBook b => "book " + b.Year + " " + b.Code + " " + b.Label + " " + b.Pages,
                ShelfTape t => "tape " + t.Year + " " + t.Code + " " + t.Label + " " + t.Minutes,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await ShelfBookOrm.InsertAsync(db,
                    new ShelfBook { Tenant = Id(1), Year = 2020, Code = "x", Label = "b", Pages = 300 });
                await ShelfOrm.InsertAsync(db,
                    new ShelfTape { Tenant = Id(1), Year = 2020, Code = "y", Label = "t", Minutes = 60 });
                lines.Add("root read: " + Show(await ShelfOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await ShelfOrm.GetAsync(db, Id(1), 2020, "y")));
                lines.Add("own get: " + Show(await ShelfBookOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await ShelfTapeOrm.GetAsync(db, Id(1), 2020, "y")));
                lines.Add("wrong-variant get: " + Show(await ShelfTapeOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await ShelfBookOrm.GetAsync(db, Id(1), 2020, "y")));
                lines.Add("one wrong part: " + Show(await ShelfBookOrm.GetAsync(db, Id(2), 2020, "x"))
                    + ", " + Show(await ShelfBookOrm.GetAsync(db, Id(1), 2021, "x"))
                    + ", " + Show(await ShelfBookOrm.GetAsync(db, Id(1), 2020, "z")));

                lines.Add("own update: " + await ShelfBookOrm.UpdateAsync(db,
                    new ShelfBook { Tenant = Id(1), Year = 2020, Code = "x", Label = "b2", Pages = 301 }));
                var hijack = new ShelfTape { Tenant = Id(1), Year = 2020, Code = "x", Label = "hijack", Minutes = 1 };
                lines.Add("wrong-variant update: " + await ShelfTapeOrm.UpdateAsync(db, hijack)
                    + ", root wrong update: " + await ShelfOrm.UpdateAsync(db, hijack));
                lines.Add("one-part update: " + await ShelfBookOrm.UpdateAsync(db,
                        new ShelfBook { Tenant = Id(2), Year = 2020, Code = "x", Label = "o", Pages = 1 })
                    + ", " + await ShelfBookOrm.UpdateAsync(db,
                        new ShelfBook { Tenant = Id(1), Year = 2021, Code = "x", Label = "o", Pages = 1 })
                    + ", " + await ShelfBookOrm.UpdateAsync(db,
                        new ShelfBook { Tenant = Id(1), Year = 2020, Code = "z", Label = "o", Pages = 1 }));
                lines.Add("after the writes: " + Show(await ShelfBookOrm.GetAsync(db, Id(1), 2020, "x"))
                    + ", " + Show(await ShelfTapeOrm.GetAsync(db, Id(1), 2020, "y")));

                lines.Add("wrong-variant delete: " + await ShelfTapeOrm.DeleteAsync(db, Id(1), 2020, "x")
                    + ", " + await ShelfBookOrm.DeleteAsync(db, Id(1), 2020, "y"));
                lines.Add("one-part delete: " + await ShelfBookOrm.DeleteAsync(db, Id(2), 2020, "x")
                    + ", " + await ShelfBookOrm.DeleteAsync(db, Id(1), 2021, "x")
                    + ", " + await ShelfBookOrm.DeleteAsync(db, Id(1), 2020, "z"));
                lines.Add("still: " + await ShelfOrm.Query(db).CountAsync());
                lines.Add("own delete: " + await ShelfBookOrm.DeleteAsync(db, Id(1), 2020, "x")
                    + ", left: " + await ShelfOrm.Query(db).CountAsync()
                    + " " + Show(await ShelfOrm.GetAsync(db, Id(1), 2020, "y")));
                return lines;
            }
        }

        [SingleTable("m521_crates", "kind")]
        public abstract class Crate
        {
            [Key(Order = 1)] public Guid Tenant { get; set; }
            [Key(Order = 2)] public int Year { get; set; }
            [Key(Order = 3)] public string Code { get; set; } = "";
            [Key(Order = 4)] public long Seq { get; set; }
            public string Label { get; set; } = "";
        }

        [Variant("food")] public sealed class CrateFood : Crate { public int Kilos { get; set; } }

        [Variant("tool")] public sealed class CrateTool : Crate { public int Items { get; set; } }

        public static class FourPartScenario
        {
            private static Guid Id(int n) => new Guid(n, 0, 0, new byte[8]);

            private static string Show(Crate? c) => c switch
            {
                CrateFood f => "food " + f.Seq + " " + f.Label + " " + f.Kilos,
                CrateTool t => "tool " + t.Seq + " " + t.Label + " " + t.Items,
                _ => "none",
            };

            public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
            {
                var lines = new List<string>();
                await CrateFoodOrm.InsertAsync(db,
                    new CrateFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "f", Kilos = 9 });
                await CrateOrm.InsertAsync(db,
                    new CrateTool { Tenant = Id(1), Year = 2020, Code = "x", Seq = 6, Label = "t", Items = 4 });
                lines.Add("root read: " + Show(await CrateOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await CrateOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                lines.Add("own get: " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await CrateToolOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                lines.Add("wrong-variant get: " + Show(await CrateToolOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                lines.Add("one wrong part: " + Show(await CrateFoodOrm.GetAsync(db, Id(2), 2020, "x", 5))
                    + ", " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2021, "x", 5))
                    + ", " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2020, "z", 5))
                    + ", " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2020, "x", 7)));

                lines.Add("own update: " + await CrateFoodOrm.UpdateAsync(db,
                    new CrateFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "f2", Kilos = 10 }));
                var hijack = new CrateTool
                    { Tenant = Id(1), Year = 2020, Code = "x", Seq = 5, Label = "hijack", Items = 1 };
                lines.Add("wrong-variant update: " + await CrateToolOrm.UpdateAsync(db, hijack)
                    + ", root wrong update: " + await CrateOrm.UpdateAsync(db, hijack));
                lines.Add("one-part update: " + await CrateFoodOrm.UpdateAsync(db,
                        new CrateFood { Tenant = Id(2), Year = 2020, Code = "x", Seq = 5, Label = "o", Kilos = 1 })
                    + ", " + await CrateFoodOrm.UpdateAsync(db,
                        new CrateFood { Tenant = Id(1), Year = 2021, Code = "x", Seq = 5, Label = "o", Kilos = 1 })
                    + ", " + await CrateFoodOrm.UpdateAsync(db,
                        new CrateFood { Tenant = Id(1), Year = 2020, Code = "z", Seq = 5, Label = "o", Kilos = 1 })
                    + ", " + await CrateFoodOrm.UpdateAsync(db,
                        new CrateFood { Tenant = Id(1), Year = 2020, Code = "x", Seq = 7, Label = "o", Kilos = 1 }));
                lines.Add("after the writes: " + Show(await CrateFoodOrm.GetAsync(db, Id(1), 2020, "x", 5))
                    + ", " + Show(await CrateToolOrm.GetAsync(db, Id(1), 2020, "x", 6)));

                lines.Add("wrong-variant delete: " + await CrateToolOrm.DeleteAsync(db, Id(1), 2020, "x", 5)
                    + ", " + await CrateFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 6));
                lines.Add("one-part delete: " + await CrateFoodOrm.DeleteAsync(db, Id(2), 2020, "x", 5)
                    + ", " + await CrateFoodOrm.DeleteAsync(db, Id(1), 2021, "x", 5)
                    + ", " + await CrateFoodOrm.DeleteAsync(db, Id(1), 2020, "z", 5)
                    + ", " + await CrateFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 7));
                lines.Add("still: " + await CrateOrm.Query(db).CountAsync());
                lines.Add("own delete: " + await CrateFoodOrm.DeleteAsync(db, Id(1), 2020, "x", 5)
                    + ", left: " + await CrateOrm.Query(db).CountAsync()
                    + " " + Show(await CrateOrm.GetAsync(db, Id(1), 2020, "x", 6)));
                return lines;
            }
        }
        """;
}
