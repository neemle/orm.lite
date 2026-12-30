using System;
using System.IO;
using System.Linq;
using Xunit;
using static Neemle.OrmLite.Tests.KeyFileScan;

namespace Neemle.OrmLite.Tests.Integration.Signing;

public sealed class HiddenKeyFileTests
{
    [Fact]
    public void The_scan_includes_hidden_signing_keys()
    {
        var folder = Directory.CreateTempSubdirectory("orml-hidden-key-");
        try
        {
            var file = Path.Combine(folder.FullName, ".private.snk");
            File.WriteAllBytes(file, new byte[596]);

            if (OperatingSystem.IsWindows())
                File.SetAttributes(file, FileAttributes.Hidden);

            Assert.True(
                (File.GetAttributes(file) & FileAttributes.Hidden) != 0);

            Assert.Contains(file, KeyFiles(folder.FullName).ToArray());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
