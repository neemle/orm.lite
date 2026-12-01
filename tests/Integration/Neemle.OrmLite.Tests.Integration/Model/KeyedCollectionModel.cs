namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-178: a collection navigation that names the inverse key of its element with [Reference].
[Table("it_kc_owners")]
public sealed class KeyedOwner
{
    [Key] public Guid Id { get; set; }

    [Reference(nameof(KeyedMember.OwnerKey))]
    public List<KeyedMember> Members { get; set; } = [];
}

[Table("it_kc_members")]
public sealed class KeyedMember
{
    [Key] public Guid Id { get; set; }

    public Guid OwnerKey { get; set; }

    public string Name { get; set; } = "";
}
