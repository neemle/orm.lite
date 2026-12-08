using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.DataOps;

// ORML-284 U1, U3 and U9 on the Unit tier: what the two builder members record, every refusal at the call (by argument
// name, before any node is recorded), the values of ColumnAssignment, and that no public member takes SQL text or a node.
public sealed class DataOpBuilderTests
{
    private static readonly Guid Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static readonly ColumnPredicate Where = ColumnPredicate.Equal(ColumnValue.Column("id"), ColumnValue.Integer(7));

    public static TheoryData<string, ColumnValue, Node> Values() => new()
    {
        { "a column", ColumnValue.Column("b"), new ColumnRef("b") },
        { "text", ColumnValue.Text("x"), new StringLit("x") },
        { "an integer", ColumnValue.Integer(long.MinValue), new IntLit(long.MinValue) },
        { "a decimal keeps its scale", ColumnValue.Decimal(1.50m), new DecimalLit(1.50m) },
        { "true", ColumnValue.Bool(true), new BoolLit(true) },
        { "a uuid", ColumnValue.Uuid(Id), new StringLit("0f8fad5b-d9cb-469f-a165-70867728950e") },
        { "a utc moment", ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc)), new StringLit("2024-05-06T07:08:09.0000000Z") },
        { "an unspecified moment", ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Unspecified)), new StringLit("2024-05-06T07:08:09.0000000Z") },
        { "an offset moment", ColumnValue.Timestamp(new DateTimeOffset(2024, 5, 6, 9, 8, 9, TimeSpan.FromHours(2))), new StringLit("2024-05-06T07:08:09.0000000Z") },
        { "the null literal", ColumnValue.NullLiteral(), new NullLit() },
        { "now", ColumnValue.Now(), new ClockNow() },
        { "lower", ColumnValue.Lower(ColumnValue.Column("b")), ColumnValue.Lower(ColumnValue.Column("b")).ToNode() },
        { "length", ColumnValue.Length(ColumnValue.Column("b")), ColumnValue.Length(ColumnValue.Column("b")).ToNode() },
        { "coalesce", ColumnValue.Coalesce(ColumnValue.Column("b"), ColumnValue.Text("")), ColumnValue.Coalesce(ColumnValue.Column("b"), ColumnValue.Text("")).ToNode() },
        { "a JSON key", ColumnValue.JsonKeyValue("doc", new JsonKey("k")), ColumnValue.JsonKeyValue("doc", new JsonKey("k")).ToNode() },
        { "a JSON number key", ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number), ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number).ToNode() },
        { "a JSON boolean key", ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Boolean), ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Boolean).ToNode() },
    };

    [Theory(DisplayName = "ORML-284 AC1 ColumnAssignment.Set records the one Assignment node of its column and the term, for every kind of term")]
    [MemberData(nameof(Values))]
    public void Set_records_one_assignment(string what, ColumnValue value, Node expected)
    {
        var assignment = ColumnAssignment.Set("a", value);

        Assert.Equal(new Assignment(new ColumnRef("a"), expected), assignment.ToNode());
        Assert.True(what.Length > 0);
    }

    [Fact(DisplayName = "ORML-284 AC1 UpdateData records one UpdateData node: assignments in the order given, the table and the predicate")]
    public void UpdateData_records_one_node()
    {
        var builder = Builder().UpdateData("t", [ColumnAssignment.Set("b", ColumnValue.Column("a")), ColumnAssignment.Set("a", ColumnValue.Column("b"))], Where);

        var node = Assert.IsType<UpdateData>(Assert.Single(builder.Nodes));
        Assert.Equal("t", node.Table);
        Assert.Equal<Node>(
            [new Assignment(new ColumnRef("b"), new ColumnRef("a")), new Assignment(new ColumnRef("a"), new ColumnRef("b"))],
            node.Assignments.ToList());
        Assert.Equal(Where.ToNode(), node.Where);
        Assert.Equal(["UPDATE \"t\" SET \"b\" = \"a\", \"a\" = \"b\" WHERE \"id\" = 7"], builder.Render(PostgresProvider.Instance));
        Assert.Equal(["UPDATE \"t\" SET \"b\" = \"a\", \"a\" = \"b\" WHERE \"id\" = 7"], builder.Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "ORML-284 AC2 DeleteData with a predicate records one DeleteDataWhere node, and the IN-list overload still records DeleteData with the same fields")]
    public void DeleteData_overloads()
    {
        var builder = Builder().DeleteDataWhere("t", Where).DeleteData("t", "c", 1, "x");

        Assert.Equal(new DeleteDataWhere("t", Where.ToNode()), builder.Nodes[0]);
        Assert.Equal(new DeleteData("t", "c", [new IntLit(1), new StringLit("x")]), builder.Nodes[1]);
        Assert.Equal(["DELETE FROM \"t\" WHERE \"id\" = 7", "DELETE FROM \"t\" WHERE \"c\" IN (1, 'x')"], builder.Render(PostgresProvider.Instance));
    }

    [Fact(DisplayName = "ORML-284 AC3 the explicit Always predicate is the only way to touch every row, and it is written WHERE true")]
    public void Always_touches_every_row()
    {
        var builder = Builder()
            .UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.NullLiteral())], ColumnPredicate.Always())
            .DeleteDataWhere("t", ColumnPredicate.Always());

        // ORML-353 (D2): SQLite writes the flag of Always as 1.
        Assert.Equal(
            ["UPDATE \"t\" SET \"a\" = NULL WHERE 1", "DELETE FROM \"t\" WHERE 1"],
            builder.Render(SqliteProvider.Instance));
    }

    [Fact(DisplayName = "ORML-284 AC3 two assignments of the names a and A are accepted at the call: only SQLite reads them as one column, and its planner refuses them")]
    public void The_call_compares_names_exactly()
    {
        var builder = Builder().UpdateData("t", [ColumnAssignment.Set("a", ColumnValue.Integer(1)), ColumnAssignment.Set("A", ColumnValue.Integer(2))], Where);

        Assert.Single(builder.Nodes);
        Assert.Throws<NotSupportedException>(() => SqliteProvider.Instance.Planner!.Validate(builder.Nodes));
        DdlCompiler.Validate(builder.Nodes[0], PostgresProvider.Instance);
    }

    // A name that is named, not passed: a lone surrogate does not survive the serialization of test data.
    private static string Bad(string kind) => kind switch
    {
        "empty" => "",
        "space" => " ",
        "nul inside" => "a\0b",
        "high inside" => "a\uD83Db",
        "low" => "\uDE00",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static TheoryData<string> BadNames() => ["empty", "space", "nul inside", "high inside", "low"];

    private static IReadOnlyList<ColumnAssignment> One => [ColumnAssignment.Set("a", ColumnValue.Integer(1))];

    private static T Refused<T>(MigrationBuilder builder, Action call, string parameter) where T : ArgumentException
    {
        var refusal = Assert.Throws<T>(call);
        Assert.Equal(parameter, refusal.ParamName);
        Assert.Empty(builder.Nodes);
        return refusal;
    }

    [Fact(DisplayName = "ORML-284 AC3 a null table is refused as a null argument naming table, for both members, and the message names the member")]
    public void A_null_table()
    {
        var builder = Builder();

        var update = Refused<ArgumentNullException>(builder, () => builder.UpdateData(null!, One, Where), "table");
        var delete = Refused<ArgumentNullException>(builder, () => builder.DeleteDataWhere(null!, Where), "table");

        Assert.Contains("UpdateData", update.Message, StringComparison.Ordinal);
        Assert.Contains("DeleteDataWhere", delete.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-284 AC3 a table that is blank, or holds a NUL character or half of a surrogate pair, is refused by name before any node is recorded")]
    [MemberData(nameof(BadNames))]
    public void A_bad_table(string kind)
    {
        var table = Bad(kind);
        var builder = Builder();

        Assert.Contains("UpdateData", Refused<ArgumentException>(builder, () => builder.UpdateData(table, One, Where), "table").Message, StringComparison.Ordinal);
        Assert.Contains("DeleteDataWhere", Refused<ArgumentException>(builder, () => builder.DeleteDataWhere(table, Where), "table").Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-284 AC3 a null column of an assignment is a null argument naming column, and a blank or NUL or lone-surrogate column is refused by the same name")]
    public void A_bad_column()
    {
        Assert.IsType<ArgumentNullException>(Assert.Throws<ArgumentNullException>(() => ColumnAssignment.Set(null!, ColumnValue.Integer(1))));
        Assert.Equal("column", Assert.Throws<ArgumentNullException>(() => ColumnAssignment.Set(null!, ColumnValue.Integer(1))).ParamName);
        foreach (var kind in new[] { "empty", "space", "nul inside", "high inside", "low" })
            Assert.Equal("column", Assert.Throws<ArgumentException>(() => ColumnAssignment.Set(Bad(kind), ColumnValue.Integer(1))).ParamName);
    }

    [Fact(DisplayName = "ORML-284 AC3 a null assignment value is a null argument naming value, and the null literal is a legal value that assigns NULL")]
    public void A_null_value()
    {
        Assert.Equal("value", Assert.Throws<ArgumentNullException>(() => ColumnAssignment.Set("a", null!)).ParamName);

        Assert.Equal(new Assignment(new ColumnRef("a"), new NullLit()), ColumnAssignment.Set("a", ColumnValue.NullLiteral()).ToNode());
    }

    [Fact(DisplayName = "ORML-284 AC3 a null, empty or duplicate set and a null element are refused by name and position before any node is recorded")]
    public void A_bad_set()
    {
        var builder = Builder();
        var a = ColumnAssignment.Set("a", ColumnValue.Integer(1));
        var b = ColumnAssignment.Set("b", ColumnValue.Integer(1));

        Assert.IsType<ArgumentNullException>(Refused<ArgumentNullException>(builder, () => builder.UpdateData("t", null!, Where), "set"));
        Assert.Equal(typeof(ArgumentException), Refused<ArgumentException>(builder, () => builder.UpdateData("t", [], Where), "set").GetType());
        Refused<ArgumentNullException>(builder, () => builder.UpdateData("t", [a, null!, b], Where), "set[1]");
        var duplicate = Refused<ArgumentException>(builder, () => builder.UpdateData("t", [a, b, ColumnAssignment.Set("a", ColumnValue.Integer(2))], Where), "set");

        Assert.Contains("'a'", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("set[0]", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("set[2]", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("UpdateData", duplicate.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-284 AC3 a null where is a null argument naming where, for both members, and the order of the checks is table, set, where")]
    public void A_null_where()
    {
        var builder = Builder();

        Refused<ArgumentNullException>(builder, () => builder.UpdateData("t", One, null!), "where");
        Refused<ArgumentNullException>(builder, () => builder.DeleteDataWhere("t", (ColumnPredicate)null!), "where");
        Refused<ArgumentNullException>(builder, () => builder.UpdateData(null!, null!, null!), "table");
        Refused<ArgumentNullException>(builder, () => builder.UpdateData("t", null!, null!), "set");
        Refused<ArgumentNullException>(builder, () => builder.DeleteDataWhere(null!, (ColumnPredicate)null!), "table");
    }

    [Fact(DisplayName = "ORML-284 AC3 a refusal leaves the builder as it was: operations recorded before it stay, and none is added")]
    public void A_refusal_records_nothing()
    {
        var builder = Builder().DeleteDataWhere("t", Where);

        Assert.Throws<ArgumentNullException>(() => builder.UpdateData("t", One, null!));
        Assert.Throws<ArgumentException>(() => builder.DeleteDataWhere(" ", Where));

        Assert.Single(builder.Nodes);
    }

    [Fact(DisplayName = "ORML-284 AC3 ColumnAssignment is a value: equal when it stands for the same assignment, with a hash and a text of its node")]
    public void ColumnAssignment_is_a_value()
    {
        var one = ColumnAssignment.Set("a", ColumnValue.Integer(1));
        var same = ColumnAssignment.Set("a", ColumnValue.Integer(1));

        Assert.True(one.Equals(same));
        Assert.True(one.Equals((object)same));
        Assert.False(one.Equals((object?)null));
        Assert.False(one.Equals((ColumnAssignment?)null));
        Assert.False(one.Equals("a"));
        Assert.NotEqual(one, ColumnAssignment.Set("a", ColumnValue.Integer(2)));
        Assert.NotEqual(one, ColumnAssignment.Set("b", ColumnValue.Integer(1)));
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.Equal(one.ToNode().ToString(), one.ToString());
    }

    private static readonly string[] Providers = ["Postgres", "Sqlite", "Npgsql", "SqlServer", "MsSql", "MySql", "Oracle"];

    // The strings the new public members may take, each a name written as a quoted name; keyed by the whole signature.
    private static readonly HashSet<string> AuditedStrings =
    [
        "Neemle.OrmLite.MigrationBuilder.UpdateData(System.String,System.Collections.Generic.IReadOnlyList`1[Neemle.OrmLite.ColumnAssignment],Neemle.OrmLite.ColumnPredicate) table",
        "Neemle.OrmLite.MigrationBuilder.DeleteDataWhere(System.String,Neemle.OrmLite.ColumnPredicate) table",
        "Neemle.OrmLite.ColumnAssignment.Set(System.String,Neemle.OrmLite.ColumnValue) column",
    ];

    private static IEnumerable<MethodBase> Members()
    {
        foreach (var method in typeof(MigrationBuilder).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(m => m.Name is "UpdateData" or "DeleteDataWhere" && m.GetParameters().Any(p => p.ParameterType == typeof(ColumnPredicate))))
            yield return method;
        foreach (var method in typeof(ColumnAssignment).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            yield return method;
        foreach (var constructor in typeof(ColumnAssignment).GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            yield return constructor;
    }

    [Fact(DisplayName = "ORML-284 AC4 every parameter of the new public members is a typed value or an audited name, and none is a node or text for the SQL")]
    public void The_surface_takes_no_text_and_no_node()
    {
        var found = new HashSet<string>();
        foreach (var member in Members())
            foreach (var parameter in member.GetParameters())
            {
                var where = member.DeclaringType!.FullName + "." + member.Name + "("
                    + string.Join(",", member.GetParameters().Select(p => p.ParameterType.ToString())) + ") " + parameter.Name;
                Assert.False(typeof(Node).IsAssignableFrom(parameter.ParameterType), where + " takes a node");
                if (parameter.ParameterType == typeof(string))
                {
                    Assert.Contains(where, AuditedStrings);
                    found.Add(where);
                }
                else if (member.Name == nameof(object.Equals) && parameter.ParameterType == typeof(object)) continue;
                else
                    Assert.True(
                        parameter.ParameterType == typeof(ColumnValue) || parameter.ParameterType == typeof(ColumnPredicate)
                        || parameter.ParameterType == typeof(IReadOnlyList<ColumnAssignment>) || parameter.ParameterType == typeof(ColumnAssignment),
                        where + " takes " + parameter.ParameterType);
            }
        Assert.Equal(AuditedStrings.Order(), found.Order());
    }

    [Fact(DisplayName = "ORML-284 AC4 ColumnAssignment has no public constructor, field or property, is sealed, and no new member names a provider")]
    public void Only_the_factory_makes_an_assignment()
    {
        Assert.Empty(typeof(ColumnAssignment).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(ColumnAssignment).GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
        Assert.Empty(typeof(ColumnAssignment).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
        Assert.True(typeof(ColumnAssignment).IsSealed);
        foreach (var member in Members())
            Assert.DoesNotContain(Providers, p => member.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Providers, p => nameof(ColumnAssignment).Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "ORML-284 AC4 the nodes can still be reached only through the existing Add(Node): the two members take none and return the builder")]
    public void The_members_return_the_builder()
    {
        foreach (var method in Members().OfType<MethodInfo>().Where(m => m.DeclaringType == typeof(MigrationBuilder)))
            Assert.Equal(typeof(MigrationBuilder), method.ReturnType);
    }

    [Fact(DisplayName = "ORML-284 U9 ColumnValue holds exactly the listed public methods (ORML-285 added NewUuid and the Column overload): the name check became internal only")]
    public void ColumnValue_gained_nothing_public()
    {
        var names = typeof(ColumnValue).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).ToList();

        string[] expected =
            ["Coalesce", "Column", "Decimal", "Equals", "GetHashCode", "Bool", "Integer", "JsonKeyValue", "Length", "Lower", "NewUuid", "NullLiteral", "Now", "Text", "Timestamp", "ToNode", "ToString", "Uuid"];
        Assert.Equal(expected.Order(StringComparer.Ordinal), names);
    }
}
