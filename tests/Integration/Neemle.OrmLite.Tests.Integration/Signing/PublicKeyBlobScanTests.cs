using Xunit;
using static Neemle.OrmLite.Tests.KeyFileScan;

namespace Neemle.OrmLite.Tests.Integration.Signing;

public sealed class PublicKeyBlobScanTests
{
    [Fact(DisplayName = "ORML-432 the key scan finds a key file whatever the case of its extension")]
    public void The_scan_ignores_the_case_of_the_extension()
    {
        var folder = Path.Combine(Path.GetTempPath(), "orml-keyscan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var name in new[] { "Lower.snk", "Upper.SNK", "Mixed.Snk" })
                File.WriteAllBytes(Path.Combine(folder, name), new byte[596]);

            var found = KeyFiles(folder).Select(f => Path.GetFileName(f)!)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();

            Assert.Equal(["Lower.snk", "Mixed.Snk", "Upper.SNK"], found);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
