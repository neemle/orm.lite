namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-310: entities with the hidden JSON column of custom fields, on a table, on a soft-delete table (the row history
// reads the column like any JSON column) and on a single-table root whose variants read and write it.
[Table("it_custom_docs")]
public sealed class CustomDoc
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public CustomFields Fields { get; set; } = new();
}

[Table("it_custom_soft")]
[SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
public sealed class CustomSoft
{
    [Key] public Guid Id { get; set; }

    [Column("extra")] public CustomFields Fields { get; set; } = new();

    public DateTime? DeletedAt { get; set; }
}

[SingleTable("it_custom_boards", "kind")]
public abstract class CustomBoard
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public CustomFields Fields { get; set; } = new();
}

[Variant("kanban")]
public sealed class CustomKanban : CustomBoard
{
    public int Lanes { get; set; }
}

[Variant("list")]
public sealed class CustomChecklist : CustomBoard
{
    public int Items { get; set; }
}
