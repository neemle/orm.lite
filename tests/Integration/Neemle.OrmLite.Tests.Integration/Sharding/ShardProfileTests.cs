using System.Diagnostics;
using System.Runtime.InteropServices;
using Neemle.OrmLite.Sqlite;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Sharding;

// The real kernel against independent observers (section 0.17): the statx primitives are cross-checked with the stat
// utility (device, inode, link count, type) and with the raw mount table (the mount id is the first field of the line
// of the mount that holds the scratch; GNU stat has no mount id field). They run on any Linux host, whatever the policy
// admits. The receipt lines are the W-x64 witness record: architecture, kernel, libc, scratch filesystem and mount id.
public sealed class ShardProfileTests(ITestOutputHelper output)
{
    private static string Stat(string format, string path)
    {
        using var stat = Process.Start(new ProcessStartInfo("stat", ["-c", format, path]) { RedirectStandardOutput
            = true })!;
        var text = stat.StandardOutput.ReadToEnd().Trim();
        stat.WaitForExit();
        Assert.Equal(0, stat.ExitCode);
        return text;
    }

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        var text = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return text;
    }

    [Fact(DisplayName = "the statx primitives agree with stat on a real directory, file, hard link, symbolic link and "
        + "absent path")]
    public void Statx_agrees_with_stat()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.False(ShardHarness.Admitted);
            return;
        }
        using var h = new ShardHarness();
        var file = h.PathOf(0);
        File.WriteAllText(file, "x");
        var alias = Path.Combine(h.Directory, "alias.db");
        Run("ln", file, alias);
        var link = Path.Combine(h.Directory, "link.db");
        File.CreateSymbolicLink(link, file);

        var regular = SqliteStatx.Stat(file)!;
        var viaLink = SqliteStatx.Stat(link)!;

        Assert.True(SqliteStatx.Stat(h.Directory)!.IsDirectory);
        Assert.True(regular.IsRegular);
        Assert.False(viaLink.IsRegular);
        Assert.Equal(0xA000, viaLink.Mode & 0xF000);
        Assert.Equal(ulong.Parse(Stat("%i", file)), regular.Inode);
        Assert.Equal(2u, regular.Links);
        Assert.Equal(uint.Parse(Stat("%h", file)), regular.Links);
        Assert.Equal("regular file", Stat("%F", file));
        Assert.Equal("symbolic link", Stat("%F", link));
        Assert.Equal(SqliteStatx.Stat(alias)!.Inode, regular.Inode);
        Assert.Null(SqliteStatx.Stat(Path.Combine(h.Directory, "absent")));
        File.WriteAllText(file + "-wal", "sidecar");
        Assert.True(SqliteStatx.Stat(file + "-wal")!.IsRegular);
        Assert.Equal("regular file", Stat("%F", file + "-wal"));
        var device = ulong.Parse(Stat("%d", file));
        Assert.Equal(((device >> 8) & 0xfff) | ((device >> 32) & ~0xfffUL), regular.DeviceMajor);
        Assert.Equal((device & 0xff) | ((device >> 12) & ~0xffUL), regular.DeviceMinor);
    }

    [Fact(DisplayName = "the statx mount id is the first field of the raw mount table line of the mount that holds the "
        + "file")]
    public void Statx_mount_id_agrees_with_the_raw_mount_table()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.False(ShardHarness.Admitted);
            return;
        }
        using var h = new ShardHarness();
        File.WriteAllText(h.PathOf(0), "x");

        var dir = SqliteStatx.Stat(h.Directory)!;
        var regular = SqliteStatx.Stat(h.PathOf(0))!;

        var mount = RawMountInfo.Of(h.Directory)!.Value;
        Assert.Equal(mount.MountId, dir.MountId);
        Assert.Equal(mount.MountId, regular.MountId);
        Assert.Equal(mount.Type, SqliteMountTable.TypeOf(File.ReadAllLines("/proc/self/mountinfo"), dir.MountId));
    }

    [Fact(DisplayName
        = "the receipt of this host: architecture, kernel, libc, scratch filesystem, mount id and the policy decision")]
    public void Receipt()
    {
        using var h = new ShardHarness();
        var host = SqliteShardHost.Current();
        var mount = RawMountInfo.Of(h.Directory);
        output.WriteLine("W-x64 receipt: machine=" + (OperatingSystem.IsLinux() ? Run("uname", "-m") : "n/a")
            + " kernel=" + (OperatingSystem.IsLinux() ? Run("uname", "-r") : "n/a")
            + " process=" + RuntimeInformation.ProcessArchitecture + " glibc=" + host.IsGlibc
            + " fs=" + (mount?.Type ?? "n/a") + " mountId=" + (mount?.MountId.ToString() ?? "n/a")
            + " admitted=" + ShardHarness.Admitted + " positive=" + h.Positive
            + " runner=" + (Environment.GetEnvironmentVariable("ImageOS") ?? "local")
            + (Environment.GetEnvironmentVariable("ImageVersion") ?? ""));
        Assert.Equal(OperatingSystem.IsLinux(), host.IsLinux);
    }

    [Fact(DisplayName
        = "a CI host the policy admits must have an ext4 scratch: the positive path is never lost to a quiet refusal")]
    public void An_admitted_ci_host_does_not_silently_route_to_the_refusal()
    {
        using var h = new ShardHarness();
        var onCi = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        if (onCi && ShardHarness.Admitted)
            Assert.True(h.Positive, "this CI host is admitted by the policy constant but its scratch is not ext4.");
        Assert.True(h.Positive || !(onCi && ShardHarness.Admitted));
    }

    [Fact(DisplayName
        = "on a host outside the profile the real probe is never reached: the same open is refused before any file " +
            "call")]
    public async Task Unadmitted_host_is_refused_up_front()
    {
        using var h = new ShardHarness();
        if (h.Positive) return;

        await h.AssertRefusedAsync();
    }
}
