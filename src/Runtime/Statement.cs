namespace Neemle.OrmLite;

public enum StatementKind
{
    Read,
    Write,
    Ddl,
    Maintenance,
}

public sealed record StatementParameter(int Ordinal, string Name, object? Value);

public sealed partial record Statement(string Text, IReadOnlyList<StatementParameter> Parameters, StatementKind Kind)
{
    public IReadOnlyList<object?> Values => Parameters.Select(p => p.Value).ToList();

    // The provider that compiled a statement of kind Write: the one that reads a constraint violation of it (ORML-292).
    // Null for a read, a statement of another kind and a statement written by hand, whose driver exceptions stay as
    // they are. It is no part of what the statement is, so equality leaves it out.
    internal ISqlProvider? Classifier { get; init; }

    // The dialect of the library's own provider that compiled this statement, for a statement that runs (StatementShape): a
    // data root of the kind asked for, with no text in the tree. It is stamped by Statement.Compiled alone, from the tree
    // and the provider it is given and never from text, and only when the provider is one of the library's own
    // (ISqlProvider.Dialect, which a provider written elsewhere cannot return). The setter is private, so no code outside
    // this type assigns it; the one way to put the stamp on a statement is Statement.Compiled, which is internal, so an
    // assembly that the Runtime grants InternalsVisibleTo can call it (the grant names the library's public key, so an
    // assembly merely named like a friend cannot, but one signed with that public key on purpose can: the key is no secret
    // and the grant is a speed bump, not a boundary). The public executors of OrmContext and
    // UnitOfWork run a Statement only when it carries the dialect of their own provider, so a Statement made from text, or
    // compiled by a provider of a caller whatever Id it reports, never runs there. Equality leaves it out, and the copy of
    // a `with` does not carry it (below).
    internal LibraryDialect? Dialect { get; private init; }

    // True when the tree holds a row lock or a named lock: a context from ForReads() refuses the statement, as it refuses
    // Query<T>.ForUpdate(). It belongs to the stamp, so equality leaves it out and the copy of a `with` does not carry it.
    internal bool PrimaryOnly { get; private init; }

    internal VersionedPlan? Versioned { get; private init; }

    internal IReadOnlyList<VersionedUse> Uses { get; private init; } = [];

    internal Statement WithVersioned(VersionedPlan plan) =>
        new(Text, Parameters, Kind) { Classifier = Classifier, Dialect = Dialect, PrimaryOnly = PrimaryOnly, Uses = Uses, Versioned = plan };

    // The copy a `with` makes: everything a statement is, but not the stamp. A plain init property would survive
    // `compiled with { Text = ... }` and let a caller put text of their own under the library's vouching.
    private Statement(Statement original)
    {
        Text = original.Text;
        Parameters = original.Parameters;
        Kind = original.Kind;
        Classifier = original.Classifier;
        Uses = original.Uses;
    }

    public bool Equals(Statement? other) =>
        other is not null && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && EqualityComparer<IReadOnlyList<StatementParameter>>.Default.Equals(Parameters, other.Parameters);

    public override int GetHashCode() => HashCode.Combine(Text, Parameters, Kind);
}

public sealed record SerializedStatement(string Text, IReadOnlyList<StatementParameter> Parameters);
