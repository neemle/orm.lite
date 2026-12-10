using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Scopes;

public sealed class ScopeInvariantTests
{
    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
        throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the test directory");
    }

    private static readonly string[] Allowed =
    [
        "src/Runtime/ScopeRules.cs",
        "src/Runtime/SoftDeleteSql.cs",
        "src/Runtime/EntityStatements.cs",
        "src/Runtime/Nodes/",
        "src/Postgres/PostgresLowering.cs",
        "src/Sqlite/SqliteMarkers.cs",
    ];

    [Fact(DisplayName = "AC-32 no live term of a soft table is written by hand outside the one pass")]
    public void The_live_term_has_one_author()
    {
        var root = Root();
        var hand = new Regex(@"IsNull\(new ColumnRef\([^)]*(Soft|soft)|LiveTermOf|SoftDeleteSql\.LiveTerm\(");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Contains("/obj/") || relative.StartsWith("src/Generator/", StringComparison.Ordinal)) continue;
            if (Allowed.Any(a => relative.StartsWith(a, StringComparison.Ordinal))) continue;
            foreach (var line in File.ReadLines(file).Select((text, i) => (text, i)).Where(l => hand.IsMatch(l.text)))
                found.Add(relative + ":" + (line.i + 1) + " " + line.text.Trim());
        }

        Assert.Empty(found);
    }

    [Fact(DisplayName = "AC-32 the only index predicate that names the soft column is the DDL of the live-only index")]
    public void The_entity_statements_name_the_soft_column_only_in_index_ddl()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "src/Runtime/EntityStatements.cs"));

        Assert.Single(Regex.Matches(text, @"IsNull\(new ColumnRef\(d\.Soft"));
        Assert.Contains("predicate.Add(new IsNull(new ColumnRef(d.Soft!.Column)))", text);
    }
}
