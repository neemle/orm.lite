using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Nodes;

// Pins ConversionGuardInverse, which the legacy parity test relies on (section 0.17: an instrument is not built from
// what it verifies). Rows are written by hand: the block as the library writes it now, and as the frozen legacy
// transcripts hold it.
public sealed class ConversionGuardInverseTests
{
    private const string Lookup =
        "SELECT c.confdeltype::text INTO current_action FROM pg_constraint c WHERE c.contype = 'f' "
        + "AND c.conname = 'fk' AND c.conrelid = to_regclass('\"t\"');";

    private const string KeyRead =
        "FROM pg_constraint c WHERE c.contype = 'f' AND c.conname = 'fk' AND c.conrelid = to_regclass('\"t\"')";

    private const string Now =
        "DO $fk$ DECLARE current_action text; update_action text; plain boolean; BEGIN "
        + "PERFORM set_config('lock_timeout', '5s', true); " + Lookup
        + " IF current_action IS NOT NULL AND current_action <> 'c' THEN LOCK TABLE \"t\" IN ACCESS EXCLUSIVE MODE; "
        + "SELECT c.confupdtype::text, c.confmatchtype::text = 's' INTO update_action, plain " + KeyRead + "; "
        + "IF NOT plain THEN RAISE EXCEPTION 'a % b %', 'fk', 't'; END IF; "
        + "IF update_action = 'd' THEN RAISE EXCEPTION 'c % d %', 'fk', 't'; END IF; "
        + "IF update_action = 'c' THEN X; ELSE IF update_action = 'n' THEN Y; ELSE Z; END IF; END IF; END IF; END $fk$";

    private const string Legacy =
        "DO $fk$ DECLARE current_action text; BEGIN PERFORM set_config('lock_timeout', '5s', true); " + Lookup
        + " IF current_action IS NOT NULL AND current_action <> 'c' THEN "
        + "IF (SELECT c.confupdtype::text " + KeyRead + ") = 'c' THEN X; ELSE "
        + "IF (SELECT c.confupdtype::text " + KeyRead + ") = 'n' THEN Y; ELSE Z; END IF; END IF; END IF; END $fk$";

    [Fact(DisplayName = "the inverse of the guard prefix turns the block into the legacy block byte for byte")]
    public void The_block_becomes_the_legacy_block() =>
        Assert.Equal(Legacy, ConversionGuardInverse.Apply(Now));

    [Fact(DisplayName = "text around a block, and a statement with no block, stay as they are")]
    public void Other_text_is_untouched()
    {
        const string Drop = "ALTER TABLE \"t\" DROP COLUMN \"c\"";
        Assert.Equal(Drop, ConversionGuardInverse.Apply(Drop));
        Assert.Equal("a; " + Legacy + "; b", ConversionGuardInverse.Apply("a; " + Now + "; b"));
    }

    [Theory(DisplayName = "a block that lacks the lock, the read or a guard is refused, not passed through")]
    [InlineData("LOCK TABLE \"t\" IN ACCESS EXCLUSIVE MODE; ", "")]
    [InlineData("IF NOT plain THEN RAISE EXCEPTION 'a % b %', 'fk', 't'; END IF; ", "")]
    [InlineData("IF update_action = 'd' THEN RAISE EXCEPTION 'c % d %', 'fk', 't'; END IF; ", "")]
    [InlineData("INTO update_action, plain", "INTO update_action")]
    public void A_block_without_the_prefix_is_refused(string drop, string put)
    {
        var mutated = Now.Replace(drop, put, StringComparison.Ordinal);

        Assert.NotEqual(Now, mutated);
        Assert.Throws<InvalidOperationException>(() => ConversionGuardInverse.Apply(mutated));
    }

    [Fact(DisplayName = "a change to a branch or to the lock timeout survives the inverse, so the parity test sees it")]
    public void A_changed_branch_or_timeout_survives()
    {
        Assert.NotEqual(Legacy, ConversionGuardInverse.Apply(Now.Replace("Y;", "Q;", StringComparison.Ordinal)));
        Assert.NotEqual(Legacy, ConversionGuardInverse.Apply(Now.Replace("'5s'", "'6s'", StringComparison.Ordinal)));
    }
}
