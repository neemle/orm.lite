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
