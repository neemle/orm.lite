#nullable enable

namespace Neemle.OrmLite;

/// <summary>
/// How a custom field is read out of its stored JSON object for a comparison or an order (ORML-311): as the JSON kind it
/// must be, and as NULL when the stored value is another kind. It is the kind argument of the provider-realised nodes
/// <c>CustomFieldRead</c> and <c>CustomFieldOperand</c>; an application never names it, it picks the kind with the type
/// of <c>Db.CustomField&lt;T&gt;</c>.
/// </summary>
public enum CustomFieldKind
{
    /// <summary>A JSON string, compared as text in byte order (string, Guid and DateOnly fields).</summary>
    Text,

    /// <summary>A JSON number, compared by value (int, long, decimal and double fields).</summary>
    Number,

    /// <summary>A JSON boolean (bool fields).</summary>
    Boolean,

    /// <summary>A JSON string holding a moment with an offset, compared by the instant (DateTimeOffset fields).</summary>
    Instant,

    /// <summary>Whether the key is present and not JSON null: true or NULL, never read as a value (CustomFieldHas).</summary>
    Present,
}
