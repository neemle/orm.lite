using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Nodes;

// ORML-433, ORML-426: the PostgreSQL block of a foreign key conversion now takes the table lock, reads the update
// action and the plain flags once into two variables, and refuses a key it cannot write, before it chooses the
// replacement. The frozen legacy transcripts hold the block as it was. This is the inverse of that prefix and nothing
// else: it takes the variables, the lock, the combined read and the two guards out and puts the three-way read of the
// update action back, so that the WHOLE block (declarations, lock timeout, lookup, every replacement branch) is
// compared with the frozen legacy one. It refuses a block that lacks the prefix, so a dropped guard fails instead of
// passing unnoticed. It is applied to the recorded side only and is itself pinned by ConversionGuardInverseTests
// (section 0.17).
internal static class ConversionGuardInverse
{
    private static readonly Regex Block = new(
        @"DO \$fk\$.*?END \$fk\$", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex Guard = new(
        @"THEN LOCK TABLE ""[^""]+"" IN ACCESS EXCLUSIVE MODE; SELECT c\.confupdtype::text, .*? "
        + @"INTO update_action, plain FROM pg_constraint c WHERE c\.contype = 'f' AND c\.conname = '([^']+)' "
        + @"AND c\.conrelid = to_regclass\('([^']+)'\); IF NOT plain THEN RAISE .*? END IF; "
        + @"IF update_action = 'd' THEN RAISE .*? END IF; ",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex Branch = new("IF update_action = ('.')", RegexOptions.CultureInvariant);

    internal static string Apply(string text) => Block.Replace(text, m => Restore(m.Value));

    private static string Restore(string block)
    {
        var bare = block.Replace("update_action text; plain boolean; ", "", StringComparison.Ordinal);
        var guard = Guard.Match(bare);
        if (!guard.Success) throw new InvalidOperationException("a conversion block without the lock, read and guards");
        var read = "(SELECT c.confupdtype::text FROM pg_constraint c WHERE c.contype = 'f' AND c.conname = '"
            + guard.Groups[1].Value + "' AND c.conrelid = to_regclass('" + guard.Groups[2].Value + "'))";
        return Branch.Replace(Guard.Replace(bare, "THEN "), m => "IF " + read + " = " + m.Groups[1].Value);
    }
}
