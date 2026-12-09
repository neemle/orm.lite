using System.Buffers.Binary;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// The Linux file-id probe over an injected native call (ORML-446, AC4): every failure kind is driven here without the
// kernel. The errno values are those of the Linux table (errno-base.h and errno.h): EPERM 1, ENOENT 2, EIO 5,
// EACCES 13, ENOTDIR 20, ENAMETOOLONG 36, ENOSYS 38, ELOOP 40. A failure of the whole mechanism switches the probe
// off for good (the breaker); a failure of one path does not.
public sealed class FileIdProbeBreakerTests
{
    private sealed class Native(LinuxFileIdProbe.Call answer)
    {
        internal int Calls { get; private set; }

        internal LinuxFileIdProbe.Call AsCall => (path, buffer) =>
        {
            Calls++;
            return answer(path, buffer);
        };
    }

    private static int Regular(string path, Span<byte> buffer)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0x101);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer[28..], 0x81A4);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer[32..], 42);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer[136..], 8);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer[140..], 1);
        return 0;
    }

    [Fact(DisplayName = "a successful call gives the id of the buffer, and the path reaches the call")]
    public void A_regular_file_has_an_id()
    {
        string? seen = null;
        var native = new Native((path, buffer) =>
        {
            seen = path;
            return Regular(path, buffer);
        });

        var id = new LinuxFileIdProbe(native.AsCall).Read("/a/b.db");

        Assert.Equal(new FileId((8UL << 32) | 1, 0, 42), id);
        Assert.Equal("/a/b.db", seen);
    }

    [Theory(DisplayName = "an errno of one path gives no id, does not throw and does not switch the probe off")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(13)]
    [InlineData(20)]
    [InlineData(36)]
    [InlineData(40)]
    public void A_per_path_errno_does_not_trip(int errno)
    {
        var native = new Native((_, _) => errno);
        var probe = new LinuxFileIdProbe(native.AsCall);

        Assert.Null(probe.Read("/x"));
        Assert.Null(probe.Read("/y"));

        Assert.False(probe.Tripped);
        Assert.Equal(2, native.Calls);
    }

    [Fact(DisplayName = "a call that succeeds but whose mask lacks the type or the inode is a per-path failure, " +
        "not a structural one")]
    public void A_masked_reply_does_not_trip()
    {
        var native = new Native((_, buffer) =>
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0x1);
            return 0;
        });
        var probe = new LinuxFileIdProbe(native.AsCall);

        Assert.Null(probe.Read("/x"));
        Assert.Null(probe.Read("/x"));

        Assert.False(probe.Tripped);
        Assert.Equal(2, native.Calls);
    }

    [Fact(DisplayName = "a kernel without statx (ENOSYS) switches the probe off: the read is null and the call is "
        + "never made again")]
    public void No_system_call_trips_and_stays_off()
    {
        var native = new Native((_, _) => 38);
        var probe = new LinuxFileIdProbe(native.AsCall);

        Assert.Null(probe.Read("/x"));
        Assert.True(probe.Tripped);
        Assert.Null(probe.Read("/y"));
        Assert.Null(probe.Read("/z"));

        Assert.Equal(1, native.Calls);
    }

    [Theory(DisplayName = "a missing library or entry point switches the probe off: null, no throw, no further call")]
    [InlineData(typeof(DllNotFoundException))]
    [InlineData(typeof(EntryPointNotFoundException))]
    public void A_loader_failure_trips_and_stays_off(Type failure)
    {
        var native = new Native((_, _) => throw (Exception)Activator.CreateInstance(failure)!);
        var probe = new LinuxFileIdProbe(native.AsCall);

        Assert.Null(probe.Read("/x"));
        Assert.True(probe.Tripped);
        Assert.Null(probe.Read("/y"));

        Assert.Equal(1, native.Calls);
    }

    [Fact(DisplayName = "after the breaker tripped, even a path the kernel could answer reads as null")]
    public void A_tripped_probe_answers_nothing()
    {
        var healthy = false;
        var native = new Native((path, buffer) => healthy ? Regular(path, buffer) : 38);
        var probe = new LinuxFileIdProbe(native.AsCall);
        Assert.Null(probe.Read("/x"));

        healthy = true;

        Assert.Null(probe.Read("/x"));
    }

    [Fact(DisplayName = "a probe that never failed answers every path, and a per-path failure between two answers " +
        "does not stop the second")]
    public void A_per_path_failure_between_answers()
    {
        var failing = false;
        var native = new Native((path, buffer) => failing ? 2 : Regular(path, buffer));
        var probe = new LinuxFileIdProbe(native.AsCall);

        var first = probe.Read("/x");
        failing = true;
        var between = probe.Read("/x");
        failing = false;
        var last = probe.Read("/x");

        Assert.NotNull(first);
        Assert.Null(between);
        Assert.Equal(first, last);
    }

    [Fact(DisplayName = "the probe is active until the breaker trips and the host that has no read is never active")]
    public void Active_follows_the_breaker()
    {
        var healthy = new LinuxFileIdProbe(new Native(Regular).AsCall);
        var failing = new LinuxFileIdProbe(new Native((_, _) => 2).AsCall);
        var gone = new LinuxFileIdProbe(new Native((_, _) => 38).AsCall);
        _ = gone.Read("/x");

        Assert.True(healthy.Active);
        _ = failing.Read("/x");
        Assert.True(failing.Active);
        Assert.False(gone.Active);
        Assert.False(NoFileIdProbe.Instance.Active);
    }

    // The native call is handed a buffer that holds nothing of an earlier read and answers success without writing: the
    // read is no id. The buffer is zeroed by the probe (raw.Clear()) and, as the project is built, by the runtime too
    // (stackalloc is zero-initialised unless SkipLocalsInit is set), so the removal of raw.Clear() alone is an
    // equivalent mutant today; this row pins the contract the clear serves, for a build that skips the init.
    [Fact(DisplayName = "a call that answers success and writes nothing reads as no id, and the buffer it is handed " +
        "holds zeros")]
    public void An_unwritten_buffer_is_no_id()
    {
        var handed = new List<byte>();
        var native = new Native((_, buffer) =>
        {
            handed.AddRange(buffer.ToArray());
            return 0;
        });

        Assert.Null(new LinuxFileIdProbe(native.AsCall).Read("/x"));

        Assert.Equal(256, handed.Count);
        Assert.All(handed, each => Assert.Equal(0, each));
    }
}
