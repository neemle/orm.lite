#nullable enable
using System;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class MigrationBuilder
{
    /// <summary>
    /// Sets or replaces the comment of a table; a null <paramref name="text"/> removes it. The text is a value the
    /// provider writes safely, never statement text, and an empty text or one holding a zero character is refused (null
    /// already says remove). The comment of a table is stored by the database, so a statement carrying it shows the text
    /// in diagnostics: it is no place for a secret. Only tables carry a comment here: a view's own comment is the
    /// library's marker, and a server refuses a table comment for a view. A migration that comments is refused on a
    /// provider that stores none (<see cref="Capability.ObjectComment"/>), so one that must run on both guards the call.
    /// Without the prior text the op has no derived inverse; see the overload that takes it.
    /// </summary>
    public MigrationBuilder SetTableComment(string table, string? text) => AddComment(table, null, false, text, null, false);

    /// <summary>
    /// The same, saying what the comment was before: <see cref="PriorComment.Absent"/> for a table this migration
    /// creates, <see cref="PriorComment.Was"/> for a text the author knows. The op is then reversible: its inverse puts
    /// the prior state back.
    /// </summary>
    public MigrationBuilder SetTableComment(string table, string? text, PriorComment previous) =>
        AddComment(table, null, false, text, previous, true);

    /// <summary>
    /// Sets or replaces the comment of one column of a table; a null <paramref name="text"/> removes it. The rules of
    /// <see cref="SetTableComment(string, string?)"/> apply. A column of a soft-delete table named deleted_at carries the
    /// library's own marker as its comment on PostgreSQL: replacing or removing it makes a later rollback of the
    /// soft-delete migration leave the column and its rows in place.
    /// </summary>
    public MigrationBuilder SetColumnComment(string table, string column, string? text) =>
        AddComment(table, column, true, text, null, false);

    /// <summary>The same, saying what the comment was before; see <see cref="SetTableComment(string, string?, PriorComment)"/>.</summary>
    public MigrationBuilder SetColumnComment(string table, string column, string? text, PriorComment previous) =>
        AddComment(table, column, true, text, previous, true);

    private MigrationBuilder AddComment(
        string table, string? column, bool ofColumn, string? text, PriorComment? previous, bool hasPrior)
    {
        CommentRules.Name(table, nameof(table));
        if (ofColumn) CommentRules.Name(column, nameof(column));
        CommentRules.Text(text, nameof(text));
        if (hasPrior)
        {
            ArgumentNullException.ThrowIfNull(previous);
            CommentRules.Text(previous.Text, nameof(previous));
        }
        return Add(new SetComment(table, column, text) { Prior = previous });
    }
}
