using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// §803 reviewer test (ORML-311, section 803 FULL, round 1, F3). ORML-311 AC4 and ADR D4: a marker in the column slot of
/// another Db marker (AnyOf, NullSafeEquals, EqualsIgnoreCase) is refused naming the marker, through the one shared helper.
/// </summary>
public sealed class CustomFieldMarkerArgumentTests
{
    private sealed class Arg
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = "";

        public CustomFields Fields { get; set; } = new();
    }

    static CustomFieldMarkerArgumentTests()
    {
        OrmMeta.Register<Arg>(EntityDescriptor.Of("Arg", "unit_cqa_args", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Fields", "fields", ColumnType.Json, false, false)
            .JsonColumn("Fields", CustomFields.Writer));
    }

    private static Query<Arg> Query(FakeDatabase? store = null) =>
        new(new OrmContext((store ?? new FakeDatabase()).Source(), PostgresProvider.Instance), _ => new Arg());

    [Fact(DisplayName = "ORML-311 a marker in another marker's column slot is refused naming the marker")]
    public void A_marker_in_another_marker_s_column_slot_is_named()
    {
        var store = new FakeDatabase();

        var anyOf = Assert.Throws<NotSupportedException>(() =>
            Query(store).Where(d => Db.AnyOf(Db.CustomField<int>(d.Fields, "age"), new[] { 1, 2 })).CompileSelect());
        var nullSafe = Assert.Throws<NotSupportedException>(() =>
            Query(store).Where(d => Db.NullSafeEquals(Db.CustomField<string>(d.Fields, "tier"), "x")).CompileSelect());
        var ignoreCase = Assert.Throws<NotSupportedException>(() =>
            Query(store).Where(d => Db.EqualsIgnoreCase(Db.CustomField<string>(d.Fields, "tier"), "x")).CompileSelect());

        foreach (var error in new[] { anyOf, nullSafe, ignoreCase })
            Assert.Contains("Db.CustomField", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.Executed);
    }
}
