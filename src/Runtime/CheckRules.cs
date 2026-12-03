using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// ORML-281: the rules of a CHECK constraint that do not depend on the provider. A CHECK is a row invariant evaluated when a row is
// written, so a term whose value changes with the clock, or that is new on every evaluation (the generated uuid of ORML-285),
// cannot stand in one: SQLite refuses a non-deterministic function and PostgreSQL would accept it and then break a dump and restore
// of the table. Refusing it on both providers is the one behaviour a neutral API can state.
internal static class CheckRules
{
    // The definition a builder member records: the name is typed, the predicate is present and holds no clock term. The member
    // names the call in the message, the parameter names the argument.
    internal static CheckDef Definition(string? name, ColumnPredicate? predicate, string member)
    {
        ConstraintNames.Require(name, nameof(name), member);
        ArgumentNullException.ThrowIfNull(predicate, nameof(predicate));
        RequireDeterministic(predicate.ToNode(), nameof(predicate), member);
        return new CheckDef(name!, predicate.ToNode());
    }

    // The first non-deterministic term under a predicate is refused by name; the walk covers ClockNow, ClockPlusMinutes and NewUuid,
    // so a hand-built node is held to the same rule (DdlCompiler runs it for every CheckDef).
    internal static void RequireDeterministic(Node predicate, string parameter, string member)
    {
        if (NonDeterministic(predicate) is not { } term) return;
        throw new ArgumentException(
            term is NewUuid
                ? $"{member}: a CHECK constraint is decided for each row when it is written, so a term that is new on every evaluation ({term.Name}; "
                  + "ColumnValue.NewUuid) cannot stand in one; compare against a column or a constant."
                : $"{member}: a CHECK constraint is decided for each row when it is written, so a term that reads the clock ({term.Name}; "
                  + "ColumnValue.Now) cannot stand in one; compare against a column or a constant.", parameter);
    }

    private static Node? NonDeterministic(Node node)
    {
        if (node is ClockNow or ClockPlusMinutes or NewUuid) return node;
        foreach (var child in node.Children())
            if (NonDeterministic(child) is { } found) return found;
        return null;
    }

    // The columns a predicate names, in order of appearance.
    internal static IEnumerable<string> ColumnsOf(Node predicate)
    {
        if (predicate is ColumnRef column) yield return column.Column;
        foreach (var child in predicate.Children())
            foreach (var inner in ColumnsOf(child))
                yield return inner;
    }
}
