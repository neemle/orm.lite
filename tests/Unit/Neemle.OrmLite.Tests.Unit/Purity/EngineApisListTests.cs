using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-318 AC-G3.5, AC-G3.7: the content of tests/engine-apis.txt, the ONE list of engine APIs, is pinned. Each category of
// AD2 has its required entries, a builder or a connection-string parser is not listed (Unit may drive driver-facing parsing
// code), and deleting a category makes the pin fail (shown on a planted list).
public sealed class EngineApisListTests
{
    private const string Conn = "M:Microsoft.Data.Sqlite.SqliteConnection.";
    private const string Pg = "M:Npgsql.NpgsqlConnection.";
    private const string Factory = "CreateDataSource(Neemle.OrmLite.OrmLiteOptions,Neemle.OrmLite.DbLaneKind)";

    // category -> the entries that must stay
    internal static readonly IReadOnlyDictionary<string, string[]> Required = new Dictionary<string, string[]>
    {
        ["driver"] =
        [
            Conn + "#ctor(System.String)", Conn + "Open", "M:Microsoft.Data.Sqlite.SqliteCommand.#ctor",
            Pg + "#ctor(System.String)", Pg + "Open", Pg + "OpenAsync(System.Threading.CancellationToken)",
            "M:Npgsql.NpgsqlCommand.#ctor", "M:Npgsql.NpgsqlDataSource.Create(System.String)",
            "M:Npgsql.NpgsqlDataSource.OpenConnection",
        ],
        ["product-entry"] =
        [
            "M:Neemle.OrmLite.Sqlite.SqliteProviderFactory." + Factory,
            "M:Neemle.OrmLite.Postgres.PostgresProviderFactory." + Factory,
        ],
        ["process"] = ["M:System.Diagnostics.Process.Start(System.String)", "M:System.Diagnostics.Process.Start(System.Diagnostics.ProcessStartInfo)"],
        ["socket"] =
        [
            "T:System.Net.Sockets.Socket", "T:System.Net.Sockets.TcpClient", "T:System.Net.Http.HttpClient",
            "T:System.Net.Sockets.UdpClient", "T:System.Net.Sockets.TcpListener", "T:System.Net.Dns",
        ],
        ["file"] =
        [
            "M:System.IO.File.WriteAllText(System.String,System.String)", "M:System.IO.File.WriteAllBytes(System.String,System.Byte[])",
            "M:System.IO.File.Delete(System.String)", "M:System.IO.Directory.CreateDirectory(System.String)",
            "M:System.IO.Directory.Delete(System.String,System.Boolean)", "M:System.IO.File.Open(System.String,System.IO.FileMode)",
            "T:System.IO.FileStream", "M:System.IO.StreamWriter.#ctor(System.String)", "M:System.IO.Directory.CreateTempSubdirectory(System.String)",
        ],
        ["harness"] = ["T:Neemle.OrmLite.Tests.Integration.ConsumerBuild.ConsumerBuild"],
    };

    internal static IReadOnlyList<string> MissingCategories(string text)
    {
        var ids = EngineApis.Ids(text).ToHashSet(StringComparer.Ordinal);
        return Required.Where(c => c.Value.Any(id => !ids.Contains(id))).Select(c => c.Key).ToList();
    }

    // the member is judged, not its parameter types: NpgsqlDataSource.Create(NpgsqlConnectionStringBuilder) opens a data source
    internal static IReadOnlyList<string> Forbidden(string text) => EngineApis.Ids(text)
        .Where(id => id.Split('(')[0] is var member && new[] { "Builder", "Parse", "ConnectionString" }.Any(w => member.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();

    [Fact(DisplayName = "the engine list holds every required entry of every AD2 category")]
    public void Every_category_is_present() => Assert.Empty(MissingCategories(EngineApis.Text()));

    [Fact(DisplayName = "the engine list names no builder and no connection-string parser")]
    public void No_builder_or_parser_is_listed() => Assert.Empty(Forbidden(EngineApis.Text()));

    [Fact(DisplayName = "every entry of the engine list is one documentation id with a message")]
    public void Entries_are_well_formed()
    {
        var entries = EngineApis.Text().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        foreach (var entry in entries)
        {
            var parts = entry.Split(';');
            Assert.True(parts.Length == 2 && parts[1].Length > 0 && (parts[0].StartsWith("M:", StringComparison.Ordinal) || parts[0].StartsWith("T:", StringComparison.Ordinal)), entry);
        }
    }

    [Theory(DisplayName = "deleting the entries of a category from the list fails the pin")]
    [InlineData("driver")]
    [InlineData("product-entry")]
    [InlineData("process")]
    [InlineData("socket")]
    [InlineData("file")]
    [InlineData("harness")]
    public void A_deleted_category_is_found(string category)
    {
        var drop = Required[category].ToHashSet(StringComparer.Ordinal);
        var planted = string.Join('\n', EngineApis.Text().Split('\n').Where(l => !drop.Contains(l.Split(';')[0].Trim())));
        Assert.Equal([category], MissingCategories(planted));
    }

    [Theory(DisplayName = "a builder or a connection-string parser added to the list fails the pin")]
    [InlineData("M:Npgsql.NpgsqlConnectionStringBuilder.#ctor;x")]
    [InlineData("M:Microsoft.Data.Sqlite.SqliteConnectionStringBuilder.#ctor(System.String);x")]
    [InlineData("M:Neemle.OrmLite.OrmLiteOptions.FromConnectionString(System.String,System.String);x")]
    [InlineData("M:Npgsql.NpgsqlDataSourceBuilder.Build;x")]
    public void A_builder_is_found(string entry) => Assert.Single(Forbidden(EngineApis.Text() + "\n" + entry));

    // ---- the list is read by the analyzer entry for entry: an id it cannot resolve bans nothing, silently ----

    // the Integration harness lives in the Integration assembly, which the Unit compilation cannot see (the list header says so)
    private static readonly string[] OutsideTheUnitAssembly = ["T:Neemle.OrmLite.Tests.Integration.ConsumerBuild.ConsumerBuild"];

    [Fact(DisplayName = "no entry of the engine list is written twice, and the list is not a stub")]
    public void Entries_are_unique_and_counted()
    {
        var ids = EngineApis.Ids(EngineApis.Text());
        Assert.Empty(ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.True(ids.Count >= 150, "the engine list holds " + ids.Count + " entries; it held 156 when this floor was set, a list cut down is a list that bans less");
    }

    [Fact(DisplayName = "every entry of the engine list resolves to a symbol of the references of this assembly")]
    public void Every_entry_resolves()
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var compilation = CSharpCompilation.Create("resolve", [], references);
        var unresolved = EngineApis.Ids(EngineApis.Text()).Except(OutsideTheUnitAssembly)
            .Where(id => DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is null).ToList();
        Assert.True(unresolved.Count == 0, "these entries name no symbol, so the analyzer ignores them and bans nothing:\n" + string.Join("\n", unresolved));
    }

    [Fact(DisplayName = "an entry that names no symbol is not resolved (the resolution check can fail)")]
    public void A_misspelled_entry_does_not_resolve()
    {
        var compilation = CSharpCompilation.Create("resolve", [], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        Assert.NotNull(DocumentationCommentId.GetFirstSymbolForDeclarationId("M:System.IO.File.Delete(System.String)", compilation));
        Assert.Null(DocumentationCommentId.GetFirstSymbolForDeclarationId("M:System.IO.File.Delete", compilation));
        Assert.Null(DocumentationCommentId.GetFirstSymbolForDeclarationId("M:System.IO.File.Remove(System.String)", compilation));
    }

    // ---- the ban cannot be switched off from outside the list: no suppression of RS0030 or RS0031 anywhere in the repository ----

    private static readonly string[] BanRules = ["RS0030", "RS0031"];

    // a line of a project, props, targets, editorconfig, globalconfig or source file that suppresses or lowers a ban rule
    internal static bool Suppresses(string line) =>
        BanRules.Any(r => line.Contains(r, StringComparison.Ordinal))
        && !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && !line.TrimStart().StartsWith("<!--", StringComparison.Ordinal);

    [Fact(DisplayName = "no NoWarn, pragma, SuppressMessage, editorconfig or globalconfig line anywhere in the repository suppresses a ban rule")]
    public void No_ban_rule_is_suppressed()
    {
        var root = Gates.GeneratorRoslynParseCensusTests.Root();
        var patterns = new[] { "*.csproj", "*.props", "*.targets", "*.cs", ".editorconfig", "*.globalconfig", "*.ruleset" };
        var found = patterns.SelectMany(pattern => Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
            .Where(f => !f.Split(System.IO.Path.DirectorySeparatorChar).Any(d => d is "obj" or "bin" or ".git" or ".wt" or "node_modules"))
            // the two files of this folder that name the rule id to test for it (the census and the analyzer proof)
            .Where(f => System.IO.Path.GetFileName(f) is not ("EngineApisListTests.cs" or "BannedApiProofTests.cs"))
            .Where(f => File.ReadAllLines(f).Any(Suppresses))
            .Select(f => System.IO.Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(found);
    }

    [Theory(DisplayName = "each way of suppressing a ban rule is recognized")]
    [InlineData("<NoWarn>$(NoWarn);RS0030</NoWarn>")]
    [InlineData("#pragma warning disable RS0030")]
    [InlineData("[SuppressMessage(\"Usage\", \"RS0031\")]")]
    [InlineData("dotnet_diagnostic.RS0030.severity = none")]
    [InlineData("<WarningsNotAsErrors>RS0030</WarningsNotAsErrors>")]
    public void A_suppression_is_recognized(string line) => Assert.True(Suppresses(line));

    [Theory(DisplayName = "a comment that names a ban rule is not a suppression")]
    [InlineData("// RS0030 is the banned-symbol rule")]
    [InlineData("<!-- RS0030 stays an error -->")]
    public void A_comment_is_not_a_suppression(string line) => Assert.False(Suppresses(line));
}
