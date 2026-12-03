using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

// ORML-281 on the Unit tier: what the four builder members make (record equality of the nodes), and every refusal at the call,
// when CreateTable returns and in the compiler, by name and by parameter, with nothing added after a refusal.
public sealed class CheckConstraintBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static ColumnPredicate Positive(string column = "a") =>
        ColumnPredicate.Greater(ColumnValue.Column(column), ColumnValue.Integer(0));

    private static Node PositiveNode(string column = "a") => new Compare(CompareOp.Greater, new ColumnRef(column), new IntLit(0));

    [Fact(DisplayName = "AddCheckConstraint builds an AddConstraint over a CheckDef with the predicate node, and ifNotExists (named or fourth positional) is the guard flag")]
    public void Add_builds_the_node()
    {
        var plain = Builder().AddCheckConstraint("t", "ck", Positive()).Nodes;
        var guarded = Builder().AddCheckConstraint("t", "ck", Positive(), true).Nodes;
        var named = Builder().AddCheckConstraint("t", "ck", Positive(), ifNotExists: true).Nodes;

        Assert.Equal([new AddConstraint("t", new CheckDef("ck", PositiveNode()))], plain);
        Assert.Equal([new AddConstraint("t", new CheckDef("ck", PositiveNode())) { IfNotExists = true }], guarded);
        Assert.Equal(guarded, named);
    }

    [Fact(DisplayName = "an IndexCondition converts to the predicate, and Always is accepted")]
    public void Index_condition_and_always()
    {
        IndexCondition condition = IndexCondition.Of("a", IndexFilterOp.Greater, 0L);
        var converted = Builder().AddCheckConstraint("t", "ck", condition).Nodes;
        var always = Builder().AddCheckConstraint("t", "ck", ColumnPredicate.Always()).Nodes;

        Assert.Equal([new AddConstraint("t", new CheckDef("ck", PositiveNode()))], converted);
        Assert.Equal([new AddConstraint("t", new CheckDef("ck", new BoolLit(true)))], always);
    }

    [Fact(DisplayName = "DropCheckConstraint builds the existing DropConstraint restricted to the check kind, strict by default, with ifExists as the third parameter")]
    public void Drop_builds_the_node()
    {
        var strict = Builder().DropCheckConstraint("t", "ck").Nodes;
        var guarded = Builder().DropCheckConstraint("t", "ck", true).Nodes;
        var named = Builder().DropCheckConstraint("t", "ck", ifExists: true).Nodes;

        Assert.Equal([new DropConstraint("t", "ck", false) { OnlyKind = CatalogConstraintKind.Check }], strict);
        Assert.Equal([new DropConstraint("t", "ck", true) { OnlyKind = CatalogConstraintKind.Check }], guarded);
        Assert.Equal(guarded, named);
    }

    [Fact(DisplayName = "Check and ColumnCheck inside CreateTable make a table-level CheckDef after the columns in call order and a CheckDef on the column, on Column, DecimalColumn and JsonbColumn")]
    public void Create_table_carries_the_definitions()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t
            .Column("a", ColumnType.Int32)
            .DecimalColumn("price", 12, 2)
            .JsonbColumn("doc")
            .Check("ck_two", Positive())
            .ColumnCheck("a", "ck_a", Positive())
            .ColumnCheck("price", "ck_price", ColumnPredicate.GreaterOrEqual(ColumnValue.Column("price"), ColumnValue.Decimal(0m)))
            .ColumnCheck("doc", "ck_doc", ColumnPredicate.IsNotNull(ColumnValue.Column("doc")))
            .Check("ck_one", Positive())).Nodes));

        var columns = node.Columns.Cast<ColumnDef>().ToList();
        Assert.Equal("ck_a", columns[0].Check!.Constraint);
        Assert.Equal(PositiveNode(), columns[0].Check!.Predicate);
        Assert.Equal("ck_price", columns[1].Check!.Constraint);
        Assert.Equal("ck_doc", columns[2].Check!.Constraint);
        Assert.Equal<Node>([new CheckDef("ck_two", PositiveNode()), new CheckDef("ck_one", PositiveNode())], node.Constraints!);
    }

    [Fact(DisplayName = "a column keeps its other settings when its check is attached, and a column without a check has none")]
    public void Column_keeps_its_settings()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t
            .Column("a", ColumnType.Int32, nullable: false, defaultValue: new IntLit(1))
            .Column("b", ColumnType.Int32)
            .ColumnCheck("a", "ck", Positive())).Nodes));

        var a = (ColumnDef)node.Columns[0];
        Assert.Equal(new ColumnDef("a", new TypeRef(ColumnType.Int32), false, false, new IntLit(1)) { Check = new CheckDef("ck", PositiveNode()) }, a);
        Assert.Null(((ColumnDef)node.Columns[1]).Check);
        Assert.Null(node.Constraints);
    }

    [Fact(DisplayName = "a check may be declared before the column it names: the rules read the whole table when CreateTable returns")]
    public void Table_level_call_order_is_free()
    {
        var node = Assert.IsType<CreateTable>(Assert.Single(Builder().CreateTable("t", t => t
            .Check("ck", Positive("b"))
            .Column("b", ColumnType.Int32)).Nodes));

        Assert.Single(node.Constraints!);
    }

    // MemberData, not InlineData: an attribute argument cannot carry a lone surrogate.
    public static TheoryData<string?> BadNames() => new() { null, "", "  ", "n\0", "n\udc00" };

    [Theory(DisplayName = "a null name is an ArgumentNullException and an empty, blank, NUL or lone-surrogate name an ArgumentException, parameter name, on Check, ColumnCheck, AddCheckConstraint and DropCheckConstraint")]
    [MemberData(nameof(BadNames))]
    public void Bad_names(string? name)
    {
        var builder = Builder();
        var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);

        var add = Assert.ThrowsAny<ArgumentException>(() => builder.AddCheckConstraint("t", name!, Positive()));
        var drop = Assert.ThrowsAny<ArgumentException>(() => builder.DropCheckConstraint("t", name!));
        var check = Assert.ThrowsAny<ArgumentException>(() => table.Check(name!, Positive()));
        var column = Assert.ThrowsAny<ArgumentException>(() => table.ColumnCheck("a", name!, Positive()));

        foreach (var refusal in new[] { add, drop, check, column })
        {
            Assert.IsType(name is null ? typeof(ArgumentNullException) : typeof(ArgumentException), refusal);
            Assert.Equal("name", refusal.ParamName);
        }
        Assert.Empty(builder.Nodes);
        Assert.Empty(table.Constraints);
        Assert.Null(((ColumnDef)table.Columns[0]).Check);
    }

    [Theory(DisplayName = "a null, blank or untypable table is refused by parameter name before any operation is added, on both migration members")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("t\0")]
    public void Bad_tables(string? table)
    {
        var builder = Builder();

        var add = Assert.ThrowsAny<ArgumentException>(() => builder.AddCheckConstraint(table!, "ck", Positive()));
        var drop = Assert.ThrowsAny<ArgumentException>(() => builder.DropCheckConstraint(table!, "ck"));

        Assert.Equal("table", add.ParamName);
        Assert.Equal("table", drop.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a null predicate is an ArgumentNullException by parameter name on all three members, and a null table builder is refused")]
    public void Null_predicate_and_table()
    {
        var builder = Builder();
        var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);

        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => builder.AddCheckConstraint("t", "ck", null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => table.Check("ck", null!)).ParamName);
        Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => table.ColumnCheck("a", "ck", null!)).ParamName);
        Assert.Throws<ArgumentNullException>(() => TableConstraints.Check(null!, "ck", Positive()));
        Assert.Throws<ArgumentNullException>(() => TableConstraints.ColumnCheck(null!, "a", "ck", Positive()));
        Assert.Empty(builder.Nodes);
    }

    public static TheoryData<string?> BadColumns() => new() { null, "", "  ", "c\0", "c\udc00" };

    [Theory(DisplayName = "ColumnCheck refuses a null, blank or untypable column by parameter name")]
    [MemberData(nameof(BadColumns))]
    public void Bad_column(string? column)
    {
        var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);

        var refusal = Assert.ThrowsAny<ArgumentException>(() => table.ColumnCheck(column!, "ck", Positive()));

        Assert.IsType(column is null ? typeof(ArgumentNullException) : typeof(ArgumentException), refusal);
        Assert.Equal("column", refusal.ParamName);
    }

    private static ColumnPredicate WithClock() => ColumnPredicate.Greater(ColumnValue.Column("a"), ColumnValue.Now());

    private static ColumnPredicate Nested() => ColumnPredicate.And(Positive(), ColumnPredicate.Not(WithClock()));

    [Fact(DisplayName = "a predicate that reads the clock is refused at the call by parameter name, naming ColumnValue.Now, at any depth, on all three members, and nothing is added")]
    public void The_clock_is_refused()
    {
        var builder = Builder();
        var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);

        foreach (var predicate in new[] { WithClock(), Nested() })
        {
            var refusals = new[]
            {
                Assert.Throws<ArgumentException>(() => builder.AddCheckConstraint("t", "ck", predicate)),
                Assert.Throws<ArgumentException>(() => table.Check("ck", predicate)),
                Assert.Throws<ArgumentException>(() => table.ColumnCheck("a", "ck", predicate)),
            };
            foreach (var refusal in refusals)
            {
                Assert.Equal("predicate", refusal.ParamName);
                Assert.Contains("ColumnValue.Now", refusal.Message, StringComparison.Ordinal);
                Assert.Contains("reads the clock", refusal.Message, StringComparison.Ordinal);
            }
        }
        Assert.Empty(builder.Nodes);
        Assert.Empty(table.Constraints);
        Assert.Null(((ColumnDef)table.Columns[0]).Check);
    }

    [Fact(DisplayName = "the compiler refuses a hand-built CheckDef that reads the clock (ClockNow or ClockPlusMinutes, at any depth) on both providers, in CreateTable, in AddConstraint and on a column")]
    public void The_compiler_refuses_the_clock()
    {
        var clocks = new Node[]
        {
            new Compare(CompareOp.Greater, new ColumnRef("a"), new ClockNow()),
            new And(new BoolLit(true), new Compare(CompareOp.Less, new ColumnRef("a"), new ClockPlusMinutes(new IntLit(5)))),
        };
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
            foreach (var predicate in clocks)
            {
                var check = new CheckDef("ck", predicate);
                var nodes = new Node[]
                {
                    new AddConstraint("t", check),
                    new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [check]),
                    new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = check }]),
                };
                foreach (var node in nodes)
                {
                    var refusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(node, provider));
                    Assert.Equal("node", refusal.ParamName);
                    Assert.Contains("reads the clock", refusal.Message, StringComparison.Ordinal);
                }
            }
    }

    [Fact(DisplayName = "ColumnCheck on a column that is not declared yet, on a column that already has a check, and with the other casing, is refused by name and changes nothing")]
    public void Column_check_refusals()
    {
        var table = new TableBuilder(PostgresProvider.Instance).Column("a", ColumnType.Int32);

        var missing = Assert.Throws<ArgumentException>(() => table.ColumnCheck("ghost", "ck", Positive()));
        var cased = Assert.Throws<ArgumentException>(() => table.ColumnCheck("A", "ck", Positive()));
        table.ColumnCheck("a", "first", Positive());
        var twice = Assert.Throws<ArgumentException>(() => table.ColumnCheck("a", "second", Positive()));

        Assert.Equal("column", missing.ParamName);
        Assert.Contains("no column named 'ghost'", missing.Message, StringComparison.Ordinal);
        Assert.Contains("no column named 'A'", cased.Message, StringComparison.Ordinal);
        Assert.Contains("already carries the check 'first'", twice.Message, StringComparison.Ordinal);
        Assert.Contains("Check", twice.Message, StringComparison.Ordinal);
        Assert.Equal("first", ((ColumnDef)table.Columns[0]).Check!.Constraint);
        Assert.Empty(table.Constraints);
    }

    private static ArgumentException Refused(Action<TableBuilder> build)
    {
        var builder = Builder();
        var refusal = Assert.Throws<ArgumentException>(() => builder.CreateTable("orders", build));
        Assert.Equal("build", refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "a predicate column the table does not declare is refused by table, constraint and column when CreateTable returns, for a table-level and a column-level check, and names are compared exactly")]
    public void Undeclared_predicate_column()
    {
        var table = Refused(t => t.Column("a", ColumnType.Int32).Check("ck_x", Positive("ghost")));
        var column = Refused(t => t.Column("a", ColumnType.Int32).ColumnCheck("a", "ck_y", ColumnPredicate.And(Positive(), Positive("ghost"))));
        var cased = Refused(t => t.Column("a", ColumnType.Int32).Check("ck_z", Positive("A")));

        Assert.Contains("table 'orders': the check 'ck_x' names column 'ghost', which the table does not declare", table.Message, StringComparison.Ordinal);
        Assert.Contains("the check 'ck_y' names column 'ghost'", column.Message, StringComparison.Ordinal);
        Assert.Contains("column 'A'", cased.Message, StringComparison.Ordinal);
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Check("ck", ColumnPredicate.Always())).Nodes);
    }

    [Fact(DisplayName = "a constraint name that another constraint of the same CREATE TABLE carries, a check at either level, a unique or a foreign key, is refused by table and name, ASCII case-insensitively, and e-acute and E-acute are two names")]
    public void Duplicate_constraint_names()
    {
        foreach (var refusal in new[]
        {
            Refused(t => t.Column("a", ColumnType.Int32).Check("ck", Positive()).Check("ck", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).Check("ck", Positive()).Check("CK", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).ColumnCheck("a", "ck", Positive()).Check("Ck", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).Column("b", ColumnType.Int32).ColumnCheck("a", "ck", Positive()).ColumnCheck("b", "CK", Positive("b"))),
            Refused(t => t.Column("a", ColumnType.Int32).Unique("x", "a").Check("X", Positive())),
            Refused(t => t.Column("a", ColumnType.Int32).Check("fk", Positive()).ForeignKey("FK", "a", "p", "id")),
        })
        {
            Assert.Contains("table 'orders' declares the constraint name", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("twice", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Single(Builder().CreateTable("t", t => t.Column("a", ColumnType.Int32).Check("é", Positive()).Check("É", Positive())).Nodes);
    }

    [Fact(DisplayName = "the compiler runs the duplicate-name rule over a hand-built CreateTable that holds a column-level check beside a table-level one, on both providers")]
    public void The_compiler_reads_the_column_clause()
    {
        var column = new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = new CheckDef("ck", PositiveNode()) };
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var refusal = Assert.Throws<ArgumentException>(() => DdlCompiler.Validate(new CreateTable("t", [column], [new CheckDef("CK", PositiveNode())]), provider));

            Assert.Contains("table 't' declares the constraint name 'CK' twice", refusal.Message, StringComparison.Ordinal);
            DdlCompiler.Validate(new CreateTable("t", [column], [new CheckDef("other", PositiveNode())]), provider);
        }
    }

    [Fact(DisplayName = "the constraint name, a predicate column and a table-level or column-level check are held to the 63-byte limit on PostgreSQL before any statement in every form, 63 bytes are accepted and SQLite has no limit")]
    public void Identifier_limits()
    {
        var name63 = new string('n', 63);
        var name64 = new string('n', 64);
        var column64 = new string('c', 64);
        var wide = new CheckDef(name64, PositiveNode());
        var wideColumn = new CheckDef("ck", PositiveNode(column64));

        foreach (var node in new Node[]
        {
            new AddConstraint("t", wide),
            new AddConstraint("t", wide) { IfNotExists = true },
            new AddConstraint("t", wideColumn),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [wide]),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32))], [wideColumn]),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = wide }]),
            new CreateTable("t", [new ColumnDef("a", new TypeRef(ColumnType.Int32)) { Check = wideColumn }]),
            new DropConstraint("t", name64) { OnlyKind = CatalogConstraintKind.Check },
            new DropConstraint("t", name64, true) { OnlyKind = CatalogConstraintKind.Check },
        })
        {
            var refusal = Assert.Throws<IdentifierTooLongException>(() => DdlCompiler.Validate(node, PostgresProvider.Instance));
            Assert.Equal(64, refusal.Bytes);
            DdlCompiler.Validate(node, SqliteProvider.Instance);
        }
        DdlCompiler.Validate(new AddConstraint("t", new CheckDef(name63, PositiveNode(new string('c', 63)))), PostgresProvider.Instance);
        Assert.Throws<IdentifierTooLongException>(() => Builder().AddCheckConstraint("t", name64, Positive()).Render(PostgresProvider.Instance));
        Assert.Throws<IdentifierTooLongException>(() => Builder().DropCheckConstraint("t", name64).Render(PostgresProvider.Instance));
    }

    [Fact(DisplayName = "no parameter of a new public member can take a Node or statement text: every one is a string, a bool, a ColumnPredicate or the table builder, and no member is named for a provider")]
    public void No_member_takes_text_or_a_node()
    {
        var members = new[]
        {
            typeof(TableConstraints).GetMethod(nameof(TableConstraints.Check))!,
            typeof(TableConstraints).GetMethod(nameof(TableConstraints.ColumnCheck))!,
            typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.AddCheckConstraint))!,
            typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.DropCheckConstraint))!,
        };

        foreach (var member in members)
        {
            Assert.DoesNotContain("postgres", member.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sqlite", member.Name, StringComparison.OrdinalIgnoreCase);
            foreach (var parameter in member.GetParameters())
            {
                var type = parameter.ParameterType;
                Assert.False(typeof(Node).IsAssignableFrom(type), member.Name + "." + parameter.Name);
                Assert.True(
                    type == typeof(string) || type == typeof(bool) || type == typeof(ColumnPredicate) || type == typeof(TableBuilder),
                    member.Name + "." + parameter.Name + " is " + type);
            }
        }
        Assert.Equal(["table", "name", "predicate", "ifNotExists"], members[2].GetParameters().Select(p => p.Name));
        Assert.Equal(["table", "name", "ifExists"], members[3].GetParameters().Select(p => p.Name));
        Assert.Equal(["table", "column", "name", "predicate"], members[1].GetParameters().Select(p => p.Name));
        Assert.Equal(["table", "name", "predicate"], members[0].GetParameters().Select(p => p.Name));
    }

    [Fact(DisplayName = "the published Column, DecimalColumn and JsonbColumn signatures are unchanged by the check members: no check parameter")]
    public void Published_signatures_are_unchanged()
    {
        Assert.Equal(["name", "type", "nullable", "primaryKey", "defaultValue"], typeof(TableBuilder).GetMethod(nameof(TableBuilder.Column))!.GetParameters().Select(p => p.Name));
        Assert.Equal(["name", "precision", "scale", "nullable", "primaryKey", "defaultValue"], typeof(TableBuilder).GetMethod(nameof(TableBuilder.DecimalColumn))!.GetParameters().Select(p => p.Name));
        Assert.Equal(["name", "nullable"], typeof(TableBuilder).GetMethod(nameof(TableBuilder.JsonbColumn))!.GetParameters().Select(p => p.Name));
    }
}
