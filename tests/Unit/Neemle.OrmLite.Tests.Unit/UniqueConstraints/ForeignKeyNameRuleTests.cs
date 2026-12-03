// Origin (803 provenance): (ORML-286, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// The constraint names of one class are held to one rule: Unique and Check run ConstraintNames.Require; ForeignKey does not.
public sealed class ForeignKeyNameRuleTests
{
    [Fact(DisplayName = "a null, empty, blank, NUL-holding or surrogate-holding foreign key name is refused at the call, by parameter name")]
    public void A_bad_foreign_key_name_is_refused_at_the_call()
    {
        foreach (var name in new[] { null, "", "   ", "n\0", "n\ud800" })
        {
            var refusal = Assert.ThrowsAny<ArgumentException>(() =>
                new TableBuilder(PostgresProvider.Instance).ForeignKey(name!, "a", "p", "id"));
            Assert.Equal("name", refusal.ParamName);
        }
    }
}
