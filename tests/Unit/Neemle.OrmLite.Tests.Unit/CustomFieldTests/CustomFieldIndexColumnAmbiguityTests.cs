using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-312 reviewer test: EntityDescriptor.CustomFieldsColumn (EntityDescriptor.cs:194-195) takes the first column
/// whose codec is CustomFields.Writer. Two such columns are refused by the generator (ORMLITE057) but not by the
/// descriptor, and the migration path described in docs/migrations.md builds a descriptor by hand: with two, the term
/// silently indexes one of them and every marker query keeps scanning.
/// </summary>
public sealed class CustomFieldIndexColumnAmbiguityTests
{
    [Fact(DisplayName = "ORML-312 an entity describing two custom fields columns is refused by name, not resolved to the first one")]
    public void Two_custom_fields_columns_are_refused()
    {
        var entity = EntityDescriptor.Of("Two", "unit_cfi_two", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Doc", "doc", ColumnType.Json, false, false)
            .Property("Bag", "bag_json", ColumnType.Json, false, false)
            .JsonColumn("Doc", CustomFields.Writer)
            .JsonColumn("Bag", CustomFields.Writer);

        var error = Assert.Throws<ArgumentException>(() => IndexTerm.CustomFieldOf<int>(entity, "f"));

        Assert.Equal("entity", error.ParamName);
        Assert.Contains("doc", error.Message, StringComparison.Ordinal);
        Assert.Contains("bag_json", error.Message, StringComparison.Ordinal);
    }
}
