namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-119: a composite key of two parts, declared out of column order on purpose.
[Table("it_lines")]
public sealed class Line
{
    [Key(Order = 2)] public string Code { get; set; } = "";

    [Key(Order = 1)] public Guid OrderId { get; set; }

    public int Qty { get; set; }
}

// ORML-120: a long key the database produces.
[Table("it_tickets")]
public sealed class Ticket
{
    [Key, DatabaseGenerated] public long Id { get; set; }

    public string Title { get; set; } = "";
}

// ORML-120: an int key the database produces.
[Table("it_seats")]
public sealed class Seat
{
    [Key, DatabaseGenerated] public int Id { get; set; }

    public string Row { get; set; } = "";
}

// ORML-121: a row version.
[Table("it_docs")]
public sealed class Doc
{
    [Key] public Guid Id { get; set; }

    [Version] public long Version { get; set; }

    public string Title { get; set; } = "";
}

// ORML-121: a row version on a soft-delete entity (the delete is an update that advances the version).
[Table("it_soft_docs")]
[SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
public sealed class SoftDoc
{
    [Key] public Guid Id { get; set; }

    [Version] public long Version { get; set; }

    public string Title { get; set; } = "";

    public DateTime? DeletedAt { get; set; }
}

// ORML-119: a composite entity next to an ordinary foreign key pair in the same baseline.
[Table("it_parents")]
public sealed class Parent
{
    [Key] public Guid Id { get; set; }
}

[Table("it_children")]
public sealed class Child
{
    [Key] public Guid Id { get; set; }

    public Guid ParentId { get; set; }

    [Reference(nameof(ParentId))]
    [Neemle.OrmLite.ForeignKey("fk_it_child_parent", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)]
    public Parent? Parent { get; set; }
}

// ORML-120 + ORML-121: a database-generated key and a row version on one entity.
[Table("it_versioned_tickets")]
public sealed class VersionedTicket
{
    [Key, DatabaseGenerated] public long Id { get; set; }

    [Version] public long Version { get; set; }

    public string Title { get; set; } = "";
}

// ORML-119 + ORML-121: a composite key and a row version on one entity.
[Table("it_versioned_lines")]
public sealed class VersionedLine
{
    [Key(Order = 1)] public Guid OrderId { get; set; }

    [Key(Order = 2)] public string Code { get; set; } = "";

    [Version] public long Version { get; set; }

    public int Qty { get; set; }
}
