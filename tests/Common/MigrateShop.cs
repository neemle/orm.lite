using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests;

internal static class MigrateShop
{
    private const string Usings = "using System; using Neemle.OrmLite;\n";

    private static string Shop(string table, string version) => Usings + $@"
namespace Shop
{{
    [Table(""{table}"")]
    public class Thing
    {{
        [Key] public Guid Id {{ get; set; }}
        public string Name {{ get; set; }} = """";
    }}

    [Migration(""{version}"", Reversibility.Reversible)]
    public sealed class Seed : Migration
    {{
        public override void Up(MigrationBuilder b) => b.InsertData(""{table}"", [""id"", ""name""], [""00000000-0000-0000-0000-0000000000a1"", ""seeded""]);

        public override void Down(MigrationBuilder b) => b.DeleteData(""{table}"", ""id"", ""00000000-0000-0000-0000-0000000000a1"");
    }}
}}
";

    internal static GeneratedModel Built(string table, string version)
    {
        var model = GeneratedModel.Of(Generated(table, version));
        model.RunModuleInitializer();
        return model;
    }

    internal static GeneratedModel Unregistered(string table, string version) =>
        GeneratedModel.Of(Generated(table, version), unlisted: true);

    private static Compilation Generated(string table, string version)
    {
        var (diagnostics, _, output) = RunWhole(Shop(table, version));
        Assert.Empty(diagnostics);
        return output;
    }
}
