using Neemle.OrmLite.Nodes;
using Xunit;
using Neemle.OrmLite.Tests.ForeignKeys;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.Unit.ForeignKeys;

public sealed class ForeignKeyLinks
{
    private const string Source = ForeignKeySources.Links;

    private static GeneratedModel Model() =>
        ForeignKeySources.LinkModel(output => GeneratedModel.Of(output, unlisted: true));

    [Fact(DisplayName = "[UC-003] reversed link navigations normalize to one join with two independent constraints")]
    public void Inverse_link_intent_keeps_one_physical_owner()
    {
        var plan = Model().Schema.Baseline().Cast<CreateTable>().ToArray();
        Assert.Equal(["roles", "users", "user_roles"], plan.Select(t => t.Table));
        Assert.Equal(["fk_role", "fk_user"], plan.Last().Constraints!.Cast<ForeignKeyDef>().Select(k => k.Constraint));
    }

    [Theory(DisplayName = "[UC-003] unsupported generated link shapes refuse the entire baseline")]
    [InlineData("int", "ReferentialAction.Restrict", "UnsupportedLink")]
    [InlineData("Guid", "ReferentialAction.SetNull", "NonNullableSetNull")]
    public void Unsupported_link_has_explicit_diagnostic(string key, string action, string expected)
    {
        var source = Source.Replace("Guid Id", key + " Id")
            .Replace("ReferentialAction.Restrict", action);
        var (diagnostics, _, _) = Run(source);
        Assert.Contains(diagnostics, d => d.Id == "ORMLITE035" && d.GetMessage().Contains(expected));
    }
}
