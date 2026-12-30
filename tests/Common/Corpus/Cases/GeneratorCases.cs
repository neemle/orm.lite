namespace Neemle.OrmLite.Tests.Corpus.Cases;

internal static class GeneratorCases
{
    private static IReadOnlyList<(string Path, string Text)> Files(string root, params string[] relative)
    {
        var files = new List<(string, string)>();
        foreach (var item in relative)
        {
            var full = Path.Combine(root, item.Replace('/', Path.DirectorySeparatorChar));
            var paths = Directory.Exists(full) ? Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories) : [full];
            foreach (var path in paths)
                files.Add((Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllText(path)));
        }
        return files;
    }

    internal static readonly GeneratorSet[] Sets =
    [
        new GeneratorSet("demo", "OrmLiteDemo", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/Demo"), GeneratorOptions.Unset(), true),
        new GeneratorSet("golden-fixtures", "OrmLite.GoldenFixtures",
            r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Fixtures/Core", "tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Fixtures/Golden"), GeneratorOptions.Unset(), true),
        new GeneratorSet("corpus-entities", "CorpusEntities", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/Entities"), GeneratorOptions.Unset(), true),
        new GeneratorSet("global-namespace", "CorpusGlobalNamespace", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/GlobalNamespace"), GeneratorOptions.Unset(), true),
        new GeneratorSet("tenant-option-default", "TenantOptionDefault", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/TenantOption"), GeneratorOptions.Unset(), true),
        new GeneratorSet("tenant-option-scope-id", "TenantOptionScope", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/TenantOption"), GeneratorOptions.Tenant("ScopeId"), true),
        new GeneratorSet("tenant-option-invalid", "TenantOptionInvalid", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/TenantOption"), GeneratorOptions.Tenant("1bad"), true),
        new GeneratorSet("diagnostics", "CorpusDiagnostics", r => Files(r, "tests/Unit/Neemle.OrmLite.Tests.Unit/Corpus/GeneratorFixtures/Diagnostics"), GeneratorOptions.Unset(), false),
    ];

    public static void Register(CorpusRun run)
    {
        foreach (var set in Sets)
        {
            var group = "generator-" + set.Name;
            GeneratorResult? result = null;
            GeneratorResult Result() => result ??= CorpusGenerator.Run(set, run.Root);

            var hints = Result().Sources.Select(s => s.Hint).ToList();
            foreach (var hint in hints)
            {
                var captured = hint;
                run.Rec.Text(group, captured.ToLowerInvariant(), () => Result().Sources.First(s => s.Hint == captured).Text);
            }
            run.Rec.Text(group, "diagnostics", () => Result().Diagnostics.Count == 0 ? "none\n" : string.Join("\n", Result().Diagnostics) + "\n");
            if (!set.Execute) continue;
            run.Rec.Text(group, "compiles-with-the-runtime", () => CorpusGenerator.CompileDiagnostics(Result().Output) is { Length: > 0 } errors ? errors + "\n" : "ok\n");
        }
    }
}
