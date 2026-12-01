namespace Neemle.OrmLite.Nodes;

/// <summary>
/// What a comment op knows about the comment that was there before it. <see cref="Absent"/> says the object is known to
/// have no comment (an object the same migration creates); <see cref="Was"/> says it is known to read a text. A
/// <see cref="SetComment"/> that carries neither has no prior, so its inverse is unknown.
/// </summary>
public sealed record PriorComment(string? Text)
{
    public static readonly PriorComment Absent = new((string?)null);

    /// <summary>The prior comment is this text. Null, an empty text and a text holding a zero character are refused.</summary>
    public static PriorComment Was(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        CommentRules.Text(text, nameof(text));
        return new PriorComment(text);
    }
}

/// <summary>
/// Sets, replaces or (with a null text) removes the comment of a table (<see cref="Column"/> null) or of one column.
/// The text is a value, never statement text. <see cref="Prior"/> is the comment the object had before, when the author
/// knows it; with it the op is reversible.
/// </summary>
public sealed record SetComment(string Table, string? Column, string? Text) : Leaf
{
    public PriorComment? Prior { get; init; }

    public override IReadOnlyList<Capability> Requires() => [Capability.ObjectComment];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
