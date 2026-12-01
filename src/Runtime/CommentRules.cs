using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a comment op may hold, checked where the builder is called and again for a node built by hand (DdlCompiler.Check),
// before any provider is asked. A name is required. A text is null (remove) or a non-empty text without a zero
// character: the server reads an empty text as a removal and so would silently delete what the caller meant to set, and
// it cannot keep a zero character in a text it is sent.
internal static class CommentRules
{
    internal static void Name(string? value, string parameter) => ArgumentException.ThrowIfNullOrEmpty(value, parameter);

    internal static void Text(string? value, string parameter)
    {
        if (value is null) return;
        if (value.Length == 0)
            throw new ArgumentException("a comment text is not empty; pass null to remove the comment.", parameter);
        if (value.Contains('\0'))
            throw new ArgumentException("a comment text holds no zero character, which the database cannot keep.", parameter);
    }

    internal static void Check(SetComment node)
    {
        Name(node.Table, nameof(SetComment.Table));
        if (node.Column is not null) Name(node.Column, nameof(SetComment.Column));
        Text(node.Text, nameof(SetComment.Text));
        Text(node.Prior?.Text, nameof(SetComment.Prior));
    }
}
