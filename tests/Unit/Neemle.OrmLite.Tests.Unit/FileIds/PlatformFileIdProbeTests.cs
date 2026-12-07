using System.Buffers.Binary;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The Windows and macOS probes over an injected native call (ORML-446, AC4, AC7): every failure kind is driven here on
// a Linux host, without the platform. The Win32 errors are ERROR_FILE_NOT_FOUND 2, ERROR_PATH_NOT_FOUND 3,
// ERROR_ACCESS_DENIED 5, ERROR_SHARING_VIOLATION 32, ERROR_INVALID_PARAMETER 87 and ERROR_FILENAME_EXCED_RANGE 206
// (winerror.h); the errno are ENOENT 2, EACCES 13, ENAMETOOLONG 63 (the Darwin value) and EIO 5.
public sealed class PlatformFileIdProbeTests
{
    private static int WindowsReply(string path, Span<byte> buffer)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, 5);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[8..], 77);
        return 0;
    }

    private static int MacReply(string path, Span<byte> buffer)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 40);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer[4..], 0x80000000 | 0x4 | 0x02000000);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[24..], 3);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[28..], 4);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[32..], 99);
        return 0;
    }

    [Fact(DisplayName = "Windows: a successful reply gives the id, and the path reaches the call")]
    public void Windows_reads_an_id()
    {
        string? seen = null;
        var probe = new WindowsFileIdProbe((path, buffer) =>
        {
            seen = path;
            return WindowsReply(path, buffer);
        });

        Assert.Equal(new FileId(5, 0, 77), probe.Read(@"C:\db\a.db"));
        Assert.Equal(@"C:\db\a.db", seen);
    }

    [Theory(DisplayName = "Windows: a Win32 error of one path gives no id and does not switch the probe off")]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(32)]
    [InlineData(87)]
    [InlineData(206)]
    [InlineData(-1)]
    public void Windows_error_is_per_path(int error)
    {
        var calls = 0;
        var probe = new WindowsFileIdProbe((_, _) =>
        {
            calls++;
            return error;
        });

        Assert.Null(probe.Read(@"C:\x"));
        Assert.Null(probe.Read(@"C:\y"));

        Assert.False(probe.Tripped);
        Assert.Equal(2, calls);
    }

    [Fact(DisplayName = "Windows: a reply the decoder refuses (an all-zero identifier) is a per-path none")]
    public void Windows_refused_reply_is_per_path()
    {
        var probe = new WindowsFileIdProbe((_, buffer) =>
        {
            buffer[0] = 1;
            return 0;
        });

        Assert.Null(probe.Read(@"C:\x"));
        Assert.False(probe.Tripped);
    }

    [Theory(DisplayName = "Windows: a missing library or entry point switches the probe off, with no throw and no " +
        "further call")]
    [InlineData(typeof(DllNotFoundException))]
    [InlineData(typeof(EntryPointNotFoundException))]
    public void Windows_loader_failure_trips(Type failure)
    {
        var calls = 0;
        var probe = new WindowsFileIdProbe((_, _) =>
        {
            calls++;
            throw (Exception)Activator.CreateInstance(failure)!;
        });

        Assert.Null(probe.Read(@"C:\x"));
        Assert.True(probe.Tripped);
        Assert.Null(probe.Read(@"C:\y"));

        Assert.Equal(1, calls);
    }

    [Fact(DisplayName = "macOS: a successful reply gives the id, and the path reaches the call")]
    public void Mac_reads_an_id()
    {
        string? seen = null;
        var probe = new MacFileIdProbe((path, buffer) =>
        {
            seen = path;
            return MacReply(path, buffer);
        });

        Assert.Equal(new FileId((3UL << 32) | 4, 0, 99), probe.Read("/db/a.db"));
        Assert.Equal("/db/a.db", seen);
    }

    [Theory(DisplayName = "macOS: an errno of one path gives no id and does not switch the probe off")]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(13)]
    [InlineData(63)]
    [InlineData(-1)]
    public void Mac_errno_is_per_path(int errno)
    {
        var calls = 0;
        var probe = new MacFileIdProbe((_, _) =>
        {
            calls++;
            return errno;
        });

        Assert.Null(probe.Read("/x"));
        Assert.Null(probe.Read("/y"));

        Assert.False(probe.Tripped);
        Assert.Equal(2, calls);
    }

    [Fact(DisplayName = "macOS: a reply whose set lacks the file id is a per-path none, not a trip")]
    public void Mac_missing_attribute_is_per_path()
    {
        var probe = new MacFileIdProbe((_, buffer) =>
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, 32);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[4..], 0x80000000 | 0x4);
            return 0;
        });

        Assert.Null(probe.Read("/x"));
        Assert.False(probe.Tripped);
    }

    [Fact(DisplayName = "macOS: a successful reply with a length the decoder does not know switches the probe off " +
        "for good")]
    public void Mac_unexpected_layout_trips()
    {
        var healthy = false;
        var calls = 0;
        var probe = new MacFileIdProbe((path, buffer) =>
        {
            calls++;
            if (healthy) return MacReply(path, buffer);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, 48);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[4..], 0x80000000 | 0x4 | 0x02000000);
            return 0;
        });

        Assert.Null(probe.Read("/x"));
        Assert.True(probe.Tripped);
        healthy = true;
        Assert.Null(probe.Read("/x"));

        Assert.Equal(1, calls);
    }

    [Theory(DisplayName = "macOS: a missing library or entry point switches the probe off, with no throw and no " +
        "further call")]
    [InlineData(typeof(DllNotFoundException))]
    [InlineData(typeof(EntryPointNotFoundException))]
    public void Mac_loader_failure_trips(Type failure)
    {
        var calls = 0;
        var probe = new MacFileIdProbe((_, _) =>
        {
            calls++;
            throw (Exception)Activator.CreateInstance(failure)!;
        });

        Assert.Null(probe.Read("/x"));
        Assert.True(probe.Tripped);
        Assert.Null(probe.Read("/y"));

        Assert.Equal(1, calls);
    }

    [Fact(DisplayName = "the Windows and macOS probes are active until their breaker trips")]
    public void Active_follows_the_breaker()
    {
        var windows = new WindowsFileIdProbe((_, _) => throw new EntryPointNotFoundException());
        var mac = new MacFileIdProbe((_, _) => throw new DllNotFoundException());
        var healthy = new WindowsFileIdProbe(WindowsReply);
        Assert.True(windows.Active);
        Assert.True(mac.Active);

        _ = windows.Read("/x");
        _ = mac.Read("/x");

        Assert.False(windows.Active);
        Assert.False(mac.Active);
        Assert.True(healthy.Active);
    }
}
