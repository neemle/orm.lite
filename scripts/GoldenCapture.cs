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
var (missing, fixtures) = GoldenSources.ReadFixtures(root);
if (missing is not null)
{
    Console.Error.WriteLine("capture refused, no golden was changed: " + missing);
    return 1;
}

List<(string Name, string Text)> actual;
try
{
    actual = GoldenSources.Generate(fixtures);
}
catch (Xunit.Sdk.XunitException e)
{
    Console.Error.WriteLine("capture refused, no golden was changed: the generator reported diagnostics\n" + e.Message);
    return 1;
}

if (GoldenSources.CaptureRefusal(fixtures, actual) is { } refusal)
{
    Console.Error.WriteLine("capture refused, no golden was changed: " + refusal);
    return 1;
}

foreach (var clash in actual.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
    Console.Error.WriteLine("warning: these names differ only by case and can share one golden file: "
        + string.Join(", ", clash.Select(a => a.Name)));

try
{
    Directory.CreateDirectory(golden);
    var pinned = actual.Select(a => a.Name + GoldenSources.GoldenSuffix).ToHashSet(StringComparer.Ordinal);
    var existing = Directory.GetFiles(golden, "*" + GoldenSources.GoldenSuffix);
    var stale = existing.Where(f => !pinned.Contains(Path.GetFileName(f))).ToList();
    var renamed = stale.Where(f => pinned.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)).ToList();
    foreach (var file in renamed)
        File.Delete(file);
    foreach (var (name, text) in actual)
    {
        var path = Path.Combine(golden, name + GoldenSources.GoldenSuffix);
        if (!File.Exists(path) || !GeneratedCodeEquivalence.AreEquivalent(File.ReadAllText(path), text))
            File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
    }

    foreach (var file in stale.Except(renamed))
        File.Delete(file);
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("capture did not finish, " + GoldenSources.GoldenDirectory + " may be partly updated: "
        + e.Message + "\nCheck `git status` and `git diff` first and keep what you changed before this run; "
        + "then undo only what the capture changed (`git restore`, delete its new files) and run again.");
    return 1;
}

Console.WriteLine("captured " + actual.Count + " generated sources into " + golden);
return 0;

string FindRoot()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "Neemle.OrmLite.slnx"))) return d.FullName;
    throw new InvalidOperationException("Neemle.OrmLite.slnx not found above the current directory");
}
