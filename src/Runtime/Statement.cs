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

    public bool Equals(Statement? other) =>
        other is not null && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && EqualityComparer<IReadOnlyList<StatementParameter>>.Default.Equals(Parameters, other.Parameters);

    public override int GetHashCode() => HashCode.Combine(Text, Parameters, Kind);
}

public sealed record SerializedStatement(string Text, IReadOnlyList<StatementParameter> Parameters);
