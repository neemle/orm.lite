// What this file shows
//   A materialized view declared like any view, plus one property: [View(name, Materialized = true)]. The generator
//   writes TopScoreOrm (Query and Map, read-only) exactly as for an ordinary view; the migration creates it with
//   CREATE MATERIALIZED VIEW. Its rows are stored, so they change only when the program refreshes it.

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

// The stored result: the players with five points or more, as they were at the last refresh.
[View("demo_top_scores", Materialized = true)]
public sealed class TopScore
{
    public Guid Id { get; set; }

    public string Player { get; set; } = "";

    public int Points { get; set; }
}
