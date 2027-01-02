using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// Every foreign key refusal of this slice starts from a fixture that succeeds, keeps the one valid key of Child and
// changes one thing. The success asserts the generated members; the refusal, that no key member and no schema remain.
internal static class ForeignKeyFixture
{
    internal const string Base = Slice.Usings + """
        [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
        [Table("children")] public class Child
        {
            public System.Guid Id { get; set; }
            public System.Guid ParentId { get; set; }
            [ForeignKey("fk_children_parent", ReferentialAction.Cascade)]
            public Parent Parent { get; set; } = null!;
        }

        """;

    internal static readonly string Retained = Key("ChildOrm", "fk_children_parent", "parent_id", "parents", "Cascade");

    internal static string Key(string type, string name, string column, string table, string action) => Slice.Call(
        type,
        "ForeignKey(new global::Neemle.OrmLite.ForeignKeyDescriptor(\"" + name + "\", \"" + column
        + "\", new global::Neemle.OrmLite.ForeignKeyTarget(\"" + table + "\", \"id\"), Nodes.ReferentialAction."
        + action + "))");

    internal static string LinkKey(string type, string navigation, string end, string name, string action) => Slice.Call(
        type,
        "LinkForeignKey(\"" + navigation + "\", LinkForeignKeyEnd." + end
        + ", new global::Neemle.OrmLite.LinkForeignKeyDeclaration(\"" + name + "\", Nodes.ReferentialAction."
        + action + "))");

    internal static string Invalid(string at, string table, string navigation, string reason) => Slice.Error(
        at, "ORMLITE035",
        "Foreign key on '" + table + "." + navigation + "': " + reason + ". The generated schema baseline is withheld.");

    internal static string NotLoadable(string at, string type, string navigation, string reason) => Slice.Error(
        at, "ORMLITE026",
        "Navigation '" + type + "." + navigation + "' cannot be loaded: " + reason + ". No Load" + navigation
        + "Async is generated for it.");

    internal static void Succeeds(string extra, string[] keys, params MetadataReference[] libraries)
    {
        var run = Slice.Generate(Base + extra, libraries);

        Slice.Same([], run.Diagnostics);
        Slice.Same(keys.Prepend(Retained), run.Calls("ForeignKey", "LinkForeignKey"));
        Assert.True(run.Declares("FixtureSchema"));
    }

    /// <summary>The fixture succeeds as written and is refused with <paramref name="find"/> replaced.</summary>
    internal static void OneChange(
        string extra, string[] keys, string find, string replacement, Func<string, string[]> expected,
        params MetadataReference[] libraries)
    {
        Succeeds(extra, keys, libraries);
        var source = Changed(extra, find, replacement);

        Refuses(Slice.Generate(source, libraries), expected(source));
    }

    /// <summary>As <see cref="OneChange"/>, beside one diagnostic that may be reported once or not at all.</summary>
    internal static void OneChangeBeside(
        string extra, string[] keys, string find, string replacement, Func<string, string> unpinned,
        Func<string, string[]> expected)
    {
        Succeeds(extra, keys);
        var source = Changed(extra, find, replacement);
        var run = Slice.Generate(source);
        var diagnostics = run.Diagnostics.ToList();
        diagnostics.Remove(unpinned(source));

        Refuses(run with { Diagnostics = diagnostics }, expected(source));
    }

    /// <summary>As <see cref="OneChange"/>, for a change that leaves the fixture with one compiler error.</summary>
    internal static void OneBrokenChange(
        string extra, string[] keys, string find, string replacement, string? error, Func<string, string[]> expected)
    {
        Succeeds(extra, keys);
        var source = Changed(extra, find, replacement);

        Refuses(
            Slice.Generate(Slice.Compilation(source), inputErrors: error is null ? [] : [error]), expected(source));
    }

    internal static void Refuses(Outcome run, string[] expected)
    {
        Slice.Same(expected, run.Diagnostics);
        Slice.Same([], run.Calls("ForeignKey", "LinkForeignKey"));
        Assert.False(run.Declares("FixtureSchema"));
    }

    private static string Changed(string extra, string find, string replacement)
    {
        var at = extra.IndexOf(find, StringComparison.Ordinal);
        Assert.True(at >= 0 && extra.IndexOf(find, at + 1, StringComparison.Ordinal) < 0, "not exactly once: " + find);
        return Base + extra.Replace(find, replacement, StringComparison.Ordinal);
    }
}
