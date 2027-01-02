using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// BuilderCapabilities admits a member on the name of its assembly, so a compilation named like the runtime is read as
// the library. Each fixture declares the shape it needs there, with a hit beside the near misses that differ in one term.
public sealed class LookalikeRuntimeTests
{
    [Fact(DisplayName = "only a node of the Nodes namespace that is not nested is a migration node")]
    public async Task A_node_is_a_top_level_type_of_the_nodes_namespace()
    {
        const string source = """
            namespace Neemle.OrmLite
            {
                public class MigrationBuilder { public void Add(object node) { } }
            }
            namespace Neemle.OrmLite.Nodes
            {
                public class CreateSequence { }
                public class Holder { public class CreateSequence { } }
            }
            namespace Elsewhere { public class CreateSequence { } }
            public class CreateSequence { }
            public static class Use
            {
                public static void Run(Neemle.OrmLite.MigrationBuilder b)
                {
                    b.Add(new Neemle.OrmLite.Nodes.CreateSequence());
                    b.Add(new Neemle.OrmLite.Nodes.Holder.CreateSequence());
                    b.Add(new Elsewhere.CreateSequence());
                    b.Add(new CreateSequence());
                }
            }
            """;

        var found = await Analyze(source, Capability.Sequence);

        Slice.Same(
            [Guarded(source, "new Neemle.OrmLite.Nodes.CreateSequence()", "new CreateSequence", "Sequence")], found);
    }

    [Fact(DisplayName = "a materialized view is read only from a true Materialized of the library's own definition and attribute")]
    public async Task A_materialized_view_is_read_from_the_librarys_own_types()
    {
        const string source = """
            namespace Neemle.OrmLite
            {
                public class MigrationBuilder { public void CreateView(object view) { } }
                public class ViewDefinition
                {
                    public bool Materialized { get; set; }
                    public bool Recursive { get; set; }
                    public bool Kept;
                }
                public class ViewAttribute : System.Attribute
                {
                    public object Materialized { get; set; } = false;
                    public bool Recursive { get; set; }
                }
                public class Query<T> { public object AsView<TView>() => new(); }
                public class Query { public object AsView<TView>() => new(); }
                public class Holder
                {
                    public class ViewDefinition { public bool Materialized { get; set; } }
                    public class ViewAttribute : System.Attribute { public bool Materialized { get; set; } }
                }
            }
            [Neemle.OrmLite.View(Materialized = true)] public class Stored { }
            [Neemle.OrmLite.View(Materialized = false)] public class Live { }
            [Neemle.OrmLite.View(Recursive = true)] public class Walked { }
            [Neemle.OrmLite.Holder.View(Materialized = true)] public class Held { }
            [Neemle.OrmLite.View(Materialized = "true")] public class Spelt { }
            public static class Use
            {
                public static void Run(
                    Neemle.OrmLite.MigrationBuilder b, Neemle.OrmLite.Query<int> q, Neemle.OrmLite.Query plain, bool flag)
                {
                    b.CreateView(new Neemle.OrmLite.ViewDefinition { Materialized = true });
                    b.CreateView(q.AsView<Stored>());
                    b.CreateView(new Neemle.OrmLite.ViewDefinition { Materialized = false });
                    b.CreateView(new Neemle.OrmLite.ViewDefinition { Materialized = flag });
                    b.CreateView(new Neemle.OrmLite.ViewDefinition { Recursive = true });
                    b.CreateView(new Neemle.OrmLite.ViewDefinition { Kept = true });
                    b.CreateView(new Neemle.OrmLite.Holder.ViewDefinition { Materialized = true });
                    b.CreateView(q.AsView<Live>());
                    b.CreateView(q.AsView<Walked>());
                    b.CreateView(q.AsView<Held>());
                    b.CreateView(q.AsView<Spelt>());
                    b.CreateView(plain.AsView<Stored>());
                }
            }
            """;

        var found = await Analyze(source, Capability.MaterializedView);

        Slice.Same(
            [
                Guarded(
                    source, "b.CreateView(new Neemle.OrmLite.ViewDefinition { Materialized = true })",
                    "MigrationBuilder.CreateView", "MaterializedView"),
                Guarded(source, "b.CreateView(q.AsView<Stored>())", "MigrationBuilder.CreateView", "MaterializedView"),
            ],
            found);
    }

    [Fact(DisplayName = "an __arglist member has no parameter to read: the argument-independent needs remain")]
    public async Task An_arglist_argument_names_no_parameter()
    {
        const string source = """
            namespace Neemle.OrmLite
            {
                public class MigrationBuilder
                {
                    public void AddColumn(__arglist) { }
                    public void AddForeignKey(__arglist) { }
                }
                public static class IndexTerm { public static void JsonKeyOf(__arglist) { } }
            }
            public static class Use
            {
                public static void Run(Neemle.OrmLite.MigrationBuilder b, bool flag)
                {
                    b.AddColumn(__arglist(flag));
                    b.AddForeignKey(__arglist(flag));
                    Neemle.OrmLite.IndexTerm.JsonKeyOf(__arglist(flag));
                }
            }
            """;

        var found = await Analyze(
            source, Capability.AlterConstraint, Capability.CatalogGuard, Capability.ExactDecimal,
            Capability.JsonDocument, Capability.IndexExpression, Capability.TypedJsonKeyIndex);

        Slice.Same(
            [
                Guarded(source, "b.AddForeignKey(__arglist(flag))", "MigrationBuilder.AddForeignKey", "AlterConstraint"),
                Other(source, "Neemle.OrmLite.IndexTerm.JsonKeyOf(__arglist(flag))", "IndexTerm.JsonKeyOf", "IndexExpression"),
                Other(source, "Neemle.OrmLite.IndexTerm.JsonKeyOf(__arglist(flag))", "IndexTerm.JsonKeyOf", "JsonDocument"),
            ],
            found);
    }

    [Fact(DisplayName = "a column type is the name of the constant member, so a text that spells one needs nothing")]
    public async Task A_text_that_spells_a_column_type_is_no_column_type()
    {
        const string source = """
            namespace Neemle.OrmLite
            {
                public enum Kind { Decimal }
                public class MigrationBuilder
                {
                    public void AddColumn(Kind type) { }
                    public void AddColumn(string type) { }
                }
            }
            public static class Use
            {
                public static void Run(Neemle.OrmLite.MigrationBuilder b)
                {
                    b.AddColumn(Neemle.OrmLite.Kind.Decimal);
                    b.AddColumn("Decimal");
                }
            }
            """;

        var found = await Analyze(source, Capability.ExactDecimal);

        Slice.Same(
            [Other(source, "b.AddColumn(Neemle.OrmLite.Kind.Decimal)", "MigrationBuilder.AddColumn", "ExactDecimal")],
            found);
    }

    private static Task<IReadOnlyList<string>> Analyze(string source, params Capability[] refused) => Slice.Analyze(
        new CapabilityAnalyzer(),
        Slice.Compilation(source, Slice.WithoutTheLibrary, "Neemle.OrmLite.Runtime"),
        [Slice.Manifest("review", refused)], [("OrmLiteProviders", "review")]);

    private static string Guarded(string source, string at, string member, string capability) => Finding(
        source, at, member, capability,
        "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it");

    private static string Other(string source, string at, string member, string capability) => Finding(
        source, at, member, capability, "Use another member or take 'review' out of OrmLiteProviders");

    private static string Finding(string source, string at, string member, string capability, string remedy) =>
        Slice.Error(
            Slice.At(source, "", at), "ORMLITE016",
            "'" + member + "' needs the " + capability + " capability; provider 'review' does not support it. "
            + remedy + ".");
}
