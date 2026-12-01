// Provenance (ORML-289, FULL, round 1): reviewer-authored, placed unchanged except this header, the Skip constant with its use.
// HELD (section 803.8) and allow-listed in tests/unit-allowlist.txt: a collated column term forges the identity of a JSON-key term; ORML-410 owes the fix or the decision.
namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round one, LIGHT item L2 on the Unit tier: IndexTerm.Identity feeds OrmSchema.IndexSetHash, which names the reconcile
// migration. Two different terms must never share an identity, so a JSON-key term cannot be forged by a collation.
public sealed class RoundOneJsonIdentityTests
{
    private const string Held = "HELD (section 803.8): ORML-410 owes the fix or the decision (ORML-289 FULL round 1).";

    [Fact(DisplayName = "a collated column term cannot forge the identity of a JSON-key term", Skip = Held)]
    public void A_collated_column_term_cannot_forge_the_identity_of_a_json_key_term()
    {
        var forged = IndexTerm.Asc("doc").Collate(":json:Text:1:k");
        var json = IndexTerm.JsonKeyOf("doc", "k");

        Assert.NotEqual(json.Identity, forged.Identity);
    }
}
