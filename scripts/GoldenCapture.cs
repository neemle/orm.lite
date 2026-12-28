#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
#:property PublishAot=false
#:project ../tests/Unit/Neemle.OrmLite.Tests.Unit/Neemle.OrmLite.Tests.Unit.csproj
using System.Text;
using Neemle.OrmLite.Tests;
using Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

if (args.Length != 0)
{
    Console.Error.WriteLine("usage: GoldenCapture.cs");
    return 2;
}

var root = FindRoot();
var golden = Path.Combine(root, GoldenSources.GoldenDirectory.Replace('/', Path.DirectorySeparatorChar));
if (GoldenSources.FixtureRefusal(root) is { } missing)
{
    Console.Error.WriteLine("capture refused, no golden was changed: " + missing);
    return 1;
}

var actual = GoldenSources.Generate(root);
if (GoldenSources.CaptureRefusal(root, actual) is { } refusal)
{
    Console.Error.WriteLine("capture refused, no golden was changed: " + refusal);
    return 1;
}

Directory.CreateDirectory(golden);
var pinned = actual.Select(a => a.Name + GoldenSources.GoldenSuffix).ToHashSet(StringComparer.Ordinal);
var existing = Directory.GetFiles(golden, "*" + GoldenSources.GoldenSuffix);
foreach (var stale in existing.Where(f => !pinned.Contains(Path.GetFileName(f))))
    File.Delete(stale);
foreach (var (name, text) in actual)
{
    var path = Path.Combine(golden, name + GoldenSources.GoldenSuffix);
    if (!File.Exists(path) || !GeneratedCodeEquivalence.AreEquivalent(File.ReadAllText(path), text))
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
}
Console.WriteLine("captured " + actual.Count + " generated sources into " + golden);
return 0;

string FindRoot()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}
