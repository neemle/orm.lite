using System.Runtime.InteropServices;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// Which probe a host gets (ORML-446, AC4): the Linux read only where Linux, a little-endian CPU and glibc hold; the
// path key everywhere else.
public sealed class FileIdProbeSelectorTests
{
    private static SqliteShardHost Host(bool linux = true, bool littleEndian = true, bool glibc = true) =>
        new(linux, Architecture.X64, littleEndian, true, glibc);

    [Fact(DisplayName = "Linux on a little-endian CPU with glibc gets the statx probe")]
    public void Linux_glibc_little_endian_reads() =>
        Assert.IsType<LinuxFileIdProbe>(FileIdProbes.For(Host()));

    [Fact(DisplayName = "Windows gets the Windows probe, and macOS on a little-endian CPU the macOS probe")]
    public void Windows_and_macos_read()
    {
        Assert.IsType<WindowsFileIdProbe>(FileIdProbes.For(Host(linux: false), windows: true));
        Assert.IsType<MacFileIdProbe>(FileIdProbes.For(Host(linux: false), macOs: true));
    }

    [Fact(DisplayName = "macOS on a big-endian CPU has no read: the decoders read little-endian")]
    public void Big_endian_macos_has_no_read() =>
        Assert.Same(NoFileIdProbe.Instance, FileIdProbes.For(Host(linux: false, littleEndian: false), macOs: true));

    [Theory(DisplayName = "any other host (not Linux, a big-endian CPU, no glibc) keeps the path key")]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void Other_hosts_have_no_read(bool linux, bool littleEndian, bool glibc)
    {
        var probe = FileIdProbes.For(Host(linux, littleEndian, glibc));

        Assert.Same(NoFileIdProbe.Instance, probe);
        Assert.Null(probe.Read("/any/path"));
    }
}
