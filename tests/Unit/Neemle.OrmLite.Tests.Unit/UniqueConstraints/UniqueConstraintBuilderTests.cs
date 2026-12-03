using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// ORML-286 on the Unit tier: what the three builder members make (record equality of the nodes), and every refusal at the call
// and when CreateTable returns, by name and by parameter, with nothing added to the builder after a refusal.
public sealed class UniqueConstraintBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static NodeList Cols(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    [Fact(DisplayName = "AddUniqueConstraint builds an AddConstraint over a UniqueDef with the columns in call order, for the list and the single-column member, and ifNotExists is the guard flag")]
    public void Add_builds_the_node()
    {
        var list = Builder().AddUniqueConstraint("t", "uq", ["b", "a"]).Nodes;
        var single = Builder().AddUniqueConstraint("t", "uq", "b").Nodes;
        var guarded = Builder().AddUniqueConstraint("t", "uq", ["b", "a"], true).Nodes;
        var named = Builder().AddUniqueConstraint("t", "uq", "b", ifNotExists: true).Nodes;

        Assert.Equal([new AddConstraint("t", new UniqueDef("uq", Cols("b", "a")))], list);
        Assert.Equal([new AddConstraint("t", new UniqueDef("uq", Cols("b")))], single);
        Assert.Equal([new AddConstraint("t", new UniqueDef("uq", Cols("b", "a"))) { IfNotExists = true }], guarded);
        Assert.Equal([new AddConstraint("t", new UniqueDef("uq", Cols("b"))) { IfNotExists = true }], named);
    }

    [Fact(DisplayName = "the list member copies the list: a list changed after the call changes nothing")]
    public void The_list_is_copied()
    {
        var columns = new List<string> { "a", "b" };
        var builder = Builder().AddUniqueConstraint("t", "uq", columns);

        columns[0] = "z";
        columns.Add("c");

        Assert.Equal([new AddConstraint("t", new UniqueDef("uq", Cols("a", "b")))], builder.Nodes);
    }

    [Fact(DisplayName = "PrimaryKey and Unique inside CreateTable make one TablePrimaryKey and one UniqueDef after the columns, in call order")]
    public void Create_table_carries_the_definitions()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t
            .Column("b", ColumnType.Int32, nullable: false)
            .Column("a", ColumnType.Int32, nullable: false)
            .Unique("uq", "a", "b")
            .PrimaryKey("b", "a")
            .Unique("uq2", "a")
            .Unique("uq_ba", "b", "a")).Nodes));

        Assert.Equal(2, node.Columns.Count);
        Assert.Equal<Node>(
            [new UniqueDef("uq", Cols("a", "b")), new TablePrimaryKey(Cols("b", "a")), new UniqueDef("uq2", Cols("a")), new UniqueDef("uq_ba", Cols("b", "a"))],
            node.Constraints!);
    }

    [Fact(DisplayName = "a key declared before its columns is valid: the rules read the whole table when CreateTable returns")]
    public void Call_order_is_free()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t
            .PrimaryKey("a", "b")
            .Unique("uq", "b")
            .Column("a", ColumnType.Int32, nullable: false)
            .Column("b", ColumnType.Int32, nullable: false)).Nodes));

        Assert.Equal(2, node.Constraints!.Count);
    }

    public static TheoryData<string[]?, string> BadColumns() => new()
    {
        { null, "ArgumentNullException" },
        { [], "ArgumentException" },
        { ["a", null!], "ArgumentNullException" },
        { ["a", ""], "ArgumentException" },
        { ["a", "   "], "ArgumentException" },
        { ["a", "b\0"], "ArgumentException" },
        { ["a", "b\ud800"], "ArgumentException" },
        { ["a", "b", "a"], "ArgumentException" },
    };

    private static Type ExceptionType(string name) => name == "ArgumentNullException" ? typeof(ArgumentNullException) : typeof(ArgumentException);

    [Theory(DisplayName = "a bad column list is refused at the call by parameter name, on all three members, and nothing is added")]
    [MemberData(nameof(BadColumns))]
    public void Bad_columns_are_refused_at_the_call(string[]? columns, string expected)
    {
        var builder = Builder();

        var add = Assert.ThrowsAny<ArgumentException>(() => builder.AddUniqueConstraint("t", "uq", columns!));
        var key = Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).PrimaryKey(columns!));
        var unique = Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Unique("uq", columns!));

        foreach (var refusal in new[] { add, key, unique })
        {
            Assert.IsType(ExceptionType(expected), refusal);
            Assert.Equal("columns", refusal.ParamName);
        }
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a refused column names its position, a repeated one both positions, and the member that refused")]
    public void Refusals_name_the_position_and_the_member()
    {
        var blank = Assert.Throws<ArgumentException>(() => Builder().AddUniqueConstraint("t", "uq", ["a", " "]));
        var nul = Assert.Throws<ArgumentNullException>(() => Builder().AddUniqueConstraint("t", "uq", ["a", null!]));
        var repeated = Assert.Throws<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).PrimaryKey("a", "b", "a"));
        var empty = Assert.Throws<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Unique("uq"));

        Assert.Contains("AddUniqueConstraint: column 2 is empty or blank", blank.Message, StringComparison.Ordinal);
        Assert.Contains("column 2 is null", nul.Message, StringComparison.Ordinal);
        Assert.Contains("'a' is named at positions 1 and 3", repeated.Message, StringComparison.Ordinal);
        Assert.Contains("PrimaryKey", repeated.Message, StringComparison.Ordinal);
        Assert.Contains("Unique needs at least one column", empty.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "column names that differ only in case are two columns: they are compared exactly")]
    public void Columns_are_compared_exactly() =>
        Assert.Single(Builder().AddUniqueConstraint("t", "uq", ["a", "A"]).Nodes);

    // MemberData, not InlineData: an attribute argument cannot carry a lone surrogate.
    public static TheoryData<string?> BadNames() => new() { null, "", "  ", "n\0", "n\udc00" };

    [Theory(DisplayName = "a null name is an ArgumentNullException and an empty, blank, NUL or lone-surrogate name an ArgumentException, parameter name, on Unique and AddUniqueConstraint")]
    [MemberData(nameof(BadNames))]
    public void Bad_names(string? name)
    {
        var builder = Builder();

        var add = Assert.ThrowsAny<ArgumentException>(() => builder.AddUniqueConstraint("t", name!, ["a"]));
        var unique = Assert.ThrowsAny<ArgumentException>(() => new TableBuilder(PostgresProvider.Instance).Unique(name!, "a"));

        foreach (var refusal in new[] { add, unique })
        {
            Assert.IsType(name is null ? typeof(ArgumentNullException) : typeof(ArgumentException), refusal);
            Assert.Equal("name", refusal.ParamName);
        }
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "a null, blank or untypable table is refused by parameter name before any operation is added")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("t\0")]
    public void Bad_tables(string? table)
    {
        var builder = Builder();

        var refusal = Assert.ThrowsAny<ArgumentException>(() => builder.AddUniqueConstraint(table!, "uq", "a"));

        Assert.Equal("table", refusal.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "PrimaryKey and Unique refuse a null table builder")]
    public void Null_table_builder()
    {
        Assert.Throws<ArgumentNullException>(() => TableConstraints.PrimaryKey(null!, "a"));
        Assert.Throws<ArgumentNullException>(() => TableConstraints.Unique(null!, "uq", "a"));
    }

    private static ArgumentException Refused(Action<TableBuilder> build)
    {
        var builder = Builder();
        var refusal = Assert.Throws<ArgumentException>(() => builder.CreateTable("orders", build));
        Assert.Equal("build", refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "a PrimaryKey column the table does not declare is refused by table and column when CreateTable returns, in either call order")]
    public void Undeclared_key_column()
    {
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a", "ghost")),
            Refused(t => t.PrimaryKey("a", "ghost").Column("a", ColumnType.Int32, nullable: false)),
            Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("A")),
        })
            Assert.Contains("table 'orders': PrimaryKey names column", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'ghost'", Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a", "ghost")).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Unique column the table does not declare is refused by table, constraint and column, and a nullable unique column is accepted")]
    public void Undeclared_unique_column()
    {
        var refusal = Refused(t => t.Column("a", ColumnType.Int32).Unique("uq_x", "a", "ghost"));

        Assert.Contains("the unique constraint 'uq_x' names column 'ghost'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("table 'orders'", refusal.Message, StringComparison.Ordinal);
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Unique("uq", "a")).Nodes);
    }

    [Fact(DisplayName = "a PrimaryKey column declared nullable is refused by name and says how to fix it, never rewritten")]
    public void Nullable_key_column()
    {
        var refusal = Refused(t => t.Column("a", ColumnType.Int32, nullable: false).Column("b", ColumnType.Int32).PrimaryKey("a", "b"));

        Assert.Contains("PrimaryKey names column 'b', which is declared nullable", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("nullable: false", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("nullable", Refused(t => t.PrimaryKey("b").Column("b", ColumnType.Int32)).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PrimaryKey together with a column-level primaryKey: true is refused by name, in either call order")]
    public void Key_beside_a_column_level_key()
    {
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("id", ColumnType.Int32, nullable: false, primaryKey: true).Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a")),
            Refused(t => t.PrimaryKey("a").Column("a", ColumnType.Int32, nullable: false).Column("id", ColumnType.Int32, nullable: false, primaryKey: true)),
        })
        {
            Assert.Contains("PrimaryKey is declared and column 'id' is declared primaryKey: true", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("table 'orders'", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "PrimaryKey called twice is refused by name, and two column-level primaryKey: true columns are refused at build time instead of by the provider")]
    public void Two_keys()
    {
        var twice = Refused(t => t.Column("a", ColumnType.Int32, nullable: false).PrimaryKey("a").PrimaryKey("a"));
        var two = Refused(t => t.Column("a", ColumnType.Int32, nullable: false, primaryKey: true).Column("b", ColumnType.Int32, nullable: false, primaryKey: true));

        Assert.Contains("PrimaryKey was called 2 times", twice.Message, StringComparison.Ordinal);
        Assert.Contains("columns 'a' and 'b' are both declared primaryKey: true", two.Message, StringComparison.Ordinal);
        Assert.Contains("PrimaryKey", two.Message, StringComparison.Ordinal);
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32, nullable: false, primaryKey: true).Column("b", ColumnType.Int32)).Nodes);
    }

    [Fact(DisplayName = "a constraint name that another constraint of the same CREATE TABLE carries is refused by table and name, ASCII case-insensitively, for unique and foreign key, and e-acute and E-acute are two names")]
    public void Duplicate_constraint_names()
    {
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("a", ColumnType.Int32).Unique("uq", "a").Unique("uq", "a")),
            Refused(t => t.Column("a", ColumnType.Int32).Unique("uq", "a").Unique("UQ", "a")),
            Refused(t => t.Column("a", ColumnType.Int32).Unique("fk", "a").ForeignKey("FK", "a", "p", "id")),
            Refused(t => t.Column("a", ColumnType.Int32).ForeignKey("fk", "a", "p", "id").Unique("fk", "a")),
        })
        {
            Assert.Contains("table 'orders' declares the constraint name", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("twice", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Unique("é", "a").Unique("É", "a")).Nodes);
    }

    [Fact(DisplayName = "a table with no definitions makes the CreateTable it always made, with no constraints list")]
    public void Plain_table_unchanged()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32)).Nodes));

        Assert.Null(node.Constraints);
    }

    [Fact(DisplayName = "the duplicate-name rule also runs where DdlCompiler validates a hand-built CreateTable, reading definitions in Columns and in Constraints, and the key rules do not")]
    public void The_compiler_runs_the_name_rule_only()
    {
        var unique = new UniqueDef("uq", Cols("a"));
        var fk = new ForeignKeyDef("UQ", Cols("a"), "p", Cols("id"));

        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var inColumns = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), unique, fk]), provider));
            var split = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), unique], [fk]), provider));
            Assert.Equal("node", inColumns.ParamName);
            Assert.Contains("table 't' declares the constraint name 'UQ' twice", split.Message, StringComparison.Ordinal);

            DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), new UniqueDef("é", Cols("a")), new UniqueDef("É", Cols("a"))]), provider);
            DdlCompiler.Validate(new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)), new TablePrimaryKey(Cols("a", "ghost")), new TablePrimaryKey(Cols("a"))]), provider);
        }
    }

    [Fact(DisplayName = "the constraint name and a unique column are held to the 63-byte limit on PostgreSQL before any statement, 63 bytes are accepted and SQLite has no limit")]
    public void Identifier_limits()
    {
        var name63 = new string('n', 63);
        var name64 = new string('n', 64);
        var column64 = new string('c', 64);

        foreach (var node in new Node[]
        {
            new AddConstraint("t", new UniqueDef(name64, Cols("a"))),
            new AddConstraint("t", new UniqueDef(name64, Cols("a"))) { IfNotExists = true },
            new AddConstraint("t", new UniqueDef("uq", Cols("a", column64))),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [new UniqueDef(name64, Cols("a"))]),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [new UniqueDef("uq", Cols(column64))]),
        })
        {
            var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            Assert.Equal(64, refusal.Bytes);
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }
        DdlCompiler.Validate(new AddConstraint("t", new UniqueDef(name63, Cols(new string('c', 63)))), PostgresProvider.Instance);
        Assert.Throws<IdentifierTooLongException>(() => Builder().AddUniqueConstraint("t", name64, "a").Render(PostgresProvider.Instance));
    }
}
