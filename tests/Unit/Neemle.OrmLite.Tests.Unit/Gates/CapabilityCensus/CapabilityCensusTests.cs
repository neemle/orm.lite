using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class CapabilityCensusTests
{
    private static string Committed(string name) => File.ReadAllText(Path.Combine(Repository.Root, "tests", name));

    private static IReadOnlyList<InventoryRow> Rows() =>
        CapabilityInventory.Parse(Committed("capability-inventory.tsv"));

    private static IReadOnlyList<InventoryRow> Synthetic(string surface) => CapabilityInventory.Parse(
        CapabilityInventory.Header + "\nfeature.synthetic\tfeature\tsynthetic\tdocs/README.md#a\t1\t"
        + surface + "\t-\t-\n");

    [Fact(DisplayName = "every exported type of Runtime, Sql, Sqlite and Postgres matches a surface of the inventory")]
    public void Every_exported_type_has_a_row()
    {
        Type[] anchors = [typeof(Capability), typeof(SqlWriter), typeof(SqliteProvider), typeof(PostgresProvider)];
        var names = anchors.SelectMany(anchor => anchor.Assembly.GetExportedTypes()).Select(CapabilityInventory.Name);
        var unmatched = CapabilityInventory.Unmatched(names, Rows());
        Assert.True(unmatched.Count == 0, "exported types with no inventory row: " + string.Join(" ", unmatched));
    }

    [Fact(DisplayName = "a type with a new name in any of the four assemblies is refused by the committed inventory")]
    public void A_new_name_is_not_covered()
    {
        string[] names =
        [
            "Neemle.OrmLite.Brandnew", "Neemle.OrmLite.Nodes.Brandnew", "Neemle.OrmLite.Postgres.Brandnew",
            "Neemle.OrmLite.Sql.Brandnew", "Neemle.OrmLite.Sqlite.Brandnew",
        ];
        Assert.Equal(names, CapabilityInventory.Unmatched(names, Rows()));
    }

    [Fact(DisplayName = "every Capability value has exactly one provider row with the levels of the two manifests")]
    public void Every_capability_value_has_one_provider_row()
    {
        var sqlite = Levels("Sqlite", "sqlite");
        var postgres = Levels("Postgres", "postgres");
        Assert.Equal(
            Enum.GetNames<Capability>().Select(name => $"{name} sqlite={sqlite[name]} postgres={postgres[name]}")
                .Order(StringComparer.Ordinal),
            Rows().Where(row => row.Kind == "provider").Select(row => row.Name + " " + row.Evidence)
                .Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the gap list names exactly the rows that have no chapter and no exception")]
    public void The_gap_list_names_every_row_without_a_chapter() =>
        Assert.Equal(
            Rows().Where(row => row.Chapters == CapabilityInventory.None && row.Exception == CapabilityInventory.None)
                .Select(row => row.Id).Order(StringComparer.Ordinal),
            File.ReadAllLines(Path.Combine(Repository.Root, "tests", "capability-gaps.txt"))
                .Where(line => line.Length > 0).Order(StringComparer.Ordinal));

    [Fact(DisplayName = "on a synthetic inventory a type that no row covers is refused")]
    public void An_uncovered_type_is_refused()
    {
        Type[] types = [typeof(Capability), typeof(Query<>), typeof(Support), typeof(PgAll)];
        Assert.Equal(
            ["Neemle.OrmLite.Postgres.PgAll", "Neemle.OrmLite.Support"],
            CapabilityInventory.Unmatched(
                types.Select(CapabilityInventory.Name),
                Synthetic("Neemle.OrmLite.Cap* Neemle.OrmLite.Query Neemle.OrmLite.P*")));
    }

    [Fact(DisplayName = "a glob that takes a whole namespace covers nothing")]
    public void A_namespace_wildcard_is_refused() =>
        Assert.Equal(
            ["Neemle.OrmLite.Support"],
            CapabilityInventory.Unmatched(["Neemle.OrmLite.Support"], Synthetic("Neemle.OrmLite.*")));

    [Theory(DisplayName = "a surface with a wildcard anywhere but once at the end of a name is refused at parse")]
    [InlineData("Neemle.OrmLite.**")]
    [InlineData("Neemle.OrmLite.*Support")]
    [InlineData("Neemle.OrmLite.Sup*rt")]
    [InlineData("Neemle.*.Support")]
    public void A_malformed_surface_is_refused(string surface) =>
        Assert.Throws<FormatException>(() => { _ = Synthetic(surface); });

    [Fact(DisplayName = "a surface without an arity covers no type of a name that has two arities")]
    public void A_name_with_two_arities_is_spelled_out()
    {
        var names = new[] { typeof(GraphPath<>), typeof(GraphPath<,>) }.Select(CapabilityInventory.Name).ToArray();
        Assert.Equal(names, CapabilityInventory.Unmatched(names, Synthetic("Neemle.OrmLite.GraphPath")));
        Assert.Empty(CapabilityInventory.Unmatched(
            names, Synthetic("Neemle.OrmLite.GraphPath`1 Neemle.OrmLite.GraphPath`2")));
    }

    [Fact(DisplayName = "the feature rows that no exported type proves stay in the inventory")]
    public void The_feature_rows_without_a_surface_are_required()
    {
        string[] required = ["feature.pool-options", "feature.connection-urls", "feature.replica-reads"];
        Assert.Empty(required.Except(Rows().Where(row => row.Kind == "feature").Select(row => row.Id)));
    }

    private static Dictionary<string, string> Levels(string folder, string provider) =>
        File.ReadAllLines(
                Path.Combine(Repository.Root, "src", folder, "assets", $"ormlite.capabilities.{provider}.txt"))
            .Select(line => line.Split('=')).ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
}
