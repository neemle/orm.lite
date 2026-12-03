using Neemle.OrmLite;

namespace PackConsumer;

public sealed record ProbeLayout(string Theme, int Columns);

[AttributeUsage(AttributeTargets.Property)]
public sealed class OwnRootAttribute : Attribute { }

public sealed record ProbeOwn(int N);

public sealed class ProbeOwnHolder
{
    [OwnRoot] public ProbeOwn? Value { get; set; }
}

[Table("probe_boards")]
public sealed class ProbeBoard
{
    [Key] public Guid Id { get; set; }

    [JsonColumn] public ProbeLayout Layout { get; set; } = new("light", 1);

    [JsonColumn] public List<string>? Tags { get; set; }
}

// ORML-310: the hidden JSON column of custom fields builds in a consumer of the packed library, with the bag typed on
// Neemle.JsonLite's JsonLiteValue and no build property.
[Table("probe_customers")]
public sealed class ProbeCustomer
{
    [Key] public Guid Id { get; set; }

    public CustomFields Fields { get; set; } = new();
}

public static class ProbeCustomerUse
{
    public static int Use(ProbeCustomer customer)
    {
        customer.Fields.Set("count", 3).Set<IReadOnlyList<string>>("tags", ["a"]).Set("any", Neemle.JsonLite.JsonLiteValue.Parse("{\"x\":1}"));
        return customer.Fields.Get<int>("count") + customer.Fields.Get<IReadOnlyList<string>>("tags").Count;
    }
}
