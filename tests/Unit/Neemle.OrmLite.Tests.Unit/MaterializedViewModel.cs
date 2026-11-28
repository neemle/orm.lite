using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit;

public sealed class UnitSource
{
    public string Id { get; set; } = "";

    public string Label { get; set; } = "";
}

public sealed class UnitSnapshot
{
    public string Id { get; set; } = "";

    public string Label { get; set; } = "";
}

public sealed class UnitPlainSnapshot
{
    public string Id { get; set; } = "";

    public string Label { get; set; } = "";
}

// Registers the three descriptors once: a table, a materialized view and an ordinary view, written by hand the way the
// generator writes them.
internal static class MaterializedViewModel
{
    private static readonly Lazy<bool> Registered = new(Register);

    internal static void Ensure() => _ = Registered.Value;

    internal static EntityDescriptor Describe<T>(string table, bool managed) =>
        EntityDescriptor.Of(typeof(T).FullName!, table, managed)
            .Property("Id", "id", ColumnType.Text, false, true)
            .Property("Label", "label", ColumnType.Text, false, false);

    private static bool Register()
    {
        OrmMeta.Register<UnitSource>(Describe<UnitSource>("unit_source", true));
        OrmMeta.Register<UnitSnapshot>(Describe<UnitSnapshot>("unit_snapshot", false).MaterializedView());
        OrmMeta.Register<UnitPlainSnapshot>(Describe<UnitPlainSnapshot>("unit_plain_snapshot", false).View());
        return true;
    }

    internal static ViewDefinition Snapshot(ISqlProvider provider) =>
        new MigrationBuilder(provider).From<UnitSource>().AsView<UnitSnapshot>(c => c
            .Column(v => v.Id, s => s.Id)
            .Column(v => v.Label, s => s.Label));

    internal static ViewDefinition Plain(ISqlProvider provider) =>
        new MigrationBuilder(provider).From<UnitSource>().AsView<UnitPlainSnapshot>(c => c
            .Column(v => v.Id, s => s.Id)
            .Column(v => v.Label, s => s.Label));
}
