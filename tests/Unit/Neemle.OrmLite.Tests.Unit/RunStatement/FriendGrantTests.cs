using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

/// <summary>
/// ORML-378: the grants of InternalsVisibleTo between the library's assemblies name a key, so an assembly that is merely named
/// like a friend (the unsigned assembly of a consumer called Neemle.OrmLite.Tests, say) sees no internal member of the library,
/// and the stamp of a Statement cannot be set by a friend either: it has no setter that is not private.
/// </summary>
public sealed class FriendGrantTests
{
    private static readonly Assembly[] Library =
    [
        typeof(Query<>).Assembly,
        typeof(Sql.SqlWriter).Assembly,
        typeof(PostgresProvider).Assembly,
        typeof(SqliteProvider).Assembly,
    ];

    public static TheoryData<string> Friends => ["Neemle.OrmLite.Tests", "Neemle.OrmLite.Sqlite", "Neemle.OrmLite.Postgres"];

    private static string KeyOf(Assembly assembly) => Convert.ToHexString(assembly.GetName().GetPublicKey()!).ToLowerInvariant();

    [Fact(DisplayName = "ORML-378 every assembly of the library carries the key, and every InternalsVisibleTo grant between them names it")]
    public void Every_grant_names_the_key_of_its_friend()
    {
        var key = KeyOf(typeof(Query<>).Assembly);
        Assert.NotEmpty(key);
        var grants = 0;
        foreach (var assembly in Library)
        {
            Assert.Equal(key, KeyOf(assembly));
            foreach (var grant in assembly.GetCustomAttributes<InternalsVisibleToAttribute>())
            {
                grants++;
                Assert.EndsWith(", PublicKey=" + key, grant.AssemblyName, StringComparison.OrdinalIgnoreCase);
            }
        }
        Assert.True(grants >= 8, "the library grants InternalsVisibleTo to its friends; found " + grants);
    }

    [Theory(DisplayName = "ORML-378 an unsigned assembly named like a friend of the runtime sees no internal member of it")]
    [MemberData(nameof(Friends))]
    public void An_unsigned_assembly_named_like_a_friend_sees_no_internal(string name)
    {
        var errors = Errors(name, signed: false, "var dialect = new Statement(\"x\", [], StatementKind.Write).Dialect;");

        // CS0281: friend access was granted by the runtime, but the key of the output assembly (none) is not the one of the grant.
        Assert.Contains(errors, e => e.Id == "CS0281");
    }

    [Theory(DisplayName = "ORML-378 the same compilation signed with the key of the library is a friend, so the check above measures the grant")]
    [MemberData(nameof(Friends))]
    public void An_assembly_with_the_key_is_a_friend(string name)
    {
        Assert.Empty(Errors(name, signed: true, "var dialect = new Statement(\"x\", [], StatementKind.Write).Dialect;"));
    }

    [Theory(DisplayName = "ORML-378 a friend, signed as it must be, still cannot set the stamp or the lock mark of a Statement")]
    [MemberData(nameof(Friends))]
    public void A_friend_cannot_set_the_stamp(string name)
    {
        var dialect = Errors(name, signed: true, "var s = new Statement(\"DROP\", [], StatementKind.Write) { Dialect = default! };");
        var primary = Errors(name, signed: true, "var s = new Statement(\"DROP\", [], StatementKind.Write) { PrimaryOnly = true };");

        Assert.NotEmpty(dialect);
        Assert.NotEmpty(primary);
        Assert.All(dialect.Concat(primary), e => Assert.Equal("CS0200", e.Id));
    }

    [Fact(DisplayName = "ORML-378 no member of Statement other than its own private init sets the stamp")]
    public void The_stamp_has_a_private_init_and_no_other_writer()
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var name in new[] { "Dialect", "PrimaryOnly" })
        {
            var setter = typeof(Statement).GetProperty(name, flags)!.SetMethod!;
            Assert.True(setter.IsPrivate, name + " has a setter that is not private");
        }
    }

    private static ImmutableArray<Diagnostic> Errors(string assemblyName, bool signed, string statements)
    {
        var references = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable);
        if (signed)
            options = options.WithPublicSign(true).WithCryptoPublicKey([.. typeof(Query<>).Assembly.GetName().GetPublicKey()!]);
        var source = "namespace Neemle.OrmLite;\npublic static class Reach { public static void Run() { " + statements + " } }\n";
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            options);
        return [.. compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];
    }
}
