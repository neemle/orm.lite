using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorIndexToTableName;

// ORML-341 slice 4: the names taken from the assembly name, and the default tenant option.
public sealed class CompilationInputTests
{
    [Theory]
    [InlineData(null, "App")]
    [InlineData("_-_", "App")]
    [InlineData("1st.shop-api", "_1stshopapi")]
    [InlineData("my.shop", "Myshop")]
    public void The_generated_classes_are_named_after_the_assembly(string? assembly, string token)
    {
        var compilation = IndexRun.Compilation(
            "namespace Fixture; public class Placeholder { }", assembly: assembly);

        var run = IndexRun.Generate(compilation);

        run.Reports();
        Assert.Equal(
            IndexRun.Flat(token + "Schema.Instance.Contributions()"),
            run.Field(token + "Migrations", "Contributions"));
        IndexRun.InOrder(
            [IndexRun.Flat("Register (\"" + token + "\", () => " + token + "Migrations.Contributions)")],
            run.Calls("Register").Select(IndexRun.Flat));
        Assert.True(run.Declares(token + "Schema"));
    }

    [Theory]
    [InlineData(null, "tenant_id")]
    [InlineData("  ", "tenant_id")]
    [InlineData(" ScopeId ", "scope_id")]
    public void A_soft_delete_entity_takes_the_default_tenant_of_the_option(string? option, string column)
    {
        var compilation = IndexRun.Compilation(IndexRun.Usings
            + "[SoftDelete] [Table(\"note\")] public class Note { public Guid Id { get; set; } "
            + "public Guid TenantId { get; set; } public Guid ScopeId { get; set; } "
            + "public DateTime? DeletedAt { get; set; } }");

        var run = IndexRun.Generate(compilation, options: new Properties(new()
        {
            ["build_property.OrmLiteRowHistory"] = "Off",
            ["build_property.OrmLiteDefaultTenant"] = option,
        }));

        run.Reports();
        IndexRun.InOrder(
            [IndexRun.Flat("Tenant (\"" + column + "\")")], run.Calls("Tenant").Select(IndexRun.Flat));
    }

    /// <summary>Build properties that may name a property and give no value for it.</summary>
    private sealed class Properties(Dictionary<string, string?> values) : AnalyzerConfigOptionsProvider
    {
        private sealed class Global(Dictionary<string, string?> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
                values.TryGetValue(key, out value!);
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(values);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }
}
