namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>ORML-119 AC-119-01/04/05: what the generator emits and refuses for composite keys.</summary>
public sealed class CompositeKeyGeneratorTests
{
    private const string Line = """
        [Table("lines")]
        public class Line
        {
            [Key(Order = 2)] public string Code { get; set; } = "";
            [Key(Order = 1)] public Guid OrderId { get; set; }
            public int Qty { get; set; }
        }
        """;

    private static string Entity(string keys, string extra = "public int Qty { get; set; }") =>
        "[Table(\"parts\")] public class Part { " + keys + " " + extra + " }";

    [Fact(DisplayName = "AC-119-01 a valid composite key gets get, update and delete that take every part in key order")]
    public void Composite_members_take_the_complete_key()
    {
        var result = Generate.Run(Line);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = result.Flat();
        Assert.Contains(".CompositeKey(\"OrderId\", \"Code\")", text);
        Assert.Contains("Task<global::Fixture.Line?> GetAsync( global::Neemle.OrmLite.OrmContext db, global::System.Guid orderId, string code)", text);
        Assert.Contains("OrmExec.GetByKeyAsync(db, Descriptor, OrmExec.Row(orderId, code), Map)", text);
        Assert.Contains("OrmExec.GetByKeyAsync(db, conn, Descriptor, OrmExec.Row(orderId, code), Map)", text);
        Assert.Contains("Task<int> UpdateAsync( global::Neemle.OrmLite.OrmContext db, global::Fixture.Line e) { return await OrmExec.UpdateEntityAsync(db, Descriptor, e, Values);", text);
        Assert.Contains("Task<int> DeleteAsync( global::Neemle.OrmLite.OrmContext db, global::System.Guid orderId, string code)", text);
        Assert.Contains("await OrmExec.DeleteEntityAsync(db, conn, Descriptor, OrmExec.Row(orderId, code))", text);
        Assert.Contains("return await OrmSubscribers.AfterDeleteAsync( await OrmSubscribers.BeforeDeleteAsync<global::Fixture.Line>(db, OrmExec.Row(orderId, code)), OrmExec.Row(orderId, code), await OrmExec.DeleteEntityAsync(db, Descriptor, OrmExec.Row(orderId, code)));", text);
    }

    [Theory(DisplayName = "AC-119-01 a part named like another parameter or a keyword gets the Key suffix")]
    [InlineData("Db", "dbKey")]
    [InlineData("Conn", "connKey")]
    [InlineData("Version", "versionKey")]
    [InlineData("Class", "classKey")]
    [InlineData("Region", "region")]
    public void Part_parameters_stay_clear_of_other_names(string part, string parameter)
    {
        var result = Generate.Run(Entity("[Key(Order = 1)] public Guid Id { get; set; } [Key(Order = 2)] public long " + part + " { get; set; }"));

        Assert.Empty(result.CompileErrors);
        Assert.Contains("OrmExec.Row(key, " + parameter + ")", result.Flat().Replace("Row(id, ", "Row(key, "));
    }

    [Fact(DisplayName = "AC-119-01 parts whose camel-case names would repeat get distinct parameters (codex 803 finding 3)")]
    public void Colliding_part_names_stay_distinct()
    {
        var result = Generate.Run(Entity("[Key(Order = 1)] public int Db { get; set; } [Key(Order = 2)] public int DbKey { get; set; }"));

        Assert.Empty(result.CompileErrors);
        Assert.Contains("OrmExec.Row(dbKey, dbKeyKey)", result.Flat());
    }

    [Theory(DisplayName = "AC-119-01 two to four parts of Guid, string, int or long are supported")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public long B { get; set; }")]
    [InlineData("[Key(Order = 3)] public int A { get; set; } [Key(Order = 1)] public long B { get; set; } [Key(Order = 2)] public string C { get; set; } = \"\"; [Key(Order = 4)] public Guid D { get; set; }")]
    public void Supported_shapes_generate_without_diagnostics(string keys)
    {
        var result = Generate.Run(Entity(keys));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("GetByKeyAsync", result.Text);
    }

    [Theory(DisplayName = "AC-119-04 an invalid composite declaration is ORMLITE040 naming the reason, and nothing keyed is generated")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public int B { get; set; } [Key(Order = 3)] public int C { get; set; } [Key(Order = 4)] public int D { get; set; } [Key(Order = 5)] public int E { get; set; }", "5 key parts")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key] public int B { get; set; }", "'B' has no [Key(Order = n)]")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } public Guid Id { get; set; }", "'Id' has no [Key(Order = n)]")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 1)] public int B { get; set; }", "the orders are 1, 1 and must be 1 to 2")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 3)] public int B { get; set; }", "the orders are 1, 3")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public int? B { get; set; }", "the part 'B' is nullable")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public DateTime B { get; set; }", "the part 'B' is not a Guid, string, int or long")]
    [InlineData("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public DayOfWeek B { get; set; }", "the part 'B' is not a Guid, string, int or long")]
    public void Invalid_declarations_are_generator_errors(string keys, string reason)
    {
        var result = Generate.Run(Entity(keys));

        var error = result.Single("ORMLITE040");
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'Part'", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
        Assert.DoesNotContain("ORMLITE022", result.Ids);
        Assert.DoesNotContain("GetByKeyAsync", result.Text);
        Assert.DoesNotContain(".CompositeKey(", result.Text);
    }

    [Fact(DisplayName = "AC-119-05 several keys without any Order keep ORMLITE022, which now names the composite form")]
    public void Unordered_keys_keep_the_old_refusal()
    {
        var result = Generate.Run(Entity("[Key] public int A { get; set; } [Key] public int B { get; set; }"));

        Assert.Contains("[Key(Order = n)]", result.Single("ORMLITE022").GetMessage());
        Assert.DoesNotContain("ORMLITE040", result.Ids);
    }

    [Fact(DisplayName = "AC-119-05 a single key with an Order is an ordinary single key")]
    public void A_single_ordered_key_is_a_single_key()
    {
        var result = Generate.Run(Entity("[Key(Order = 1)] public Guid Id { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.Contains("OrmExec.GetAsync(db, Descriptor, key, Map)", result.Flat());
        Assert.DoesNotContain(".CompositeKey(", result.Text);
    }

    [Fact(DisplayName = "AC-119-04 a single key with an Order above 1 is ORMLITE040: the other parts are missing")]
    public void A_single_key_numbered_above_one_is_refused()
    {
        var result = Generate.Run(Entity("[Key(Order = 2)] public Guid Id { get; set; }"));

        Assert.Contains("the other parts are missing", result.Single("ORMLITE040").GetMessage());
    }

    [Fact(DisplayName = "AC-119-04 a composite entity that lost a part keeps only the members that need no key")]
    public void A_lost_part_withholds_the_keyed_members()
    {
        var result = Generate.Run(Entity("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] internal int B { get; set; }"));

        Assert.DoesNotContain("ORMLITE040", result.Ids);
        Assert.DoesNotContain("GetByKeyAsync", result.Text);
        Assert.DoesNotContain("DeleteEntityAsync", result.Text);
        Assert.Contains("InsertEntityAsync", result.Text);
    }

    [Fact(DisplayName = "AC-119-01 a composite entity whose only other column is its version has no update")]
    public void Only_a_version_beside_the_key_means_no_update()
    {
        var result = Generate.Run(Entity("[Key(Order = 1)] public int A { get; set; } [Key(Order = 2)] public int B { get; set; }", "[Version] public long Version { get; set; }"));

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain("UpdateAsync", result.Text);
        Assert.Contains("OrmExec.Row(a, b), version)", result.Flat());
    }

    [Fact(DisplayName = "AC-119-04 a view with two keys is still not refused and not written")]
    public void A_view_with_ordered_keys_is_not_a_composite_table()
    {
        var result = Generate.Run("[View(\"pv\")] public class PairView { [Key(Order = 1)] public Guid L { get; set; } [Key(Order = 2)] public Guid R { get; set; } }");

        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain(".CompositeKey(", result.Text);
    }
}
