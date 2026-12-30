using Neemle.OrmLite;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;
using Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.History;

[Collection("GraphRegistry")]
[DropsFixtureMigrations]
public sealed class HistoryEmissionTests
{
    private const string Plain = "[Key] public Guid Id { get; set; } public string Name { get; set; } = \"\"; public DateTime? DeletedAt { get; set; }";

    private const string Scope = " public Guid ScopeId { get; set; }";

    private static string Entity(string type, string table, string attribute, string members) =>
        $"[Table(\"{table}\")] {attribute} public class {type} {{ {members} }}\n";

    [Fact(DisplayName = "TD3: a soft entity registers its key column, and a non-soft entity registers none")]
    public void The_key_column_is_registered_on_soft_entities_only()
    {
        var (_, _, soft) = Run(Entity("Doc", "docs", "[SoftDelete]", Plain + Scope));
        var (_, _, plain) = Run(Entity("Doc", "docs", "", Plain + Scope));

        Assert.Equal("id", GeneratedModel.Of(soft).Soft("Doc")!.KeyColumn);
        Assert.Null(GeneratedModel.Of(plain).Soft("Doc"));
    }
}
