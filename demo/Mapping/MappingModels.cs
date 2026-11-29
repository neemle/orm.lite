using Neemle.OrmLite;

namespace OrmLiteDemo;

// The models of chapter 17a (MappingChapter.cs): three ways to shape the mapping of a class to a table.

// An embedded value object: Address has no table of its own. [Embedded("ship")] flattens its scalar properties into
// columns ship_street and ship_city of demo_orders; a null Billing writes NULL into bill_street and bill_city and reads
// back as null (a Billing whose leaves are all NULL also reads back as null: the two are not told apart).
public sealed class Address
{
    public string Street { get; set; } = "";

    public string? City { get; set; }
}

[Table("demo_orders")]
public sealed class Order
{
    [Key] public Guid Id { get; set; }

    [Embedded("ship")] public Address Shipping { get; set; } = new();

    [Embedded("bill")] public Address? Billing { get; set; }
}

// A single-table family: every Alert is one row of demo_alerts; the kind column says which variant it is, and reading
// the root returns the concrete variant. Each variant's own columns are nullable in the shared table.
[SingleTable("demo_alerts", "kind")]
public abstract class Alert
{
    [Key] public Guid Id { get; set; }

    public string Text { get; set; } = "";
}

[Variant("mail")]
public sealed class MailAlert : Alert
{
    public string To { get; set; } = "";
}

[Variant("push")]
public sealed class PushAlert : Alert
{
    public int Badge { get; set; }
}

// An external mapping: Partner carries no ORM attribute (think of a class from a package you cannot edit). PartnerMap
// maps it from the outside, and the generator fills PartnerMap with the repository (forwarding to PartnerOrm, emitted
// exactly as for a [Table] class). Comment is not mapped.
public sealed class Partner
{
    public Guid Code { get; set; }

    public string Name { get; set; } = "";

    public string Comment { get; set; } = "";
}

[ExternalMapping(typeof(Partner), "demo_partners")]
[ExternalColumn(nameof(Partner.Code), "partner_code", Key = true)]
[ExternalColumn(nameof(Partner.Name), "partner_name")]
public static partial class PartnerMap
{
}
