using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-439 (ADR D14A residual c, ORML-141): the callers of ISqlProvider.EnterWriteAsync are a CLOSED list. The writer
// pass EnterWriteAsync records lives in the context of the method that calls it, so a caller that is an async helper
// between the call and the open of the connection drops the pass (mutant m22), and a caller that skips the first half
// of an owned write (rule W3: wait at a raised gate holding nothing, before the writer gate) brings back the cycle the
// pass exists to survive. Every src reference is therefore listed below with its kind, and the guard fails on
//   - a reference that is not listed (a new caller: list it with its shape, its W3 check and its owned-write rows),
//   - a listed site that no longer exists (renamed, moved or removed),
//   - a listed site whose method does not have the shape its kind states,
//   - a site without the W3 check its kind requires, and
//   - a site whose owned-write rows are not members of the two helper tables that run it (OwnedWrite, Site).
// The table is written by hand from the rule and the sites; it is never generated from the scan. What the scan does NOT
// see: a call by reflection or through a name other than EnterWriteAsync, and whether the check runs BEFORE the gate
// (that is behavioural, and the owned-write rows of OwnedWriterSiteTests and the OwnedWrites.All theories pin it).
public sealed class EnterWriteCallerGuardTests
{
    // OPENER: an async method that checks, awaits the gate and opens the connection itself. PASSTHROUGH: a method that
    // is NOT async and hands the unawaited gate task to its caller, which awaits it in the method that opens (its check
    // is a sibling member). BORROWED: an async lease-returning helper for a connection that is already open.
    // PROVIDERINTERNAL: the provider passing the unawaited gate task to its own transaction begin.
    private enum Kind { Opener, Passthrough, Borrowed, ProviderInternal }

    private sealed record Site(string Key, Kind Kind, string[] Rows, string? Check = null, string? Reason = null);

    private sealed record Ref(string Key, SyntaxNode Root, MethodDeclarationSyntax? Method, SyntaxNode Call);

    private static readonly Site[] Listed =
    [
        new("src/Runtime/InsertManyChunks.cs::InsertManyChunks.RunAsync", Kind.Opener, ["InsertMany"]),
        new("src/Runtime/Maintenance/OrmMaintenance.cs::OrmMaintenance.RunAsync", Kind.Opener, ["Maintenance"]),
        new("src/Runtime/OrmExec.Entities.cs::OrmExec.WriteAsync", Kind.Opener, ["EntityInsert"]),
        new("src/Runtime/OrmExec.cs::OrmExec.PrimaryGateAsync", Kind.Passthrough,
            ["RowInsert", "RowUpdate", "RowDelete"], Check: "OrmExec.PrimaryCheckAsync"),
        new("src/Runtime/StatementExecutor.cs::StatementExecutor.Writer", Kind.Passthrough,
            ["QueryUpdate", "QueryDelete", "QueryUpsert", "Returning", "TypedRows", "TypedScalar", "TypedNonQuery"],
            Check: "StatementExecutor.WriterCheck"),
        new("src/Runtime/OrmExec.cs::OrmExec.GateAsync", Kind.Borrowed, [],
            Reason: "the connection is already held (a borrowed one, or a unit of work's): no owned write, no wait"),
        new("src/Sqlite/SqliteProvider.cs::SqliteProvider.BeginTransactionAsync", Kind.ProviderInternal, [],
            Reason: "a transaction begin on a connection that is already open: the provider's own gate, no owned one"),
    ];

    public static TheoryData<string> Keys => new(Listed.Select(s => s.Key));

    private static readonly Lazy<List<Ref>> Scanned = new(ScanSrc);

    private static string Normalised(string path) => path.Replace('\\', '/');

    private static bool InBuildOutput(string relative) =>
        relative.Split('/').Any(part => part is "bin" or "obj");

    private static IEnumerable<string> Files(string folder, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), pattern, SearchOption.AllDirectories)
            .Where(f => !InBuildOutput(Normalised(Path.GetRelativePath(Repository.Root, f))));

    private static List<Ref> ScanSrc()
    {
        var found = new List<Ref>();
        foreach (var file in Files("src", "*.cs"))
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("EnterWriteAsync", StringComparison.Ordinal)) continue;
            found.AddRange(References(Normalised(Path.GetRelativePath(Repository.Root, file)), text));
        }
        return found;
    }

    // Every name EnterWriteAsync that is not the name of a declaration. Comments and crefs are trivia, which the walk
    // does not enter; a method-group reference counts.
    private static List<Ref> References(string path, string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        var refs = new List<Ref>();
        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (name.Identifier.ValueText != "EnterWriteAsync") continue;
            var method = name.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            var type = name.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
            var owner = type?.Identifier.ValueText ?? "<no type>";
            refs.Add(new Ref($"{path}::{owner}.{method?.Identifier.ValueText ?? "<no method>"}", root, method,
                CallOf(name)));
        }
        return refs;
    }

    // The name, widened to the member access it is the member of and to the invocation of that.
    private static SyntaxNode CallOf(SimpleNameSyntax name)
    {
        SyntaxNode node = name;
        if (node.Parent is MemberAccessExpressionSyntax access && access.Name == node) node = access;
        if (node.Parent is InvocationExpressionSyntax call && call.Expression == node) node = call;
        return node;
    }

    private static Ref Find(string key)
    {
        var matches = Scanned.Value.Where(r => r.Key == key).ToList();
        Assert.True(matches.Count == 1, $"listed site {key} is found {matches.Count} times in src, expected once");
        return matches[0];
    }

    private static bool IsGateCheckWait(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax
        {
            Expression: IdentifierNameSyntax { Identifier.ValueText: "GateCheck" },
            Name.Identifier.ValueText: "WaitAsync",
        };

    private static bool WaitsAtGate(SyntaxNode scope, int before = int.MaxValue) =>
        scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(c => IsGateCheckWait(c) && c.SpanStart < before);

    private static HashSet<string> EnumMembers(string file, string enumName)
    {
        var path = Assert.Single(Files("tests", file));
        var declared = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot().DescendantNodes()
            .OfType<EnumDeclarationSyntax>().Where(e => e.Identifier.ValueText == enumName).ToList();
        return Assert.Single(declared).Members.Select(m => m.Identifier.ValueText).ToHashSet();
    }

    [Fact(DisplayName = "every src reference to EnterWriteAsync is a listed site and every listed site is still there")]
    public void The_list_is_closed()
    {
        var scanned = Scanned.Value.Select(r => r.Key).ToList();
        var unknown = scanned.ToList();
        var missing = Listed.Select(s => s.Key).ToList();
        foreach (var site in Listed) unknown.Remove(site.Key);
        foreach (var key in scanned) missing.Remove(key);

        Assert.True(unknown.Count == 0, "a new caller of EnterWriteAsync: list it with its shape, its W3 check and " +
            "its owned-write rows: " + string.Join("; ", unknown));
        Assert.True(missing.Count == 0, "a listed site is no longer in src (renamed, moved or removed): " +
            string.Join("; ", missing));
    }

    [Fact(DisplayName = "the scan counts the references to EnterWriteAsync and nothing else: not a declaration, " +
        "a comment or a cref")]
    public void The_scan_counts_references_only()
    {
        const string source = """
            /// <summary>see <see cref="ISqlProvider.EnterWriteAsync"/></summary>
            interface ISqlProvider { ValueTask<IAsyncDisposable?> EnterWriteAsync(object source); }
            class Caller
            {
                // EnterWriteAsync is awaited here
                async Task Run(ISqlProvider p) { await using var w = await p.EnterWriteAsync(null); }
                ValueTask<IAsyncDisposable?> Hand(ISqlProvider p) => p.EnterWriteAsync(null);
            }
            """;

        var refs = References("src/Fixture.cs", source);

        Assert.Equal(new[] { "src/Fixture.cs::Caller.Run", "src/Fixture.cs::Caller.Hand" }, refs.Select(r => r.Key));
        Assert.True(refs[0].Call.Parent is AwaitExpressionSyntax);
        Assert.False(refs[1].Call.Parent is AwaitExpressionSyntax);
    }

    [Theory(DisplayName = "each listed site has the method shape of its kind: the pass lives in the method that " +
        "calls EnterWriteAsync, so no async helper sits between the call and the open")]
    [MemberData(nameof(Keys))]
    public void The_shape_is_the_kind_s(string key)
    {
        var site = Listed.Single(s => s.Key == key);
        var found = Find(key);
        var method = Assert.IsType<MethodDeclarationSyntax>(found.Method);
        var isAsync = method.Modifiers.Any(SyntaxKind.AsyncKeyword);
        var awaited = found.Call.Parent is AwaitExpressionSyntax;
        var returnsLease = method.ReturnType.ToString().Contains("IAsyncDisposable", StringComparison.Ordinal);

        var holds = site.Kind switch
        {
            Kind.Opener => isAsync && awaited && !returnsLease,
            Kind.Passthrough => !isAsync && !awaited && returnsLease,
            Kind.Borrowed => isAsync && awaited && returnsLease,
            _ => !isAsync && !awaited,
        };

        Assert.True(holds,
            $"{key} is {site.Kind} but is async={isAsync}, awaited={awaited}, returns the lease={returnsLease}");
    }

    [Theory(DisplayName = "each listed site that writes on a connection of its own has the W3 check " +
        "(GateCheck.WaitAsync) before the gate, and the others state why they have none")]
    [MemberData(nameof(Keys))]
    public void The_w3_check_is_there(string key)
    {
        var site = Listed.Single(s => s.Key == key);
        var found = Find(key);

        switch (site.Kind)
        {
            case Kind.Opener:
                Assert.True(WaitsAtGate(Assert.IsType<MethodDeclarationSyntax>(found.Method), found.Call.SpanStart),
                    $"{key} has no GateCheck.WaitAsync before EnterWriteAsync (rule W3)");
                break;
            case Kind.Passthrough:
                var parts = Assert.IsType<string>(site.Check).Split('.');
                var check = found.Root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m =>
                    m.Identifier.ValueText == parts[1] && m.Ancestors().OfType<TypeDeclarationSyntax>()
                        .First().Identifier.ValueText == parts[0]).ToList();
                Assert.True(check.Count == 1,
                    $"{key}: its check {site.Check} is found {check.Count} times in the same file");
                Assert.True(WaitsAtGate(check[0]), $"{site.Check} has no GateCheck.WaitAsync (rule W3 for {key})");
                break;
            default:
                Assert.False(string.IsNullOrWhiteSpace(site.Reason), $"{key} has no W3 check and states no reason");
                break;
        }
    }

    [Theory(DisplayName = "each listed site that writes on a connection of its own names the owned-write rows that " +
        "run it, and each is a case of both helper tables")]
    [MemberData(nameof(Keys))]
    public void The_owned_write_rows_exist(string key)
    {
        var site = Listed.Single(s => s.Key == key);
        if (site.Kind is Kind.Borrowed or Kind.ProviderInternal)
        {
            Assert.Empty(site.Rows);
            return;
        }

        Assert.NotEmpty(site.Rows);
        var kinds = EnumMembers("OwnedWriteKinds.cs", "OwnedWrite");
        var sites = EnumMembers("OwnedWriterSiteTests.cs", "Site");
        foreach (var row in site.Rows)
        {
            Assert.True(kinds.Contains(row), $"{key}: no OwnedWrite.{row} row (OwnedWriteKinds.cs)");
            Assert.True(sites.Contains(row), $"{key}: no OwnedWriterSiteTests.Site.{row} row");
        }
    }
}
