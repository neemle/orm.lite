namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>ORML-121 AC-121-01/02/04: the generated members of a versioned entity and the refused declarations.</summary>
public sealed class VersionGeneratorTests
{
    private static string Entity(string members) =>
        "[Table(\"docs\")] public class Doc { [Key] public Guid Id { get; set; } " + members + " public string Title { get; set; } = \"\"; }";

    [Fact(DisplayName = "AC-121-01/02 a [Version] long is declared, kept by insert and update, and matched by delete")]
    public void A_version_is_threaded_through_every_write()
    {
        var result = Generate.Run(Entity("[Version] public long Version { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = result.Flat();
        Assert.Contains(".RowVersion(\"Version\")", text);
        Assert.Contains("OrmExec.InsertEntityAsync(db, Descriptor, e, Values, null, (row, value) => row.Version = value);", text);
        Assert.Contains("await OrmExec.UpdateEntityAsync(db, Descriptor, e, Values, (row, value) => row.Version = value);", text);
        Assert.Contains("global::System.Guid key, long version) { return await OrmSubscribers.AfterDeleteAsync( await OrmSubscribers.BeforeDeleteAsync<global::Fixture.Doc>(db, OrmExec.Row(key)), OrmExec.Row(key), await OrmExec.DeleteEntityAsync(db, Descriptor, OrmExec.Row(key), version));", text);
        Assert.Contains("await OrmExec.DeleteEntityAsync(db, Descriptor, OrmExec.Row(key), version)", text);
    }

    [Fact(DisplayName = "AC-121-04 an unversioned model keeps the delete by key alone")]
    public void An_unversioned_model_is_unchanged()
    {
        var result = Generate.Run(Entity("public long Version { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain(".RowVersion(", result.Text);
        Assert.Contains("await OrmExec.DeleteAsync(db, Descriptor, key)", result.Flat());
        Assert.DoesNotContain("DeleteEntityAsync", result.Text);
    }

    [Theory(DisplayName = "AC-121-01 [Version] anywhere but on one non-nullable long that is not a key is ORMLITE042")]
    [InlineData("[Version] public int Version { get; set; }", "'Version' is not a non-nullable long")]
    [InlineData("[Version] public long? Version { get; set; }", "'Version' is not a non-nullable long")]
    [InlineData("[Version] public long A { get; set; } [Version] public long B { get; set; }", "it marks 2 properties")]
    [InlineData("[Version] public long Version { get; init; }", "'Version' is init-only")]
    [InlineData("[NotAColumn, Version] public long Version { get; set; }", "'Version' is not a mapped column")]
    public void Unsupported_declarations_are_generator_errors(string members, string reason)
    {
        var result = Generate.Run(Entity(members));

        var error = result.Single("ORMLITE042");
        Assert.Contains("'Doc'", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
        Assert.DoesNotContain(".RowVersion(", result.Text);
    }

    [Fact(DisplayName = "AC-121-01 [Version] on the key is ORMLITE042")]
    public void A_key_is_not_a_version()
    {
        var result = Generate.Run("[Table(\"docs\")] public class Doc { [Key, Version] public long Id { get; set; } public string Title { get; set; } = \"\"; }");

        Assert.Contains("'Id' is a key", result.Single("ORMLITE042").GetMessage());
    }

    [Fact(DisplayName = "AC-121-01 [Version] on a view is ORMLITE042")]
    public void A_view_is_not_written()
    {
        var result = Generate.Run("[View(\"dv\")] public class DocView { [Key] public Guid Id { get; set; } [Version] public long Version { get; set; } }");

        Assert.Contains("a view is not written", result.Single("ORMLITE042").GetMessage());
    }

    [Fact(DisplayName = "AC-121-01 a generated key and a version together: the insert fills both")]
    public void A_generated_key_and_a_version_together()
    {
        var result = Generate.Run("[Table(\"counters\")] public class Counter { [Key, DatabaseGenerated] public long Id { get; set; } [Version] public long Version { get; set; } public string Name { get; set; } = \"\"; }");

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("Values, (row, value) => row.Id = value, (row, value) => row.Version = value);", result.Flat());
    }
}
