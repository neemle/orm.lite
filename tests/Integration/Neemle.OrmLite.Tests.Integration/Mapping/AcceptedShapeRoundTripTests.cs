using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// Shapes the generator accepts and M2 changed how it reads (TL ruling f6938f06, section 5a): each fixture runs through
// the generator in this process and its generated code then runs on a real SQLite and PostgreSQL. The constructor the
// generated code binds to, two calculated fields with their read aliases, embedded objects with a required member set by a
// [SetsRequiredMembers] constructor, an index named by a leaf's column, and a [JsonColumn] written and read through the
// built-in Neemle.JsonLite codec, on a table and on a single-table variant, with nothing bound.
public sealed class AcceptedShapeRoundTripTests
{
    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Constructors_and_calculated_fields_round_trip(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("m2s_optional")]
            public class Optional
            {
                public Optional(string origin = "optional constructor") { Origin = origin; }

                public Guid Id { get; set; }

                public string Name { get; set; } = "";

                [NotAColumn] public string Origin { get; }
            }

            [Table("m2s_either")]
            public class Either
            {
                public Either() { Origin = "parameterless constructor"; }

                public Either(int rank = 0) { Origin = "optional constructor"; }

                public Guid Id { get; set; }

                [NotAColumn] public string Origin { get; set; }
            }

            [Table("m2s_labels")]
            public class Label
            {
                public Guid Id { get; set; }

                public string Name { get; set; } = "";

                public string Code { get; set; } = "";

                [CalculatedLower(nameof(Name))] public string NameLow { get; set; } = "";

                [CalculatedLower(nameof(Code))] [Column("code_low")] public string CodeLow { get; set; } = "";
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var id = new Guid(1, 0, 0, new byte[8]);
                    await OptionalOrm.InsertAsync(db, new Optional("caller") { Id = id, Name = "n" });
                    var optional = (await OptionalOrm.GetAsync(db, id))!;
                    await EitherOrm.InsertAsync(db, new Either { Id = id });
                    var either = (await EitherOrm.GetAsync(db, id))!;
                    await LabelOrm.InsertAsync(db, new Label { Id = id, Name = "MiXeD", Code = "AbC" });
                    var label = (await LabelOrm.GetAsync(db, id))!;
                    return [optional.Name + " via " + optional.Origin, either.Origin, label.NameLow + "," + label.CodeLow];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(["n via optional constructor", "parameterless constructor", "mixed,abc"], actual);
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task Embedded_objects_round_trip_and_an_index_names_a_leaf_by_its_column(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Diagnostics.CodeAnalysis;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            public class Address
            {
                [SetsRequiredMembers]
                public Address() { City = ""; Note = "built"; }

                public required string City { get; set; }

                [Column("zip_code")] public string Zip { get; set; } = "";

                [System.ComponentModel.Description("a plain leaf")] public string Street { get; set; } = "";

                [NotAColumn] public required string Note { get; set; }

                public string Line => City + " " + Zip;
            }

            [Table("m2s_customers")] [Index("work_zip_code")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")] public Address Home { get; set; } = new();

                [Embedded("work")] public Address? Work { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var first = new Guid(1, 0, 0, new byte[8]);
                    var second = new Guid(2, 0, 0, new byte[8]);
                    await CustomerOrm.InsertAsync(db, new Customer
                    {
                        Id = first,
                        Home = new Address { City = "Kyiv", Zip = "01001", Street = "Khreshchatyk", Note = "not stored" },
                    });
                    await CustomerOrm.InsertAsync(db, new Customer
                    {
                        Id = second,
                        Home = new Address { City = "Odesa" },
                        Work = new Address { City = "Lviv", Zip = "79000", Street = "Rynok" },
                    });
                    var one = (await CustomerOrm.GetAsync(db, first))!;
                    var two = (await CustomerOrm.GetAsync(db, second))!;
                    return
                    [
                        string.Join(",", CustomerOrm.Descriptor.Columns.Select(c => c.Column)),
                        one.Home.City + "|" + one.Home.Zip + "|" + one.Home.Street + "|" + one.Home.Note + "|" + (one.Work is null),
                        two.Home.City + "|" + two.Work!.City + "|" + two.Work.Zip + "|" + two.Work.Street + "|" + two.Work.Note,
                    ];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(
        [
            "id,home_city,home_zip_code,home_street,work_city,work_zip_code,work_street",
            "Kyiv|01001|Khreshchatyk|built|True",
            "Odesa|Lviv|79000|Rynok|built",
        ], actual);
        Assert.Equal(["work_zip_code"], await IndexedColumnsAsync(engine, provider, "m2s_customers"));
    }

    [Theory]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_json_column_is_written_and_read_through_the_built_in_codec(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            public sealed class Layout
            {
                public int Columns { get; set; }
            }

            [Table("m2s_boards")]
            public class Board
            {
                public Guid Id { get; set; }

                [JsonColumn] public Layout? Layout { get; set; }
            }

            [SingleTable("m2s_panels", "kind")]
            public abstract class Panel
            {
                public Guid Id { get; set; }
            }

            [Variant("wide")]
            public sealed class WidePanel : Panel
            {
                [JsonColumn] public List<string>? Tags { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var id = new Guid(1, 0, 0, new byte[8]);
                    await BoardOrm.InsertAsync(db, new Board { Id = id, Layout = new Layout { Columns = 3 } });
                    var board = (await BoardOrm.GetAsync(db, id))!;
                    var panelId = new Guid(2, 0, 0, new byte[8]);
                    await WidePanelOrm.InsertAsync(db, new WidePanel { Id = panelId, Tags = ["a", "b"] });
                    var panel = (await WidePanelOrm.GetAsync(db, panelId))!;
                    return [board.Layout!.Columns.ToString(), string.Join(",", panel.Tags!)];
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(["3", "a,b"], actual);
        using var stored = System.Text.Json.JsonDocument.Parse(await StoredTextAsync(engine, "SELECT layout FROM m2s_boards"));
        Assert.Equal(3, stored.RootElement.GetProperty("columns").GetInt32());
    }

    // The columns a table's indexes (the primary key's left out) are on, as the engine's catalog lists them.
    private static async Task<IReadOnlyList<string>> IndexedColumnsAsync(MappingEngine engine, string provider, string table)
    {
        var sql = provider == "sqlite"
            ? "SELECT ii.name FROM sqlite_master m, pragma_index_info(m.name) ii WHERE m.type = 'index' AND m.tbl_name = '"
                + table + "' AND m.name NOT LIKE 'sqlite_autoindex%' ORDER BY ii.name"
            : "SELECT a.attname FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_attribute a "
                + "ON a.attrelid = t.oid AND a.attnum = ANY(i.indkey) WHERE t.relname = '" + table
                + "' AND NOT i.indisprimary ORDER BY a.attname";
        await using var conn = await engine.Db.DataSource.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var columns = new List<string>();
        await using DbDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        return columns;
    }

    private static async Task<string> StoredTextAsync(MappingEngine engine, string sql)
    {
        await using var conn = await engine.Db.DataSource.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(await cmd.ExecuteScalarAsync())!;
    }
}
