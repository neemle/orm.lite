using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a comment op may hold, checked where the builder is called and again for a node built by hand (DdlCompiler.Check),
// before any provider is asked. A name is required and, like a text, holds no zero character and no lone surrogate (the
// shared TextDefects, through NameRules): a SQL literal cannot carry either, so the name or text would reach the server
// as another one. A text is null (remove) or non-empty: the server reads an empty text as a removal and so would
// silently delete what the caller meant to set.
internal static class CommentRules
{
    internal static void Name(string? value, string parameter)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, parameter);
        NameRules.Text(parameter, value);
    }

    internal static void Text(string? value, string parameter)
    {
        if (value is null) return;
        if (value.Length == 0)
            throw new ArgumentException("a comment text is not empty; pass null to remove the comment.", parameter);
        NameRules.Text(parameter, value);
    }

    internal static void Check(SetComment node)
    {
        Name(node.Table, nameof(SetComment.Table));
        if (node.Column is not null) Name(node.Column, nameof(SetComment.Column));
        Text(node.Text, nameof(SetComment.Text));
        Text(node.Prior?.Text, nameof(SetComment.Prior));
    }
}
