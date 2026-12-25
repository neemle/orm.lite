using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

public sealed class GraphSaveTokenNameTests
{
    private const string Target = "[Table(\"targets\")] public class Target { public Guid Id { get; set; } "
        + "public Guid OwnerId { get; set; } } ";

    [Theory(DisplayName = "a consumer name equal to the token container gives the container the suffixed name")]
    [InlineData("public string __GraphSaveTokens { get; set; } = \"\";")]
    [InlineData("[Reference(\"OwnerId\")] public System.Collections.Generic.List<Target> __GraphSaveTokens "
        + "{ get; set; } = new();")]
    [InlineData("public Guid TargetId { get; set; } [Reference(\"TargetId\")] public Target? __GraphSaveTokens "
        + "{ get; set; }")]
    [InlineData("public Guid? TargetId { get; set; } [Reference(\"TargetId\")] public Target? __GraphSaveTokens "
        + "{ get; set; }")]
    public void The_container_is_suffixed(string member)
    {
        var run = MappingGenerator.Run(Target + "[Table(\"owners\")] public class Owner { public Guid Id { get; set; } "
            + member + " }");

        Assert.Empty(run.Diagnostics);
        Assert.Contains("class __GraphSaveTokens_", run.Generated);
        Assert.Equal(1, Regex.Count(run.Generated, @"class __GraphSaveTokens\b"));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact(DisplayName = "a namespace equal to the token container gives the container the suffixed name")]
    public void The_container_is_suffixed_under_a_colliding_namespace()
    {
        var run = MappingGenerator.WithGlobal("",
            "namespace __GraphSaveTokens { [Neemle.OrmLite.Table(\"rows\")] public class Row "
            + "{ public System.Guid Id { get; set; } } }");

        Assert.Empty(run.Diagnostics);
        Assert.Contains("class __GraphSaveTokens_", run.Generated);
        Assert.Equal(0, Regex.Count(run.Generated, @"class __GraphSaveTokens\b"));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }
}
