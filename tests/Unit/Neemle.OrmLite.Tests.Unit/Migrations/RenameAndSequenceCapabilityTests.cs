using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, the Sequence capability (CX3): the enum is append-only and Sequence follows MaterializedView; PostgreSQL serves it
// natively and SQLite not at all; both manifests and the capability matrix say so; the two nodes ask for it and the
// rename asks for nothing.
public sealed class RenameAndSequenceCapabilityTests
{
    private static string[] Manifest(string folder, string provider) =>
        File.ReadAllLines(Path.Combine(Repository.Root, "src", folder, "assets", "ormlite.capabilities." + provider + ".txt"));

    [Fact(DisplayName = "Sequence is appended right after MaterializedView: no earlier member moved, and nothing was inserted before it")]
    public void Sequence_follows_MaterializedView()
    {
        var all = Enum.GetValues<Capability>();

        Assert.Equal(29, (int)Capability.MaterializedView);
        Assert.Equal(30, (int)Capability.Sequence);
        Assert.Equal(Capability.MaterializedView, all[29]);
        Assert.Equal(Capability.Sequence, all[30]);
    }

    [Fact(DisplayName = "PostgreSQL serves Sequence natively and SQLite does not serve it")]
    public void The_providers_declare_their_level()
    {
        Assert.Equal(Support.Native, PostgresProvider.Instance.Capabilities.Of(Capability.Sequence));
        Assert.Equal(Support.None, SqliteProvider.Instance.Capabilities.Of(Capability.Sequence));
    }

    [Fact(DisplayName = "both shipped manifests equal what the provider declares, line for line, Sequence included")]
    public void The_manifests_equal_the_providers()
    {
        Assert.Equal(SqliteProvider.Instance.Capabilities.Manifest(), Manifest("Sqlite", "sqlite"));
        Assert.Equal(PostgresProvider.Instance.Capabilities.Manifest(), Manifest("Postgres", "postgres"));
        var sqlite = Manifest("Sqlite", "sqlite");
        Assert.Equal("Sequence=None", sqlite[Array.IndexOf(sqlite, "MaterializedView=None") + 1]);
        var postgres = Manifest("Postgres", "postgres");
        Assert.Equal("Sequence=Native", postgres[Array.IndexOf(postgres, "MaterializedView=Native") + 1]);
        Assert.StartsWith(CapabilitySet.MaxIdentifierBytesKey + "=", postgres[^1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the capability matrix of the provider guide has the Sequence row and the identifier kinds name a sequence")]
    public void The_guide_states_it()
    {
        var guide = File.ReadAllText(Path.Combine(Repository.Root, "docs", "providers.md"));

        Assert.Contains(
            "| `Sequence` | `MigrationBuilder.CreateSequence` and `DropSequence` (migrations) | Native | None, refused by name |",
            guide, StringComparison.Ordinal);
        Assert.Contains("sequence", guide[guide.IndexOf("### Identifier length", StringComparison.Ordinal)..guide.IndexOf("### Capability matrix", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "CreateSequence and DropSequence ask for Sequence, RenameTable for nothing")]
    public void The_nodes_ask_for_the_capability()
    {
        Assert.Equal([Capability.Sequence], new CreateSequence("s").Requires());
        Assert.Equal([Capability.Sequence], new DropSequence("s").Requires());
        Assert.Empty(new RenameTable("a", "b").Requires());
        Assert.Equal([Capability.Sequence], StatementCompiler.RequiredBy(new CreateSequence("s")));
    }
}
