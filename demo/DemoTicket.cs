using Neemle.OrmLite;

namespace OrmLiteDemo;

public enum TicketState
{
    Open,
    Closed,
}

[Table("demo_tickets", Managed = false)]
public sealed class DemoTicket
{
    [Key] public Guid Id { get; set; }

    public string Title { get; set; } = "";

    public TicketState State { get; set; }

    [CalculatedLower(nameof(Title))] public string LowerTitle { get; set; } = "";
}
