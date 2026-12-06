using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S3 on the Unit tier: the one seam through which an inverted index is written is not part of the public or
// protected surface of the public abstract StandardSerializer (a consumer subclass that declares a member of the same
// name must not hide anything, CS0114), and a serializer that has no inverted index still refuses one by name.
public sealed class IndexSeamSurfaceTests
{
    private const BindingFlags Declared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [Fact(DisplayName = "S3 T1 StandardSerializer has no public or protected WriteIndex member and exactly one internal virtual seam")]
    public void The_seam_is_internal()
    {
        var members = typeof(StandardSerializer).GetMembers(Declared)
            .OfType<MethodBase>().Where(m => m.Name.StartsWith("WriteIndex", StringComparison.Ordinal)).ToList();

        var seam = Assert.Single(members);
        Assert.Equal("WriteIndexMethodAndTerms", seam.Name);
        Assert.True(seam.IsAssembly, "the seam must be internal, not public, protected or protected internal");
        Assert.True(seam.IsVirtual && !seam.IsFinal);
        Assert.DoesNotContain(members, m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);
    }

    [Fact(DisplayName = "S3 T1 the PostgreSQL serializer overrides the seam and adds no WriteIndex member of its own")]
    public void The_postgres_serializer_overrides_the_seam()
    {
        var members = typeof(PostgresSerializer).GetMembers(Declared)
            .OfType<MethodInfo>().Where(m => m.Name.StartsWith("WriteIndex", StringComparison.Ordinal)).ToList();

        var seam = Assert.Single(members, m => m.Name == "WriteIndexMethodAndTerms");
        Assert.NotEqual(seam, seam.GetBaseDefinition());
        Assert.True(seam.IsAssembly);
        Assert.DoesNotContain(members, m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);
    }

    [Fact(DisplayName = "S3 T2 a consumer subclass that declares protected virtual members of the old and the new names hides nothing: no CS0108, no CS0114")]
    public void A_consumer_subclass_hides_nothing()
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform
            .Append(typeof(StandardSerializer).Assembly.Location)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        const string Source = """
            using Neemle.OrmLite;
            using Neemle.OrmLite.Nodes;
            using Neemle.OrmLite.Sql;

            public abstract class Mine : StandardSerializer
            {
                protected virtual void WriteIndexAccess(IndexMethod method) { }

                protected virtual void WriteIndexTerms(CreateIndex node) { }

                protected virtual void WriteIndexMethodAndTerms(CreateIndex node) { }
            }
            """;
        var compilation = CSharpCompilation.Create(
            "SeamConsumer",
            [CSharpSyntaxTree.ParseText(Source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostics = compilation.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();

        Assert.True(diagnostics.Count == 0, string.Join("\n", diagnostics.Select(d => d.ToString())));
    }

    private static CreateIndex Node(IndexMethod method = default) =>
        new("ix", "t", NodeList.Of([new ColumnRef("a")])) { Method = method };

    [Fact(DisplayName = "S3 T4 a serializer with no inverted index refuses one by name with the same words, and writes the ordered index as before")]
    public void A_bare_serializer_refuses_an_inverted_index()
    {
        var inverted = Node(IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment));

        var refusal = Assert.Throws<NotSupportedException>(() => new FixtureSerializer().Visit(inverted));

        Assert.Equal("FixtureSerializer has no spelling for an inverted index (CreateIndex.Method).", refusal.Message);
        Assert.Contains("ON \"t\" (\"a\")", new FixtureSerializer().Serialize(Node()).Text, StringComparison.Ordinal);
    }
}
