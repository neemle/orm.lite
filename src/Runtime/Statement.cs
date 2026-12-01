namespace Neemle.OrmLite;

public enum StatementKind
{
    Read,
    Write,
    Ddl,
    Maintenance,
}

public sealed record StatementParameter(int Ordinal, string Name, object? Value);

public sealed record Statement(string Text, IReadOnlyList<StatementParameter> Parameters, StatementKind Kind)
{
    public IReadOnlyList<object?> Values => Parameters.Select(p => p.Value).ToList();

    // The provider that compiled a statement of kind Write: the one that reads a constraint violation of it (ORML-292).
    // Null for a read, a statement of another kind and a statement written by hand, whose driver exceptions stay as
    // they are. It is no part of what the statement is, so equality leaves it out.
    internal ISqlProvider? Classifier { get; init; }

    // The Id of the provider the library compiled this statement for, set by StatementCompiler.Compile alone and only for
    // a statement that runs (StatementShape): a data root of the kind asked for, with no text in the tree. The public
    // executors of OrmContext and UnitOfWork run a Statement only when it carries the Id of their provider, so a
    // Statement made from text never runs there. It is the Id and not the provider, so that a statement a caller keeps
    // does not keep a provider alive (a read statement retains none). Equality leaves it out, and the copy of a `with`
    // does not carry it (below).
    internal string? RunnableOn { get; init; }

    // True when the tree holds a row lock or a named lock: a context from ForReads() refuses the statement, as it refuses
    // Query<T>.ForUpdate(). It belongs to the stamp, so equality leaves it out and the copy of a `with` does not carry it.
    internal bool PrimaryOnly { get; init; }

    // The copy a `with` makes: everything a statement is, but not the stamp. A plain init property would survive
    // `compiled with { Text = ... }` and let a caller put text of their own under the library's vouching.
    private Statement(Statement original)
    {
        Text = original.Text;
        Parameters = original.Parameters;
        Kind = original.Kind;
        Classifier = original.Classifier;
    }

    public bool Equals(Statement? other) =>
        other is not null && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && EqualityComparer<IReadOnlyList<StatementParameter>>.Default.Equals(Parameters, other.Parameters);

    public override int GetHashCode() => HashCode.Combine(Text, Parameters, Kind);
}

public sealed record SerializedStatement(string Text, IReadOnlyList<StatementParameter> Parameters);
