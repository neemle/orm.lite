using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-311 on the Unit tier, the two provider-realised nodes: the exact text of CustomFieldRead and CustomFieldOperand per
/// kind per dialect (the golden pair that the custom-field index of ORML-312 renders from the same node), the name a quoted
/// literal that no instance can hold outside its grammar, and the visitor arms of both serializers.
/// </summary>
public sealed class CustomFieldQueryNodeTests
{
    // The ORML-311 pattern of an instant: the writer grammar of ORML-310 held to the ranges .NET reads.
    private const string InstantPattern =
        "^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]([.][0-9]{1,7})?"
        + "(Z|[+-]((0[0-9]|1[0-3]):[0-5][0-9]|14:00))$";

    private static string Postgres(Node node) => PostgresProvider.Instance.CreateSerializer().Fragment(node);

    private static string Sqlite(Node node) => SqliteProvider.Instance.CreateSerializer().Fragment(node);

    private static CustomFieldRead Read(CustomFieldKind kind, string field = "n") => new(new ColumnRef("d"), field, kind);

    public static TheoryData<CustomFieldKind, string, string> Reads() => new()
    {
        {
            CustomFieldKind.Text,
            "(CASE WHEN jsonb_typeof((\"d\" -> 'n')) = 'string' THEN (\"d\" ->> 'n') END COLLATE \"C\")",
            "orm_json_field(\"d\", 'n', 'text')"
        },
        {
            CustomFieldKind.Number,
            "(CASE WHEN jsonb_typeof((\"d\" -> 'n')) = 'number' THEN (\"d\" -> 'n')::numeric END)",
            "orm_json_field(\"d\", 'n', 'number')"
        },
        {
            CustomFieldKind.Boolean,
            "(CASE WHEN jsonb_typeof((\"d\" -> 'n')) = 'boolean' THEN (\"d\" -> 'n')::boolean END)",
            "orm_json_field(\"d\", 'n', 'boolean')"
        },
        {
            CustomFieldKind.Present,
            "(CASE WHEN jsonb_typeof((\"d\" -> 'n')) <> 'null' THEN true END)",
            "orm_json_field(\"d\", 'n', 'present')"
        },
        {
            CustomFieldKind.Instant,
            "(CASE WHEN jsonb_typeof((\"d\" -> 'n')) = 'string' THEN CASE WHEN (\"d\" ->> 'n') ~ '" + InstantPattern
            + "' THEN CASE WHEN pg_input_is_valid((\"d\" ->> 'n'), 'timestamptz') THEN (\"d\" ->> 'n')::timestamptz END END END)",
            "orm_json_field(\"d\", 'n', 'instant')"
        },
    };

    [Theory(DisplayName = "ORML-311 AC4 AC6 each read kind renders exactly its text on PostgreSQL and on SQLite, the field a quoted literal")]
    [MemberData(nameof(Reads))]
    public void A_read_renders_exactly(CustomFieldKind kind, string postgres, string sqlite)
    {
        var node = Read(kind);

        Assert.Equal(postgres, Postgres(node));
        Assert.Equal(sqlite, Sqlite(node));
    }

    public static TheoryData<CustomFieldKind, string, string> Operands() => new()
    {
        { CustomFieldKind.Text, "@p0", "@p0" },
        { CustomFieldKind.Number, "@p0::numeric", "orm_json_number(@p0)" },
        { CustomFieldKind.Boolean, "@p0::boolean", "orm_json_boolean(@p0)" },
        { CustomFieldKind.Instant, "@p0::timestamptz", "orm_json_instant(@p0)" },
    };

    [Theory(DisplayName = "ORML-311 AC6 each operand kind renders exactly its text: the value is a parameter converted to the domain of the read")]
    [MemberData(nameof(Operands))]
    public void An_operand_renders_exactly(CustomFieldKind kind, string postgres, string sqlite)
    {
        var node = new CustomFieldOperand(new Param(0, "x"), kind);

        Assert.Equal(postgres, Postgres(node));
        Assert.Equal(sqlite, Sqlite(node));
    }

    [Fact(DisplayName = "ORML-311 AC4 a read of the kind Present has no operand, and an undefined kind is refused by name on both serializers")]
    public void An_undefined_kind_is_refused_by_name()
    {
        foreach (var render in new Func<Node, string>[] { Postgres, Sqlite })
        {
            Assert.Contains("CustomFieldKind.Present", Assert.Throws<NotSupportedException>(
                () => render(new CustomFieldOperand(new Param(0, "x"), CustomFieldKind.Present))).Message, StringComparison.Ordinal);
            Assert.Contains("CustomFieldKind.99", Assert.Throws<NotSupportedException>(
                () => render(new CustomFieldOperand(new Param(0, "x"), (CustomFieldKind)99))).Message, StringComparison.Ordinal);
            Assert.Contains("CustomFieldKind.99", Assert.Throws<NotSupportedException>(
                () => render(Read((CustomFieldKind)99))).Message, StringComparison.Ordinal);
        }
    }

    public static TheoryData<string> BadNames() => new()
    {
        { "" }, { "1a" }, { "a-b" }, { "a b" }, { "café" }, { new string('a', 64) }, { "x'; DROP TABLE t; --" },
        { "x\"" }, { "x\\" }, { "x$$" }, { "a\nb" }, { "a\0b" },
    };

    [Theory(DisplayName = "ORML-311 AC4 AC6 no instance carries a name outside the grammar: the constructor and a with-expression refuse it")]
    [MemberData(nameof(BadNames))]
    public void A_name_outside_the_grammar_cannot_be_held(string name)
    {
        var error = Assert.Throws<ArgumentException>(() => new CustomFieldRead(new ColumnRef("d"), name, CustomFieldKind.Text));
        var assigned = Assert.Throws<ArgumentException>(() => Read(CustomFieldKind.Text) with { Field = name });

        Assert.Contains("[A-Za-z_][A-Za-z0-9_]{0,62}", error.Message, StringComparison.Ordinal);
        Assert.Contains("[A-Za-z_][A-Za-z0-9_]{0,62}", assigned.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-311 AC4 a null name or a null document is refused by name")]
    public void A_null_name_or_document_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new CustomFieldRead(new ColumnRef("d"), null!, CustomFieldKind.Text));
        Assert.Throws<ArgumentNullException>(() => new CustomFieldRead(null!, "n", CustomFieldKind.Text));
    }

    [Fact(DisplayName = "ORML-311 AC6 every name the grammar allows is one quoted literal that cannot close itself, upper case and 63 characters included")]
    public void Every_legal_name_is_one_literal()
    {
        foreach (var name in new[] { "a", "_", "Colour", "UPPER_9", "_9", "A" + new string('z', 62) })
        {
            Assert.Contains("'" + name + "'", Postgres(Read(CustomFieldKind.Number, name)), StringComparison.Ordinal);
            Assert.Equal("orm_json_field(\"d\", '" + name + "', 'number')", Sqlite(Read(CustomFieldKind.Number, name)));
        }
    }

    [Fact(DisplayName = "ORML-311 the nodes are values and nodes: equality, children, the JSON capability, the visitor arm and the name")]
    public void The_nodes_behave_as_nodes()
    {
        var read = Read(CustomFieldKind.Text);
        var operand = new CustomFieldOperand(new Param(0, "x"), CustomFieldKind.Number);

        Assert.Equal(Read(CustomFieldKind.Text), read);
        Assert.NotEqual(Read(CustomFieldKind.Number), read);
        Assert.NotEqual(Read(CustomFieldKind.Text, "m"), read);
        Assert.Equal(Read(CustomFieldKind.Text).GetHashCode(), read.GetHashCode());
        Assert.Equal<Node>([new ColumnRef("d")], read.Children().ToList());
        Assert.Equal<Node>([new Param(0, "x")], operand.Children().ToList());
        Assert.Equal([Capability.JsonDocument], read.Requires());
        Assert.Equal([Capability.JsonDocument], operand.Requires());
        Assert.Equal("CustomFieldRead", read.Name);
        Assert.Equal("CustomFieldOperand", operand.Name);
        Assert.Contains("Field = n", read.ToString(), StringComparison.Ordinal);
        Assert.Equal(new CustomFieldOperand(new Param(0, "x"), CustomFieldKind.Number), operand);
    }

    [Fact(DisplayName = "ORML-311 the only string member of the new nodes is the grammar-checked field, so no other text can reach a statement through them")]
    public void The_field_is_the_one_text_member()
    {
        string[] Strings(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.DeclaringType != typeof(Node) && (p.PropertyType == typeof(string) || p.PropertyType == typeof(char)))
            .Select(p => p.Name).ToArray();

        Assert.Equal(["Field"], Strings(typeof(CustomFieldRead)));
        Assert.Empty(Strings(typeof(CustomFieldOperand)));
    }
}
