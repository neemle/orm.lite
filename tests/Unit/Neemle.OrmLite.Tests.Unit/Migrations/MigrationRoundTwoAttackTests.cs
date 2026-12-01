// §803 FULL proposal (ORML-276, FULL, round 2); placed unchanged.
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class MigrationRoundTwoAttackTests
{
    // The positional null/default cases fail with CS0121 on HEAD.
    // The remaining cases are compatibility controls.
    [Theory]
    [InlineData("")]
    [InlineData(", null")]
    [InlineData(", default")]
    [InlineData(", down: null")]
    [InlineData(", down: default")]
    [InlineData(", (Action<MigrationBuilder>)null")]
    [InlineData(", b => { }")]
    [InlineData(", ExistingDown")]
    public void R1_Previously_valid_Of_calls_still_compile(string suffix)
    {
        var source = $$"""
            #nullable disable
            using System;
            using System.Collections.Generic;
            using Neemle.OrmLite;
            using Neemle.OrmLite.Nodes;

            public static class ExistingConsumer
            {
                public static MigrationContribution Make() =>
                    MigrationContribution.Of(
                        "0100_existing",
                        Reversibility.Irreversible,
                        Array.Empty<Node>(){{suffix}});

                public static void ExistingDown(MigrationBuilder builder)
                {
                }

                public static readonly Func<
                    string,
                    Reversibility,
                    IReadOnlyList<Node>,
                    Action<MigrationBuilder>,
                    MigrationContribution> Factory = MigrationContribution.Of;
            }
            """;

        var platform =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var references = platform
            .Concat(new[]
            {
                typeof(MigrationContribution).Assembly.Location,
                typeof(Node).Assembly.Location
            })
            .Distinct(StringComparer.Ordinal)
            .Select(path =>
                (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "ExistingConsumer_" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.True(
            errors.Length == 0,
            string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
    }

    [Fact]
    public async Task R2_Legacy_Nodes_filter_controls_executed_operations()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var provider = new SpyProvider(log, Support.Native);

        // This migration declares no timeout options.
        var contribution = MigrationContribution.For<DestructiveMigration>(
            "0100_filtered",
            Reversibility.Irreversible,
            overridesDown: false);

        var originalNodes = contribution.Nodes!;
        contribution = contribution with
        {
            Nodes = p => originalNodes(p)
                .Where(node => node is not DropTable)
                .ToArray()
        };

        await MigrationRunner.RunAsync(source, provider, [contribution]);

        Assert.DoesNotContain(
            log.Commands,
            command => command.Text.Contains(
                "DROP TABLE", StringComparison.OrdinalIgnoreCase));
    }

    public sealed class DestructiveMigration : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.DropTable("guarded");
    }

    [Fact]
    public async Task R4_Plan_operations_can_supply_a_derived_Down()
    {
        const string version = "0100_plan_only";
        var log = new UnitLog();
        log.Applied.Add(version);

        await using var source = new UnitSource(log);
        var provider = new SpyProvider(log, Support.Native);

        Node[] nodes =
        [
            new CreateTable(
                "plan_only",
                [
                    new ColumnDef(
                        "id", new TypeRef(ColumnType.Int32), false, true)
                ])
        ];

        var contribution = new MigrationContribution(
            version,
            Reversibility.Reversible,
            p => DdlCompiler.Render(nodes, p),
            null)
        {
            Plan = _ => (nodes, MigrationOptions.None)
        };

        await MigrationRunner.RevertAsync(source, provider, contribution);

        Assert.Contains(
            log.Commands,
            command =>
                command.Text.Contains("DROP TABLE", StringComparison.Ordinal) &&
                command.Text.Contains("plan_only", StringComparison.Ordinal));
    }
}
