using Neemle.OrmLite.Postgres;
using Neemle.OrmLite;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.MigrationDown;

public sealed class MigrationDownGenerationTests
{
    private static readonly string Source =
        MigrationClass("WithDown", "0001_with_down", "Reversible", DownOverride("SELECT 'down'"))
        + MigrationClass("WithoutDown", "0002_without_down", "Reversible")
        + MigrationClass("Irrev", "0003_irreversible", "Irreversible")
        + "public abstract class DownBase : Migration { " + DownOverride("SELECT 'inherited down'") + " }\n"
        + MigrationClass("InheritedDown", "0004_inherited_down", "Reversible", baseType: "DownBase")
        + MigrationClass("OverloadIsNotDown", "0005_overload_is_not_down", "Reversible",
            "public void Down(MigrationBuilder b, int other) => b.Raw(\"postgres\", \"SELECT 'overload'\");");

    private static readonly string[] Declared =
        ["0001_with_down", "0002_without_down", "0003_irreversible", "0004_inherited_down", "0005_overload_is_not_down"];

    private static IReadOnlyList<MigrationContribution> Contributions() => GeneratedContributions(Run(Source).Output, unlisted: true);

    private static MigrationContribution Of(IReadOnlyList<MigrationContribution> all, string version) =>
        Assert.Single(all, c => c.Version == version);

    private static IReadOnlyList<string> Statements(Action<MigrationBuilder>? action)
    {
        var b = new MigrationBuilder(PostgresProvider.Instance);
        Assert.NotNull(action);
        action!(b);
        return b.Render(PostgresProvider.Instance);
    }

    [Fact(DisplayName = "a class that overrides Down reaches its Contribution with a Down that runs the Down body, not the Up body")]
    public void An_override_is_emitted_as_the_contribution_down()
    {
        var entry = Of(Contributions(), "0001_with_down");

        Assert.Equal(["SELECT 'down'"], Statements(entry.Down));
        Assert.Equal(["SELECT 'up'"], entry.Render(PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a class that does not override Down, an unrelated Down overload, and every generated entry carry a null Down")]
    public void No_override_is_a_null_down()
    {
        var all = Contributions();

        Assert.Null(Of(all, "0002_without_down").Down);
        Assert.Null(Of(all, "0003_irreversible").Down);
        Assert.Null(Of(all, "0005_overload_is_not_down").Down);
        Assert.All(all.Where(c => !Declared.Contains(c.Version)), c => Assert.Null(c.Down));
    }

    [Fact(DisplayName = "an override inherited from an intermediate base class counts as overriding Down")]
    public void An_inherited_override_is_emitted()
    {
        Assert.Equal(["SELECT 'inherited down'"], Statements(Of(Contributions(), "0004_inherited_down").Down));
    }

    [Fact(DisplayName = "the generated source holds no runner, and the core runner calls Down only to revert a version it is asked to revert")]
    public void The_runner_calls_down_only_to_revert()
    {
        var generated = Run(Source).Generated;

        Assert.DoesNotContain("RunAsync", generated, StringComparison.Ordinal);
        var runner = File.ReadAllText(RuntimeSources.Of("MigrationRunner.cs"));
        var revert = runner.IndexOf("public static async Task RevertAsync(", StringComparison.Ordinal);
        var nodes = runner.IndexOf("private static IReadOnlyList<Node> NodesOf(", StringComparison.Ordinal);
        Assert.True(revert >= 0 && nodes > revert);
        Assert.Contains("Down", runner[revert..nodes], StringComparison.Ordinal);
        Assert.DoesNotContain("Down", runner.Remove(revert, nodes - revert), StringComparison.Ordinal);
    }
}
