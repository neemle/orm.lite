using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Maintenance;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class CapabilityCensusTests
{
    private static string Committed(string name) => File.ReadAllText(Path.Combine(Repository.Root, "tests", name));

    private static IReadOnlyList<InventoryRow> Rows() => CapabilityInventory.Parse(Committed("capability-inventory.tsv"));

    private static IReadOnlyList<InventoryRow> Synthetic(string surface) => CapabilityInventory.Parse(
        CapabilityInventory.Header + "\nfeature.synthetic\tfeature\tsynthetic\tdocs/README.md#a\t1\t" + surface + "\t-\t-\n");

    [Fact(DisplayName = "every exported type of Runtime, Sql, Sqlite and Postgres matches a surface of the inventory")]
    public void Every_exported_type_has_a_row()
    {
        Type[] anchors = [typeof(Capability), typeof(SqlWriter), typeof(SqliteProvider), typeof(PostgresProvider)];
        var unmatched = CapabilityInventory.Unmatched(anchors.SelectMany(a => a.Assembly.GetExportedTypes()), Rows());
        Assert.True(unmatched.Count == 0, "exported types with no inventory row: " + string.Join(" ", unmatched));
    }

    [Fact(DisplayName = "every Capability value has exactly one provider row")]
    public void Every_capability_value_has_one_provider_row() =>
        Assert.Equal(
            Enum.GetNames<Capability>().Order(StringComparer.Ordinal),
            Rows().Where(row => row.Kind == "provider").Select(row => row.Name).Order(StringComparer.Ordinal));

    [Fact(DisplayName = "the gap list names exactly the rows that have no chapter and no exception")]
    public void The_gap_list_names_every_row_without_a_chapter() =>
        Assert.Equal(
            Rows().Where(row => row.Chapters == CapabilityInventory.None && row.Exception == CapabilityInventory.None)
                .Select(row => row.Id).Order(StringComparer.Ordinal),
            Committed("capability-gaps.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

    [Fact(DisplayName = "on a synthetic inventory a type that no row covers is refused")]
    public void An_uncovered_type_is_refused() =>
        Assert.Equal(
            ["Neemle.OrmLite.Postgres.PgAll", "Neemle.OrmLite.Support"],
            CapabilityInventory.Unmatched(
                [typeof(Capability), typeof(Query<>), typeof(Support), typeof(PgAll)],
                Synthetic("Neemle.OrmLite.Cap* Neemle.OrmLite.Query Neemle.OrmLite.P*")));

    [Fact(DisplayName = "a glob that takes a whole namespace covers nothing")]
    public void A_namespace_wildcard_is_refused() =>
        Assert.Equal(
            ["Neemle.OrmLite.Support"],
            CapabilityInventory.Unmatched([typeof(Support)], Synthetic("Neemle.OrmLite.*")));
}
