using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static CreateIndex Only(MigrationBuilder builder) => Assert.IsType<CreateIndex>(Assert.Single(builder.Nodes));

    [Theory(DisplayName = "the column forms add one concurrent index with the columns as given")]
    [InlineData(false)]
    [InlineData(true)]
    public void Column_forms(bool unique)
    {
        var builder = Builder();

        var returned = unique
            ? builder.CreateUniqueIndexConcurrently("ix", "t", "a", "b")
            : builder.CreateIndexConcurrently("ix", "t", "a", "b");

        Assert.Same(builder, returned);
        var index = Only(builder);
        Assert.Equal(("ix", "t", unique, true), (index.Index, index.Table, index.Unique, index.Concurrently));
        Assert.Equal(Only(Builder().CreateIndex("ix", "t", "a", "b")).Terms.ToList(), index.Terms.ToList());
    }

    [Theory(DisplayName = "the term forms add one concurrent index with the terms as given")]
    [InlineData(false)]
    [InlineData(true)]
    public void Term_forms(bool unique)
    {
        IndexTerm[] terms = [IndexTerm.LowerOf("a"), IndexTerm.Desc("b")];
        var builder = Builder();

        var returned = unique
            ? builder.CreateUniqueIndexConcurrently("ix", "t", terms)
            : builder.CreateIndexConcurrently("ix", "t", terms);

        Assert.Same(builder, returned);
        var index = Only(builder);
        Assert.Equal(("ix", "t", unique, true), (index.Index, index.Table, index.Unique, index.Concurrently));
        Assert.Equal(Only(Builder().CreateIndex("ix", "t", terms)).Terms.ToList(), index.Terms.ToList());
    }

    [Fact(DisplayName = "an empty or missing column or term list is refused by parameter name and adds nothing")]
    public void Argument_refusals()
    {
        var builder = Builder();
        string[] noColumns = [];
        IndexTerm[] noTerms = [];

        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => builder.CreateIndexConcurrently("ix", "t", noColumns)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentException>(() => builder.CreateUniqueIndexConcurrently("ix", "t", noColumns)).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentException>(() => builder.CreateIndexConcurrently("ix", "t", noTerms)).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentException>(() => builder.CreateUniqueIndexConcurrently("ix", "t", noTerms)).ParamName);
        Assert.Equal("columns", Assert.Throws<ArgumentNullException>(() => builder.CreateIndexConcurrently("ix", "t", (string[])null!)).ParamName);
        Assert.Equal("terms", Assert.Throws<ArgumentNullException>(() => builder.CreateIndexConcurrently("ix", "t", (IndexTerm[])null!)).ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "ORMLITE016 names the four concurrent members on a provider without OnlineIndex and no other")]
    public async Task Analyzer_names_the_members()
    {
        const string body =
            "b.CreateIndexConcurrently(\"a\", \"t\", \"c\"); b.CreateUniqueIndexConcurrently(\"b\", \"t\", \"c\"); "
            + "b.CreateIndexConcurrently(\"c\", \"t\", IndexTerm.Asc(\"c\")); "
            + "b.CreateUniqueIndexConcurrently(\"d\", \"t\", IndexTerm.Desc(\"c\")); b.CreateIndex(\"e\", \"t\", \"c\");";

        var found = await FamilyDiagnostics.CapabilityFindings(body, "OnlineIndex");

        Assert.Equal(4, found.Count);
        Assert.All(found, message => Assert.Contains("needs the OnlineIndex capability;", message, StringComparison.Ordinal));
        Assert.Equal(2, found.Count(m => m.Contains("'MigrationBuilder.CreateIndexConcurrently'", StringComparison.Ordinal)));
        Assert.Equal(2, found.Count(m => m.Contains("'MigrationBuilder.CreateUniqueIndexConcurrently'", StringComparison.Ordinal)));
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings(body, "Sequence"));
    }

    [Theory(DisplayName = "ORMLITE017 counts a concurrent index as an operation with an automatic inverse")]
    [InlineData("CreateIndexConcurrently")]
    [InlineData("CreateUniqueIndexConcurrently")]
    public void Reversibility_scan_counts_the_members(string member)
    {
        var body = "b." + member + "(\"a\", \"t\", \"c\");";

        Assert.Single(FamilyDiagnostics.ReversibilityFindings("Irreversible", body));
        Assert.Empty(FamilyDiagnostics.ReversibilityFindings("Reversible", body));
    }
}
