using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277 on the Unit tier, SQLite side and the catalogue contract: the lookup of a named table-level constraint from the
// stored table text, the plan of the guarded add and of the two drops against a scripted catalogue (what the catalogue says
// is the stored text of the table), the refusal of a WITHOUT ROWID primary-key drop, and the default of the new member.
// The rebuild itself runs on a real database in the Integration tier.
public sealed class ConstraintGuardSqliteTests
{
    private const string Stored =
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL, \"a\" integer CONSTRAINT inline_nn NOT NULL, \"b\" integer, "
        + "CONSTRAINT \"pk_t\" PRIMARY KEY (\"id\"), CONSTRAINT uq_b UNIQUE (\"b\"), CONSTRAINT ck_a CHECK (\"a\" > 0), "
        + "CONSTRAINT \"Fk_A\" FOREIGN KEY (\"a\") REFERENCES \"p\" (\"id\"), UNIQUE (\"a\", \"b\"))";

    private static readonly (string Name, string Type, bool NotNull, int Key)[] Columns =
        [("id", "integer", true, 1), ("a", "integer", true, 0), ("b", "integer", false, 0)];

    private static RoutedCatalog Catalog(string? tableSql = Stored)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return tableSql is null ? null : Doubles.FakeDatabase.Rows(Columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal) || tableSql is null) return null;
            return Doubles.FakeDatabase.Rows([("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql)]);
        };
        return catalog;
    }

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static async Task<CatalogConstraint?> Lookup(string? tableSql, string table, string name)
    {
        var catalog = Catalog(tableSql);
        await using var connection = catalog.Connection();
        return await SqliteProvider.Instance.CreateCatalog(connection).ConstraintAsync(table, name);
    }

    private static AddForeignKey Add(string name = "fk_new", bool guarded = true) =>
        new(name, "t", [new ColumnRef("b")], "p", [new ColumnRef("id")]) { IfNotExists = guarded };

    // ---- the lookup

    [Theory(DisplayName = "the lookup finds a named table-level constraint of each kind, as the stored text spells it")]
    [InlineData("pk_t", CatalogConstraintKind.PrimaryKey)]
    [InlineData("uq_b", CatalogConstraintKind.Unique)]
    [InlineData("ck_a", CatalogConstraintKind.Check)]
    [InlineData("Fk_A", CatalogConstraintKind.ForeignKey)]
    public async Task Lookup_kinds(string name, CatalogConstraintKind kind) =>
        Assert.Equal(new CatalogConstraint(name, kind), await Lookup(Stored, "t", name));

    [Fact(DisplayName = "names are compared as SQLite compares them: ASCII case folded, the stored spelling returned, and the table name likewise")]
    public async Task Lookup_case()
    {
        Assert.Equal(new CatalogConstraint("Fk_A", CatalogConstraintKind.ForeignKey), await Lookup(Stored, "T", "fk_a"));
        Assert.Equal(new CatalogConstraint("uq_b", CatalogConstraintKind.Unique), await Lookup(Stored, "t", "UQ_B"));
    }

    [Fact(DisplayName = "a constraint with no name, one written inline on a column, an absent name and an absent table all read as absent")]
    public async Task Lookup_absent()
    {
        Assert.Null(await Lookup(Stored, "t", "inline_nn"));
        Assert.Null(await Lookup(Stored, "t", "nope"));
        Assert.Null(await Lookup(Stored, "t", ""));
        Assert.Null(await Lookup(Stored, "elsewhere", "pk_t"));
        Assert.Null(await Lookup(null, "t", "pk_t"));
        Assert.Null(await Lookup("CREATE TABLE \"t\" (\"id\" integer, PRIMARY KEY (\"id\"), UNIQUE (\"id\"))", "t", "id"));
    }

    [Fact(DisplayName = "a named table-level definition of a kind the four do not cover reads as absent")]
    public async Task Lookup_unmodelled()
    {
        Assert.Null(await Lookup("CREATE TABLE \"t\" (\"id\" integer, CONSTRAINT weird DEFERRABLE)", "t", "weird"));
        Assert.Null(await Lookup("CREATE TABLE \"t\" (\"id\" integer, CONSTRAINT lonely)", "t", "lonely"));
    }

    // ---- constraints written inline on a column

    private const string InlineStored =
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL CONSTRAINT pk_inl PRIMARY KEY, "
        + "\"a\" integer CONSTRAINT \"Fk_Inl\" REFERENCES \"p\" (\"id\") ON DELETE CASCADE, "
        + "\"b\" integer CONSTRAINT uq_inl UNIQUE CONSTRAINT ck_inl CHECK (\"b\" > 0 AND \"b\" IN (SELECT 1)), "
        + "\"c\" text CONSTRAINT nn_inl NOT NULL CONSTRAINT df_inl DEFAULT 'x', "
        + "CONSTRAINT tl_uq UNIQUE (\"c\"))";

    private static readonly (string Name, string Type, bool NotNull, int Key)[] InlineColumns =
        [("id", "integer", true, 1), ("a", "integer", false, 0), ("b", "integer", false, 0), ("c", "text", true, 0)];

    private static RoutedCatalog InlineCatalog()
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text => text.Contains("table_xinfo", StringComparison.Ordinal)
            ? Doubles.FakeDatabase.Rows(InlineColumns.Select((c, i) => new (string, object?)[]
            {
                ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                ("pk", (long)c.Key), ("hidden", 0L),
            }).ToArray())
            : text.Contains("sqlite_schema", StringComparison.Ordinal)
                ? Doubles.FakeDatabase.Rows([("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", InlineStored)])
                : null;
        return catalog;
    }

    [Theory(DisplayName = "a constraint written inline on a column with CONSTRAINT <name> is found by name, by its kind, as SQLite compares names")]
    [InlineData("pk_inl", CatalogConstraintKind.PrimaryKey)]
    [InlineData("fk_inl", CatalogConstraintKind.ForeignKey)]
    [InlineData("UQ_INL", CatalogConstraintKind.Unique)]
    [InlineData("ck_inl", CatalogConstraintKind.Check)]
    [InlineData("tl_uq", CatalogConstraintKind.Unique)]
    public async Task Lookup_inline(string name, CatalogConstraintKind kind)
    {
        var catalog = InlineCatalog();
        await using var connection = catalog.Connection();

        var found = await SqliteProvider.Instance.CreateCatalog(connection).ConstraintAsync("t", name);

        Assert.Equal(kind, found!.Kind);
        Assert.Equal(name, found.Name, ignoreCase: true);
    }

    [Fact(DisplayName = "a named NOT NULL or DEFAULT clause is no kind of the four")]
    public async Task Lookup_inline_other_clauses()
    {
        var catalog = InlineCatalog();
        await using var connection = catalog.Connection();
        var lookup = SqliteProvider.Instance.CreateCatalog(connection);

        Assert.Null(await lookup.ConstraintAsync("t", "nn_inl"));
        Assert.Null(await lookup.ConstraintAsync("t", "df_inl"));
        Assert.Null(await SqliteProvider.Instance.CreateCatalog(connection).ConstraintAsync("t", "id"));
    }

    [Fact(DisplayName = "a guarded add whose name is an inline constraint plans nothing, so the key is not added twice")]
    public async Task Guarded_add_inline()
    {
        Assert.Empty(await Plan(InlineCatalog(), Add("fk_inl")));
        Assert.Empty(await Plan(InlineCatalog(), Add("PK_INL")));
        Assert.NotEmpty(await Plan(InlineCatalog(), Add("fk_other")));
    }

    [Theory(DisplayName = "dropping an inline constraint cuts exactly its clause out of the column and keeps every other clause and definition")]
    [InlineData("pk_inl", "\"id\" integer NOT NULL,", "CONSTRAINT pk_inl")]
    [InlineData("fk_inl", "\"a\" integer,", "Fk_Inl")]
    [InlineData("uq_inl", "\"b\" integer CONSTRAINT ck_inl CHECK (\"b\" > 0 AND \"b\" IN (SELECT 1)),", "uq_inl")]
    [InlineData("ck_inl", "\"b\" integer CONSTRAINT uq_inl UNIQUE,", "ck_inl")]
    public async Task Drop_inline(string name, string kept, string removed)
    {
        foreach (var node in new Node[] { new DropConstraint("t", name, false), new DropConstraint("t", name, true) })
        {
            var plan = await Plan(InlineCatalog(), node);

            Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\"", plan[0], StringComparison.Ordinal);
            Assert.Contains(kept, plan[0], StringComparison.Ordinal);
            Assert.DoesNotContain(removed, plan[0], StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT nn_inl NOT NULL CONSTRAINT df_inl DEFAULT 'x'", plan[0], StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT tl_uq UNIQUE (\"c\")", plan[0], StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "DropForeignKey drops an inline foreign key, and refuses by name an inline constraint of another kind, with or without ifExists")]
    public async Task Drop_foreign_key_inline()
    {
        var plan = await Plan(InlineCatalog(), new DropForeignKey("fk_inl", "t") { IfExists = true });
        Assert.DoesNotContain("REFERENCES", plan[0], StringComparison.Ordinal);

        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                () => Plan(InlineCatalog(), new DropForeignKey("uq_inl", "t") { IfExists = ifExists }));
            Assert.Contains("no foreign key constraint named 'uq_inl'", refusal.Message, StringComparison.Ordinal);
        }
    }

    // ---- section 803 round 2

    private static AddForeignKey Plain(string name) => Add(name, false);

    [Fact(DisplayName = "a plain add of a name an inline constraint already carries is refused like one that a table-level definition carries, so no later Down can cut the pre-existing key")]
    public async Task Plain_add_over_an_inline_name()
    {
        var stored = "CREATE TABLE \"t\" (\"id\" INTEGER, \"a\" INTEGER CONSTRAINT fk_x REFERENCES \"p\" (\"id\"), "
            + "\"b\" INTEGER)";
        var node = new AddForeignKey("fk_x", "t", [new ColumnRef("b")], "p", [new ColumnRef("id")]);

        foreach (var spelling in new[] { "fk_x", "FK_X" })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(stored), node with { Constraint = spelling }));
            Assert.Contains("already has a constraint named", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Empty(await Plan(Catalog(stored), node with { IfNotExists = true }));
        Assert.NotEmpty(await Plan(Catalog(stored), node with { Constraint = "fk_y" }));
        Assert.Contains("already has a constraint named", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(InlineCatalog(), Plain("uq_inl")))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a name that is carried only by a NOT NULL, DEFAULT or COLLATE clause is no constraint of the four, so a plain add of it is accepted")]
    public async Task Plain_add_over_a_non_kind_name() =>
        Assert.NotEmpty(await Plan(InlineCatalog(), Plain("nn_inl")));

    [Fact(DisplayName = "dropping a constraint cuts only the clause of its own kind: a NOT NULL, DEFAULT or COLLATE clause that carries the same name stays")]
    public async Task Drop_inline_keeps_the_other_clauses_of_the_name()
    {
        foreach (var other in new[] { "NOT NULL", "DEFAULT 'x'", "COLLATE NOCASE" })
        {
            var stored = "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer, \"b\" integer, "
                + $"\"c\" TEXT CONSTRAINT k {other} CONSTRAINT k UNIQUE)";
            var plan = await Plan(Catalog(stored), new DropConstraint("t", "k", true));

            Assert.Contains($"\"c\" TEXT CONSTRAINT k {other})", plan[0], StringComparison.Ordinal);
            Assert.DoesNotContain("UNIQUE", plan[0], StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "a name that two constraints carry is refused by name instead of choosing one, for the table level, the inline form and a mix, and nothing is rebuilt")]
    public async Task Ambiguous_names_are_refused()
    {
        var inlineTwice = "CREATE TABLE \"t\" (\"a\" integer CONSTRAINT k UNIQUE CONSTRAINT k CHECK (\"a\" > 0), \"b\" integer)";
        var mixed = "CREATE TABLE \"t\" (\"a\" integer CONSTRAINT k UNIQUE, \"b\" integer, CONSTRAINT K CHECK (\"b\" > 0))";
        var oneKind = "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer CONSTRAINT k UNIQUE, \"b\" integer, "
            + "CONSTRAINT k FOREIGN KEY (\"b\") REFERENCES \"p\" (\"id\"))";

        foreach (var stored in new[] { inlineTwice, mixed })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(stored), new DropConstraint("t", "k", false)));
            Assert.Contains("2 constraints named 'k'", refusal.Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(stored), new DropConstraint("t", "k", true)));
        }
        Assert.Contains("CONSTRAINT k UNIQUE", (await Plan(Catalog(oneKind), new DropForeignKey("k", "t")))[0], StringComparison.Ordinal);
        Assert.DoesNotContain("FOREIGN KEY", (await Plan(Catalog(oneKind), new DropForeignKey("k", "t")))[0], StringComparison.Ordinal);
    }

    // ORML-508: SQLite accepts one name written twice for constraints of ONE kind as well. The stored texts below are
    // written by hand from that rule (never produced by the library), and each is paired with a control: the same text
    // with the second carrier named k2 plans the drop of exactly one clause, so the refusal is the count of the name,
    // not the text.
    private static int Clauses(string text, string word) =>
        System.Text.RegularExpressions.Regex.Count(text, word);

    [Fact(DisplayName = "two UNIQUE constraints of one name are refused by name, inline, table level and mixed")]
    public async Task Same_kind_unique_names_are_refused()
    {
        var shapes = new Func<string, string>[]
        {
            second => "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer CONSTRAINT k UNIQUE, "
                + $"\"b\" integer CONSTRAINT {second} UNIQUE)",
            second => "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer, \"b\" integer, CONSTRAINT K UNIQUE (\"a\"), "
                + $"CONSTRAINT {second} UNIQUE (\"b\"))",
            second => "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer CONSTRAINT k UNIQUE, \"b\" integer, "
                + $"CONSTRAINT {second} UNIQUE (\"b\"))",
        };

        foreach (var shape in shapes)
        {
            foreach (var ifExists in new[] { false, true })
            {
                var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => Plan(Catalog(shape("k")), new DropConstraint("t", "k", ifExists)));
                Assert.Contains("2 constraints named 'k'", refusal.Message, StringComparison.Ordinal);
                Assert.Contains("nothing was changed", refusal.Message, StringComparison.Ordinal);

                var plan = await Plan(Catalog(shape("k2")), new DropConstraint("t", "k", ifExists));
                Assert.NotEmpty(plan);
                Assert.Equal(1, Clauses(plan[0], "UNIQUE"));
            }
        }
    }

    [Fact(DisplayName = "two FOREIGN KEY constraints of one name are refused by name by both drops, strict or not")]
    public async Task Same_kind_foreign_key_names_are_refused()
    {
        string Stored(string second) => "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer, \"b\" integer, "
            + "CONSTRAINT k FOREIGN KEY (\"a\") REFERENCES \"p\" (\"id\"), "
            + $"CONSTRAINT {second} FOREIGN KEY (\"b\") REFERENCES \"p\" (\"id\"))";

        foreach (var ifExists in new[] { false, true })
        {
            foreach (var drop in new Func<Node>[]
            {
                () => new DropForeignKey("k", "t") { IfExists = ifExists },
                () => new DropConstraint("t", "k", ifExists),
            })
            {
                var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => Plan(Catalog(Stored("K")), drop()));
                Assert.Contains("2 constraints named 'k'", refusal.Message, StringComparison.Ordinal);
                Assert.Contains("nothing was changed", refusal.Message, StringComparison.Ordinal);

                var plan = await Plan(Catalog(Stored("k2")), drop());
                Assert.NotEmpty(plan);
                Assert.Equal(1, Clauses(plan[0], "FOREIGN KEY"));
            }
        }
    }

    [Fact(DisplayName = "an inline primary key of a WITHOUT ROWID table is refused by name, and an inline clause the reader cannot segment is refused by the reader")]
    public async Task Drop_inline_refusals()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL CONSTRAINT pk_inl PRIMARY KEY, \"b\" integer) WITHOUT ROWID");
        var odd = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL, \"b\" integer CONSTRAINT uq_inl UNIQUE WEIRD)");

        Assert.Contains("WITHOUT ROWID", (await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, new DropConstraint("t", "pk_inl", false)))).Message, StringComparison.Ordinal);
        Assert.Contains("WEIRD", (await Assert.ThrowsAsync<NotSupportedException>(() => Plan(odd, new DropConstraint("t", "uq_inl", false)))).Message, StringComparison.Ordinal);
    }

    // ---- the default of the interface member

    private sealed class FiveMembers : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => Task.FromResult(true);

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) => Task.FromResult<CatalogView?>(null);

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CatalogColumn>>([]);

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CatalogIndex>>([]);

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CatalogForeignKey>>([]);
    }

    [Fact(DisplayName = "a catalogue that does not implement the lookup refuses by naming its type, and never answers absent")]
    public async Task Default_member_refuses()
    {
        ISchemaCatalog catalog = new FiveMembers();

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.ConstraintAsync("t", "c"));

        Assert.Contains(nameof(FiveMembers), refusal.Message, StringComparison.Ordinal);
        Assert.Contains("constraint", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "both shipped catalogues implement the lookup themselves")]
    public async Task Shipped_catalogues_override()
    {
        var catalog = Catalog();
        await using var connection = catalog.Connection();
        var sqlite = SqliteProvider.Instance.CreateCatalog(connection);
        var postgres = PostgresProvider.Instance.CreateCatalog(connection);

        foreach (var shipped in new[] { sqlite.GetType(), postgres.GetType() })
            Assert.Contains(
                shipped.GetMethods(),
                m => m.Name == nameof(ISchemaCatalog.ConstraintAsync) && m.DeclaringType == shipped);
        Assert.Equal(["table", "name", "ct"], typeof(ISchemaCatalog).GetMethod(nameof(ISchemaCatalog.ConstraintAsync))!.GetParameters().Select(p => p.Name));
    }

    // ---- the guarded add

    [Theory(DisplayName = "a guarded add whose name exists on the table, of any kind, plans nothing and rebuilds nothing")]
    [InlineData("pk_t")]
    [InlineData("uq_b")]
    [InlineData("ck_a")]
    [InlineData("fk_a")]
    public async Task Guarded_add_present(string name)
    {
        Assert.Empty(await Plan(Catalog(), Add(name)));
    }

    [Fact(DisplayName = "a guarded add whose name is absent is the same rebuild as the plain add, which writes the key after the stored definitions")]
    public async Task Guarded_add_absent()
    {
        var guarded = await Plan(Catalog(), Add());
        var plain = await Plan(Catalog(), Add(guarded: false));

        Assert.Equal(plain, guarded);
        Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\" (", guarded[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT \"fk_new\" FOREIGN KEY (\"b\") REFERENCES \"p\" (\"id\")", guarded[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a guarded add on an absent table fails with the rebuild's error, and the plain add on a name that exists still fails")]
    public async Task Guarded_add_errors()
    {
        Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), Add()))).Message, StringComparison.Ordinal);
        Assert.Contains("already has a constraint named", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), Add("uq_b", false)))).Message, StringComparison.Ordinal);
    }

    // ---- the two drops

    [Fact(DisplayName = "DropForeignKey of a present key is one rebuild that lacks exactly that definition, with or without ifExists")]
    public async Task Drop_foreign_key_present()
    {
        foreach (var node in new[] { new DropForeignKey("Fk_A", "t"), new DropForeignKey("fk_a", "t") { IfExists = true } })
        {
            var plan = await Plan(Catalog(), node);

            Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\"", plan[0], StringComparison.Ordinal);
            Assert.DoesNotContain("FOREIGN KEY", plan[0], StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT uq_b UNIQUE (\"b\")", plan[0], StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT ck_a CHECK (\"a\" > 0)", plan[0], StringComparison.Ordinal);
            Assert.Contains("CONSTRAINT \"pk_t\" PRIMARY KEY (\"id\")", plan[0], StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "DropForeignKey with ifExists plans nothing for an absent key, and fails for an absent table and for a name that is not a foreign key")]
    public async Task Drop_foreign_key_absent()
    {
        var absent = Catalog();

        Assert.Empty(await Plan(absent, new DropForeignKey("nope", "t") { IfExists = true }));
        Assert.Equal("PRAGMA foreign_keys = OFF", absent.Executed[0]);
        Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(null), new DropForeignKey("fk_a", "t") { IfExists = true }))).Message, StringComparison.Ordinal);
        Assert.Contains("no foreign key constraint named 'uq_b'", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(), new DropForeignKey("uq_b", "t") { IfExists = true }))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the bare DropForeignKey stays strict: an absent key is the rebuild's error")]
    public async Task Drop_foreign_key_strict() =>
        Assert.Contains("no foreign key constraint named 'nope'", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(), new DropForeignKey("nope", "t")))).Message, StringComparison.Ordinal);

    [Theory(DisplayName = "DropConstraint drops a named unique, check, foreign key or primary key through one rebuild that lacks exactly that definition")]
    [InlineData("uq_b", "CONSTRAINT uq_b UNIQUE")]
    [InlineData("ck_a", "CONSTRAINT ck_a CHECK")]
    [InlineData("fk_a", "CONSTRAINT \"Fk_A\" FOREIGN KEY")]
    [InlineData("pk_t", "CONSTRAINT \"pk_t\" PRIMARY KEY")]
    public async Task Drop_constraint_present(string name, string removed)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var plan = await Plan(Catalog(), new DropConstraint("t", name, ifExists));

            Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\"", plan[0], StringComparison.Ordinal);
            Assert.DoesNotContain(removed, plan[0], StringComparison.Ordinal);
            Assert.Contains("UNIQUE (\"a\", \"b\")", plan[0], StringComparison.Ordinal);
            Assert.Contains("INSERT INTO \"t__orm_rebuild\"", plan[1], StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "DropConstraint with ifExists plans nothing for an absent name, an unnamed constraint and an inline one, and fails for an absent table")]
    public async Task Drop_constraint_absent()
    {
        Assert.Empty(await Plan(Catalog(), new DropConstraint("t", "nope", true)));
        Assert.Empty(await Plan(Catalog(), new DropConstraint("t", "inline_nn", true)));
        Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(
            () => Plan(Catalog(null), new DropConstraint("t", "uq_b", true)))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "DropConstraint without ifExists fails for an absent name, naming the table and the constraint, and for an absent table")]
    public async Task Drop_constraint_strict()
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), new DropConstraint("t", "nope", false)));

        Assert.Contains("table 't' has no constraint named 'nope'", refusal.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), new DropConstraint("t", "inline_nn", false)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), new DropConstraint("t", "uq_b", false)));
    }

    // ---- WITHOUT ROWID

    [Fact(DisplayName = "dropping the primary key of a WITHOUT ROWID table is refused by name before any statement, and dropping another constraint keeps the tail")]
    public async Task Without_rowid()
    {
        var stored = Stored + " WITHOUT ROWID";

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Catalog(stored), new DropConstraint("t", "pk_t", true)));
        var plan = await Plan(Catalog(stored), new DropConstraint("t", "uq_b", true));
        var lower = await Plan(Catalog(Stored + " without   rowid"), new DropConstraint("t", "uq_b", false));

        Assert.Contains("WITHOUT ROWID", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("pk_t", refusal.Message, StringComparison.Ordinal);
        Assert.EndsWith("WITHOUT ROWID", plan[0], StringComparison.Ordinal);
        Assert.EndsWith("without   rowid", lower[0], StringComparison.Ordinal);
        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Catalog(Stored + " WITHOUT ROWID"), new DropConstraint("t", "pk_t", false)));
    }

    [Fact(DisplayName = "a rowid table's named primary key drops, and a table whose tail is another word keeps it")]
    public async Task Rowid_table_primary_key()
    {
        var plan = await Plan(Catalog(Stored + " STRICT"), new DropConstraint("t", "pk_t", false));

        Assert.EndsWith("STRICT", plan[0], StringComparison.Ordinal);
        Assert.DoesNotContain("PRIMARY KEY", plan[0], StringComparison.Ordinal);
    }

    // ---- what the planner knows of the new node

    [Fact(DisplayName = "DropConstraint has a recorded disposition, may rebuild, is refused by the lowering and by the serializer as planned")]
    public void Disposition_and_lowering()
    {
        var node = new DropConstraint("t", "c", true);

        Assert.True(SqliteDispositions.Of(node) == Disposition.Planned);
        Assert.True(SqliteDispositions.MayRebuild(node));
        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Lower(node));
        var refusal = Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.CreateSerializer().Serialize(node));
        Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-515 the constraint lookup reads the schema rows of the inspected table only")]
    public async Task Lookup_reads_one_table()
    {
        var catalog = Catalog();
        await using var connection = catalog.Connection();

        Assert.NotNull(await SqliteProvider.Instance.CreateCatalog(connection).ConstraintAsync("t", "uq_b"));

        Assert.Contains("lower(\"tbl_name\") = lower(", Assert.Single(catalog.Executed), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "validation of a SQLite run accepts the guarded add and both drops")]
    public void Validate_accepts()
    {
        SqliteProvider.Instance.Planner.Validate([Add(), new DropConstraint("t", "c", true), new DropForeignKey("f", "t") { IfExists = true }]);
    }

    [Fact(DisplayName = "a script holding a guarded add or a drop plans each member against the catalogue")]
    public async Task Script_members()
    {
        Assert.Empty(await Plan(Catalog(), new Script([new DropConstraint("t", "nope", true)])));
        Assert.NotEmpty(await Plan(Catalog(), new Script([new DropConstraint("t", "uq_b", true)])));
    }
}
