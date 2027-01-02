namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class DescriptorTextTests
{
    [Fact(DisplayName = "the history token puts a boundary after a lower case letter or a digit only")]
    public void The_soft_delete_token_splits_a_type_name()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("entries")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class Log2Entry { public System.Guid Id { get; set; } public System.DateTime? DeletedAt { get; set; } }
            [Table("lines")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class Order_Line { public System.Guid Id { get; set; } public System.DateTime? DeletedAt { get; set; } }
            [Table("items")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class OrderItem { public System.Guid Id { get; set; } public System.DateTime? DeletedAt { get; set; } }
            [Table("marks")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class 表Data { public System.Guid Id { get; set; } public System.DateTime? DeletedAt { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(
            [
                Slice.Call("Log2EntryOrm", "SoftDelete(\"DeletedAt\", \"deleted_at\", \"log2_entry\")"),
                Slice.Call("Order_LineOrm", "SoftDelete(\"DeletedAt\", \"deleted_at\", \"order_line\")"),
                Slice.Call("OrderItemOrm", "SoftDelete(\"DeletedAt\", \"deleted_at\", \"order_item\")"),
                Slice.Call("表DataOrm", "SoftDelete(\"DeletedAt\", \"deleted_at\", \"表data\")"),
            ],
            run.Calls("SoftDelete"));
    }

    [Fact(DisplayName = "an index filter keeps a flag, a number and a text as the values that were written")]
    public void The_filter_keeps_the_kind_of_each_value()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("jobs")]
            [Index("Name", Where = "Active = true and Done = false and Tries > 5 and Name = 'it''s'")]
            public class Job
            {
                public System.Guid Id { get; set; }
                public string Name { get; set; } = "";
                public bool Active { get; set; }
                public bool Done { get; set; }
                public int Tries { get; set; }
            }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.InOrder(
            [
                Slice.Call("JobOrm", "Filter("
                    + "IndexCondition.Of(\"active\", IndexFilterOp.Equal, true), "
                    + "IndexCondition.Of(\"done\", IndexFilterOp.Equal, false), "
                    + "IndexCondition.Of(\"tries\", IndexFilterOp.Greater, 5L), "
                    + "IndexCondition.Of(\"name\", IndexFilterOp.Equal, \"it's\"))"),
            ],
            run.Calls("Filter"));
    }
}
