using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Neemle.CSharpComposer.Parsing;

namespace Neemle.OrmLite.Tests.Unit.Gates;

public sealed class BuiltNamesParityTests
{
    private const string Statements = """
        int low = 0, high = 1;
        for (int index = 0, last = limit; index < last; index++)
        {
            if (index > high) break;
        }
        foreach (var each in items) Visit<TItem>(item: each);
        again:
        try
        {
            if (limit is var copy && copy > low) goto again;
        }
        catch (System.Exception failure)
        {
            Report(failure);
        }
        if (items is [Item leading, .. var rest] && leading is { Count: var total } found) Report(total, found, rest);
        if (int.TryParse(Text, out var number)) Report(number);
        var query = from source in items
                    let doubled = source
                    join other in items on doubled equals other into matches
                    select new { doubled, matches } into projected
                    select projected;
        Report(value => value);
        foreach (var idle in items) { }
        try { } catch (System.Exception unused) { }
        if (limit is var spare) { }
        var trailing = from source in items select source into leftover select 1;
        void Nested()
        {
        }
        return (items[0], query);
        """;

    private const string Declarations = """
        class Holder<TOuter>
        {
            int first, second;

            event System.Action opened, closed;

            [Marker(Level = 1)]
            (Item head, int tail) Run<TItem>(Item[] items, int limit)
            {

        """ + Statements + """

            }
        }
        """;

    [Fact]
    public void Declarations_yield_every_rendered_identifier()
    {
        var parsed = Cs.Parse(Declarations);

        Assert.Equal(ParseCoverage.Typed, parsed.Coverage);
        AssertParity(parsed.Root, parsed.Root.Render());
    }

    [Fact]
    public void Symbol_trees_yield_every_rendered_identifier()
    {
        var parsed = Cs.ParseTree(Statements);

        Assert.Equal(ParseCoverage.Typed, parsed.Coverage);
        AssertParity(parsed.Root, parsed.Root.Render());
    }

    private static void AssertParity(CsNode root, string rendered)
    {
        var of = typeof(Neemle.OrmLite.Generator.OrmGenerator).Assembly
            .GetType("Neemle.OrmLite.Generator.BuiltNames", throwOnError: true)!
            .GetMethod("Of", BindingFlags.NonPublic | BindingFlags.Static)!;
        var built = (IEnumerable<string>)of.Invoke(null, [new[] { root }])!;
        var written = CSharpSyntaxTree.ParseText(rendered).GetRoot().DescendantTokens()
            .Where(token => token.IsKind(SyntaxKind.IdentifierToken))
            .Select(token => token.ValueText);

        Assert.Equal(Comparable(written), Comparable(built));
    }

    private static string[] Comparable(IEnumerable<string> names) => names
        .Where(name => name != "var" && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None)
        .Distinct()
        .Order(StringComparer.Ordinal)
        .ToArray();
}
