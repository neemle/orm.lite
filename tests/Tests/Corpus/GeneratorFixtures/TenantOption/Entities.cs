using Neemle.OrmLite;

namespace TenantOption;

[Table("to_notes")]
[SoftDelete(History = RowHistoryMode.Off)]
public class Note
{
    [Key] public Guid Id { get; set; }
    public Guid ScopeId { get; set; }
    public Guid TenantId { get; set; }
    public string Title { get; set; } = "";
    public DateTime? DeletedAt { get; set; }
}

[Table("to_named")]
[SoftDelete(Tenant = nameof(TenantId), History = RowHistoryMode.Off)]
public class Named
{
    [Key] public Guid Id { get; set; }
    public Guid ScopeId { get; set; }
    public Guid TenantId { get; set; }
    public DateTime? DeletedAt { get; set; }
}
