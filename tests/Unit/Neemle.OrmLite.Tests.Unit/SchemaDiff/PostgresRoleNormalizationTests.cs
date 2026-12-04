using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.SchemaDiff;

/// <summary>
/// ORML-590 F1: PostgreSQL reads one dependent row per dependency, and a constraint or index over several columns depends on
/// each of them, so the inventory holds several rows under one kind and name. Normalize yields one row per object and never
/// throws on a count. Rows are [kind, name, definition]; roles are [kind, name, role, value]; no database is involved.
/// </summary>
public sealed class PostgresRoleNormalizationTests
{
    private const string Dependent = "dependent-local:a";

    private const string Table = "uq_pairs";

    private static object?[] Row(string kind, string name, string definition) => [kind, name, definition];

    private static object?[] Role(string kind, string name, string role, string value) => [kind, name, role, value];

    private static string Show(object?[] row) => string.Join("|", row.Select(v => v?.ToString()));

    private static string[] Normalize(object?[][] rows, params object?[][] roles) =>
        PostgresSchemaRoles.Normalize(rows, roles, Table).Select(Show).ToArray();

    [Fact(DisplayName = "AC-590-03 a row with no role row is returned as it is")]
    public void A_row_without_a_role_stays()
    {
        var row = Row("index", "uq_pairs_pkey", "CREATE UNIQUE INDEX uq_pairs_pkey ON uq_pairs (tenant, id)");

        var result = PostgresSchemaRoles.Normalize([row], [], Table);

        Assert.Same(row, Assert.Single(result));
    }

    [Fact(DisplayName = "AC-590-03 the rows of one object collapse to one row whose definition is the sorted definitions, whatever the input order")]
    public void Several_rows_of_one_object_collapse_in_a_fixed_order()
    {
        var name = "table constraint:uq_pairs_pkey on public.uq_pairs";
        var forward = Normalize([Row(Dependent, name, "uq_pairs_pkey:1"), Row(Dependent, name, "uq_pairs_pkey:2")]);
        var backward = Normalize([Row(Dependent, name, "uq_pairs_pkey:2"), Row(Dependent, name, "uq_pairs_pkey:1")]);

        Assert.Equal([Dependent + "|" + name + "|uq_pairs_pkey:1\nuq_pairs_pkey:2"], forward);
        Assert.Equal(forward, backward);
    }

    [Fact(DisplayName = "AC-590-03 rows of different objects stay apart, in the order the objects first appear")]
    public void Different_objects_stay_separate_rows()
    {
        var result = Normalize([Row(Dependent, "b", "b:1"), Row("index", "i", "def"), Row(Dependent, "b", "b:2"),
            Row(Dependent, "a", "a:1")]);

        Assert.Equal([Dependent + "|b|b:1\nb:2", "index|i|def", Dependent + "|a|a:1"], result);
    }

    [Fact(DisplayName = "AC-590-03 several rows of a multi-column constraint with the one role every row shares collapse to one unclassified row")]
    public void A_composite_constraint_is_one_row_and_is_not_rewritten_into_a_role()
    {
        var name = "table constraint:uq_notes_ab on public.uq_notes";
        var result = Normalize([Row(Dependent, name, "uq_notes_ab:2"), Row(Dependent, name, "uq_notes_ab:3")],
            Role(Dependent, name, "constraint", "uq_notes_ab"), Role(Dependent, name, "constraint", "uq_notes_ab"));

        Assert.Equal([Dependent + "|" + name + "|uq_notes_ab:2\nuq_notes_ab:3"], result);
    }

    [Fact(DisplayName = "AC-590-03 several rows of one object whose role rows agree on one role are classified once")]
    public void Several_rows_with_one_agreeing_role_are_classified()
    {
        var name = "default value for column:public.t.c";
        var result = Normalize([Row(Dependent, name, "x:1"), Row(Dependent, name, "x:2")],
            Role(Dependent, name, "default", "c"), Role(Dependent, name, "default", "c"));

        Assert.Equal(["dependent-local:default|c|10:default-v11:c"], result);
    }

    [Fact(DisplayName = "AC-590-03 role rows of one object that disagree leave the row unclassified, and Normalize does not throw")]
    public void Conflicting_roles_leave_the_row()
    {
        var name = "table constraint:uq on public.t";
        var result = Normalize([Row(Dependent, name, "uq:1"), Row(Dependent, name, "uq:2")],
            Role(Dependent, name, "constraint", "uq"), Role(Dependent, name, "default", "a"));

        Assert.Equal([Dependent + "|" + name + "|uq:1\nuq:2"], result);
    }

    [Theory(DisplayName = "AC-590-03 role rows that disagree leave the row unclassified in either order, even when each role alone would classify it (QA QF-1)")]
    [InlineData(true)]
    [InlineData(false)]
    public void Conflicting_roles_that_would_each_classify_leave_the_row(bool defaultFirst)
    {
        var name = "default value for column:public.t.c";
        var asDefault = Role(Dependent, name, "default", "c");
        var asRowType = Role(Dependent, name, "row-type", "");
        var result = Normalize([Row(Dependent, name, "x:1"), Row(Dependent, name, "x:2")],
            defaultFirst ? [asDefault, asRowType] : [asRowType, asDefault]);

        Assert.Equal([Dependent + "|" + name + "|x:1\nx:2"], result);
    }

    [Fact(DisplayName = "AC-590-03 each role of a single-column object still maps as before")]
    public void Every_single_column_role_keeps_its_mapping()
    {
        var result = Normalize(
            [Row("constraint:p", "pk", "PRIMARY KEY (id)"), Row("constraint:n", "nn", "NOT NULL id"),
                Row("constraint:c", "ck", "CHECK (x)"), Row("dependent-local:i", "type:t", "t:0"),
                Row("dependent-local:i", "toast table:x", "x:0"), Row("dependent-local:a", "default value:c", "c:1"),
                Row("dependent-local:a", "table constraint:pk on public.t", "pk:1"),
                Row("dependent-local:a", "table constraint:ghost on public.t", "ghost:1"),
                Row("dependent-local:i", "index:i", "i:0"), Row("dependent-local:n", "other:o", "o:0")],
            Role("constraint:p", "pk", "p", "id"), Role("constraint:n", "nn", "n", "id"),
            Role("constraint:c", "ck", "c", "x"),
            Role("dependent-local:i", "type:t", "row-type", ""), Role("dependent-local:i", "toast table:x", "toast", ""),
            Role("dependent-local:a", "default value:c", "default", "c"),
            Role("dependent-local:a", "table constraint:pk on public.t", "constraint", "pk"),
            Role("dependent-local:a", "table constraint:ghost on public.t", "constraint", "ghost"),
            Role("dependent-local:i", "index:i", "index", "id"), Role("dependent-local:n", "other:o", "other", ""));

        Assert.Equal(
        [
            "constraint:p|pk|14:primary-key-v12:id|True",
            "constraint:n|nn|11:not-null-v12:id|True",
            "constraint:c|ck|CHECK (x)",
            "dependent-local:row-type|row-type|11:row-type-v1",
            "dependent-local:toast|toast-storage|8:toast-v1",
            "dependent-local:default|c|10:default-v11:c",
            "dependent-local:constraint|pk|14:primary-key-v12:id|True",
            "dependent-local:a|table constraint:ghost on public.t|ghost:1",
            "index:pk|index:i|16:primary-index-v12:id|True",
            "dependent-local:n|other:o|o:0",
        ], result);
    }
}
