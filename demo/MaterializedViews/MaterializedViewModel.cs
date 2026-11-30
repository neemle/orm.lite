using Neemle.OrmLite;

namespace OrmLiteDemo;

// The base table: one score per player.
[Table("demo_scores")]
public sealed class Score
{
    [Key] public Guid Id { get; set; }

    public string Player { get; set; } = "";

    public int Points { get; set; }
}
