using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.OrmLite.Tests.Unit.Purity;

// ORML-318 AC-G3.1: the banned-API analyzer, fed the real tests/engine-apis.txt, refuses each planted violation. The
// snippets are compiled in this process with the analyzer package of this project (the same analyzer that fails the build
// of this assembly); nothing is opened, run or written.
public sealed class BannedApiProofTests
{
    private static readonly Lazy<DiagnosticAnalyzer> Analyzer = new(() =>
    {
        var path = typeof(BannedApiProofTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "BannedApiAnalyzerDll").Value!;
        var assembly = Assembly.LoadFrom(path);
        // the symbol-is-banned analyzer, the one that reports RS0030 (the package holds others, for other rules)
        return assembly.GetTypes().Where(t => !t.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(t))
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!)
            .Single(a => a.SupportedDiagnostics.Any(d => d.Id == "RS0030"));
    });

    private sealed class ListFile(string text) : AdditionalText
    {
        public override string Path => "BannedSymbols.engine-apis.txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    /// <summary>The banned-symbol diagnostics of a snippet, and the compile errors of the snippet itself (which must be none).</summary>
    internal static async Task<(IReadOnlyList<string> Banned, IReadOnlyList<string> Errors)> Analyze(string snippet, string? list = null)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(System.IO.Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p)).ToList();
        var tree = CSharpSyntaxTree.ParseText("using System; using System.IO; using System.Threading.Tasks;\n" + snippet);
        var compilation = CSharpCompilation.Create("planted", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var options = new AnalyzerOptions([new ListFile(list ?? EngineApis.Text())]);
        var all = await compilation.WithAnalyzers([Analyzer.Value], options).GetAllDiagnosticsAsync();
        return (all.Where(d => d.Id == "RS0030").Select(d => d.GetMessage()).ToList(),
            all.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList());
    }

    [Theory(DisplayName = "the engine list refuses a planted violation")]
    [InlineData("class P { void M() { using var c = new Microsoft.Data.Sqlite.SqliteConnection(\"Data Source=:memory:\"); } }", "SqliteConnection")]
    [InlineData("class P { void M() { System.Diagnostics.Process.Start(\"ls\"); } }", "Process.Start")]
    [InlineData("class P { void M() { File.WriteAllText(\"x\", \"y\"); } }", "File.WriteAllText")]
    [InlineData("class P { void M() { Directory.CreateDirectory(\"x\"); } }", "Directory.CreateDirectory")]
    [InlineData("class P { void M() { using var c = new Npgsql.NpgsqlConnection(\"Host=x\"); } }", "NpgsqlConnection")]
    [InlineData("class P { void M() { using var c = new System.Net.Http.HttpClient(); } }", "HttpClient")]
    [InlineData("class P { void M() { using var c = new System.Net.Sockets.TcpClient(); } }", "TcpClient")]
    [InlineData("class P { object M(Neemle.OrmLite.OrmLiteOptions o) => new Neemle.OrmLite.Sqlite.SqliteProviderFactory().CreateDataSource(o, Neemle.OrmLite.DbLaneKind.Request); }", "SqliteProviderFactory.CreateDataSource")]
    [InlineData("class P { void M() { using var f = File.Open(\"x\", FileMode.CreateNew); } }", "File.Open")]
    [InlineData("class P { void M() { using var w = new System.IO.StreamWriter(\"x\"); } }", "StreamWriter")]
    [InlineData("class P { void M() { Directory.CreateTempSubdirectory(); } }", "CreateTempSubdirectory")]
    [InlineData("class P { void M() { using var u = new System.Net.Sockets.UdpClient(); } }", "UdpClient")]
    [InlineData("class P { void M() { var l = new System.Net.Sockets.TcpListener(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)); l.Start(); l.Stop(); } }", "TcpListener")]
    [InlineData("class P { void M() { var a = System.Net.Dns.GetHostAddresses(\"localhost\"); } }", "'Dns'")]
    [InlineData("class P { void M() { using var s = new System.IO.FileStream(\"x\", FileMode.Open); } }", "FileStream")]
    public async Task A_planted_violation_is_banned(string snippet, string symbol)
    {
        var (banned, errors) = await Analyze(snippet);
        Assert.Empty(errors);
        Assert.Contains(banned, m => m.Contains(symbol, StringComparison.Ordinal));
    }

    [Theory(DisplayName = "the engine list lets builders, connection-string parsing and file reads through")]
    [InlineData("class P { object M() => new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(\"Data Source=x\").DataSource; }")]
    [InlineData("class P { object M() => new Npgsql.NpgsqlConnectionStringBuilder(\"Host=x\").Host; }")]
    [InlineData("class P { object M() => File.ReadAllText(\"x\"); }")]
    [InlineData("class P { object M() => Directory.Exists(\"x\"); }")]
    [InlineData("class P { object M() => new System.IO.StreamWriter(new MemoryStream()); }")]
    [InlineData("class P { object M() => File.OpenRead(\"x\"); }")]
    public async Task A_builder_or_a_read_is_not_banned(string snippet)
    {
        var (banned, errors) = await Analyze(snippet);
        Assert.Empty(errors);
        Assert.Empty(banned);
    }

    [Fact(DisplayName = "without its entry a planted violation passes (the list is what bans it)")]
    public async Task Without_the_entry_nothing_is_banned()
    {
        var list = string.Join('\n', EngineApis.Text().Split('\n').Where(l => !l.StartsWith("M:System.IO.File.WriteAllText(System.String,System.String);", StringComparison.Ordinal)));
        var (banned, errors) = await Analyze("class P { void M() { File.WriteAllText(\"x\", \"y\"); } }", list);
        Assert.Empty(errors);
        Assert.Empty(banned);
    }
}
