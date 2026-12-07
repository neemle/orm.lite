using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S4 on the Unit tier (no engine runs): a Number or Boolean JSON key and a custom field read a typed
// value with no text to collate. Collate, the call that completes the invalid combination, refuses it by its own
// argument, so the stack points at the cause (also on the descriptor path); ToNode keeps the same refusal for a
// term a with-expression built.
public sealed class IndexTermTypedReadRefusalTests
{
    private sealed class Item
    {
        public Guid Id { get; set; }

        public CustomFields Fields { get; set; } = new();
    }

    private static readonly EntityDescriptor Entity = EntityDescriptor.Of("Item", "s4_items", true)
        .Property("Id", "id", ColumnType.Uuid, false, true)
        .Property("Fields", "fields", ColumnType.Json, false, false)
        .JsonColumn("Fields", CustomFields.Writer);

    static IndexTermTypedReadRefusalTests() => OrmMeta.Register<Item>(Entity);

    public static TheoryData<JsonValueOrder, string> TypedOrders => new()
    {
        { JsonValueOrder.Number, "number" },
        { JsonValueOrder.Boolean, "boolean" },
    };

    [Theory(DisplayName = "S4 AC1 Collate on a Number or Boolean JSON key throws at the call and names the "
        + "collation, the key, the column and the order")]
    [MemberData(nameof(TypedOrders))]
    public void Collate_refuses_a_typed_json_key_at_the_call(JsonValueOrder order, string spelling)
    {
        var term = IndexTerm.JsonKeyOf("doc", "k", order);

        var error = Assert.Throws<ArgumentException>(() => term.Collate("C"));

        Assert.Equal("collation", error.ParamName);
        Assert.Contains("'k'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'doc'", error.Message, StringComparison.Ordinal);
        Assert.Contains("as a " + spelling, error.Message, StringComparison.Ordinal);
        Assert.Contains("lower or collate", error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "S4 AC2 the descriptor path throws at Collate, before the declaration, and no "
        + "frame of ToNode or the builder is on the stack")]
    [MemberData(nameof(TypedOrders))]
    public void Descriptor_path_stops_at_the_cause(JsonValueOrder order, string spelling)
    {
        var descriptor = EntityDescriptor.Of("Doc", "s4_docs", true);

        var error = Assert.Throws<ArgumentException>(() =>
            descriptor.Index("ix", false, false, IndexTerm.JsonKeyOf("doc", "k", order).Collate("C")));

        Assert.Contains(spelling, error.Message, StringComparison.Ordinal);
        Assert.Empty(descriptor.Indexes);
        Assert.DoesNotContain("ToNode", error.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateIndex", error.StackTrace, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "S4 AC2 a with-expression bypasses Collate, so ToNode refuses it by the member "
        + "set, not by Column")]
    [InlineData(JsonValueOrder.Number, true)]
    [InlineData(JsonValueOrder.Number, false)]
    [InlineData(JsonValueOrder.Boolean, true)]
    [InlineData(JsonValueOrder.Boolean, false)]
    public void ToNode_stays_the_backstop(JsonValueOrder order, bool lower)
    {
        var term = IndexTerm.JsonKeyOf("doc", "k", order);
        term = lower ? term with { Lower = true } : term with { Collation = "C" };

        var error = Assert.Throws<ArgumentException>(term.ToNode);

        Assert.Equal(lower ? "Lower" : "Collation", error.ParamName);
        Assert.Contains("'k'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'doc'", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S4 AC3 valid combinations are unchanged: a Text order collated or lowered, a "
        + "typed order alone, a cleared collation")]
    public void Valid_combinations_build()
    {
        var collated = IndexTerm.JsonKeyOf("doc", "k").Collate("C");
        var order = Assert.IsType<OrderTerm>(collated.ToNode());
        Assert.Equal("C", order.Collation);
        Assert.IsType<JsonKeyText>(order.Operand);
        Assert.IsType<Call>((IndexTerm.JsonKeyOf("doc", "k") with { Lower = true }).ToNode());
        Assert.IsType<Comparable>(IndexTerm.JsonKeyOf("doc", "k", JsonValueOrder.Number).ToNode());
        Assert.IsType<Comparable>(IndexTerm.JsonKeyOf("doc", "k", JsonValueOrder.Boolean).ToNode());
        Assert.Null(IndexTerm.JsonKeyOf("doc", "k", JsonValueOrder.Number).Collate(null!).Collation);
        Assert.Equal("C", IndexTerm.Asc("c").Collate("C").Collation);
    }

    [Fact(DisplayName = "S4 AC3 a Number term made by hand through the internal initializer is refused "
        + "by Collate the same way")]
    public void Collate_looks_at_the_order_of_the_term_it_is_called_on()
    {
        var typed = new IndexTerm("doc") { JsonKey = "k", JsonOrder = JsonValueOrder.Number };
        var plain = new IndexTerm("doc") { JsonKey = "k" };

        Assert.Throws<ArgumentException>(() => typed.Collate("C"));
        Assert.Throws<ArgumentException>(() => typed.Collate(""));
        Assert.Equal("C", plain.Collate("C").Collation);
    }

    [Fact(DisplayName = "S4 widened: Collate on a custom field term throws at the call and names the "
        + "collation and the field")]
    public void Collate_refuses_a_custom_field_at_the_call()
    {
        var term = IndexTerm.CustomFieldOf<string>(Entity, "f");

        var error = Assert.Throws<ArgumentException>(() => term.Collate("C"));

        Assert.Equal("collation", error.ParamName);
        Assert.Contains("'f'", error.Message, StringComparison.Ordinal);
        Assert.Contains("lower or collate", error.Message, StringComparison.Ordinal);
        Assert.Null(term.Collate(null!).Collation);
        Assert.Equal("collation", Assert.Throws<ArgumentException>(() => term.Collate("")).ParamName);
    }

    [Theory(DisplayName = "S4 widened: a with-expression on a custom field term is refused by ToNode by "
        + "the member set")]
    [InlineData(true)]
    [InlineData(false)]
    public void Custom_field_backstop(bool lower)
    {
        var term = IndexTerm.CustomFieldOf<string>(Entity, "f");
        term = lower ? term with { Lower = true } : term with { Collation = "C" };

        var error = Assert.Throws<ArgumentException>(term.ToNode);

        Assert.Equal(lower ? "Lower" : "Collation", error.ParamName);
        Assert.Contains("'f'", error.Message, StringComparison.Ordinal);
    }
}
