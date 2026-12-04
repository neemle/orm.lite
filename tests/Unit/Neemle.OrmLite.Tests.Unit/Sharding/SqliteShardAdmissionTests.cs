using System.Runtime.InteropServices;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-04, SEC-133-01: the physical admission refuses before any SQLite call. The kernel is a double, so
// each refusal is a plain case here; what the real kernel answers is proven in the Integration tier on a Linux ext4
// directory.
public sealed class SqliteShardAdmissionTests
{
    private static ShardSnapshot Snapshot(string directory = "/scratch", params string[] paths)
    {
        var files = paths.Length == 0 ? ["/scratch/a.db", "/scratch/b.db"] : paths;
        var locations = files.Select((p, i) => new ShardLocation(i, "sqlite", p, null, null)).ToList();
        return new ShardSnapshot(Guid.Parse("11111111-2222-3333-4444-555555555555"), 1, directory, "sqlite", locations);
    }

    private static ShardingRefusedException Refused(ISqliteShardProbe probe, ShardSnapshot snapshot) =>
        Assert.Throws<ShardingRefusedException>(() => SqliteShardAdmission.Admit(probe, snapshot));

    [Fact(DisplayName = "two absent files in an ext4 directory are admitted, with no identity yet")]
    public void Absent_files_are_admitted()
    {
        var admission = SqliteShardAdmission.Admit(FakeShardProbe.With(), Snapshot());

        Assert.All(admission.Files, f => Assert.Null(f.Identity));
        Assert.Equal(["/scratch/a.db", "/scratch/b.db"], admission.Files.Select(f => f.Path));
    }

    [Fact(DisplayName = "existing plain single-link files are identified")]
    public void Existing_files_are_identified()
    {
        var admission = SqliteShardAdmission.Admit(FakeShardProbe.With("/scratch/a.db", "/scratch/b.db"), Snapshot());

        Assert.Equal([100UL, 101UL], admission.Files.Select(f => f.Identity!.Inode));
    }

    public static IEnumerable<object[]> Hosts() =>
    [
        [false, Architecture.Arm64, true, true, true],
        [true, Architecture.X86, true, false, true],
        [true, Architecture.Arm64, false, true, true],
        [true, Architecture.Arm64, true, true, false],
        [true, Architecture.Arm, true, false, true],
        [true, Architecture.RiscV64, true, true, true],
        [true, Architecture.S390x, false, true, true],
        [true, Architecture.Wasm, true, false, false],
    ];

    [Theory(DisplayName = "a host outside the admitted profile is UnsupportedProfile and no path is looked at")]
    [MemberData(nameof(Hosts))]
    public void Unadmitted_hosts_refuse_before_any_call(
        bool linux, Architecture architecture, bool littleEndian, bool is64, bool glibc)
    {
        var probe = FakeShardProbe.With();
        probe.Host = new SqliteShardHost(linux, architecture, littleEndian, is64, glibc);

        var refusal = Refused(probe, Snapshot());

        Assert.Equal(ShardingRefusalKind.UnsupportedProfile, refusal.Kind);
        Assert.Empty(probe.Statted);
        Assert.DoesNotContain("arm64", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("x64", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory(DisplayName = "arm64 and x64 on 64-bit little-endian glibc Linux are admitted; musl, 32-bit, big-endian "
        + "and other systems are not")]
    [InlineData(true, Architecture.Arm64, true, true, true, true)]
    [InlineData(true, Architecture.X64, true, true, true, true)]
    [InlineData(true, Architecture.X64, true, true, false, false)]
    [InlineData(true, Architecture.X64, false, true, true, false)]
    [InlineData(true, Architecture.X64, true, false, true, false)]
    [InlineData(false, Architecture.X64, true, true, true, false)]
    public void The_policy_constant_decides_the_architectures(
        bool linux, Architecture architecture, bool littleEndian, bool is64, bool glibc, bool admitted)
    {
        var host = new SqliteShardHost(linux, architecture, littleEndian, is64, glibc);

        Assert.Equal(admitted, SqliteShardProfile.Admits(host));
    }

    [Fact(DisplayName = "a directory that is not on ext4 is UnsupportedProfile")]
    public void Other_filesystems_refuse()
    {
        foreach (var type in new[] { "overlay", "tmpfs", "virtiofs", "xfs", "ext3" })
        {
            var probe = FakeShardProbe.With();
            probe.Mounts[0] = "10 1 254:1 / /scratch rw - " + type + " none rw";
            Assert.Equal(ShardingRefusalKind.UnsupportedProfile, Refused(probe, Snapshot()).Kind);
        }
    }

    [Fact(DisplayName = "a mount id without a mount-table line is refused, never guessed")]
    public void Unknown_mount_refuses()
    {
        var probe = FakeShardProbe.With();
        probe.Mounts.Clear();

        Assert.Equal(ShardingRefusalKind.UnsupportedProfile, Refused(probe, Snapshot()).Kind);
    }

    [Theory(DisplayName = "a relative, non-normalised or empty approved directory is UnsafeLocation")]
    [InlineData("scratch")]
    [InlineData("/scratch/../scratch")]
    [InlineData("/scratch/./x")]
    [InlineData("")]
    public void Directory_shape_is_checked(string directory)
    {
        var probe = FakeShardProbe.With();

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(probe, Snapshot(directory)).Kind);
    }

    [Fact(DisplayName = "a symbolic link or a file as a component of the directory is UnsafeLocation")]
    public void Link_components_refuse()
    {
        var asLink = FakeShardProbe.With();
        asLink.Entries["/scratch"] = new ShardFileStat(FakeShardProbe.Link, 1, 2, 254, 1, 10);
        var asFile = FakeShardProbe.With();
        asFile.Entries["/scratch"] = FakeShardProbe.Reg(2, 10);
        var missing = FakeShardProbe.With();
        missing.Entries.Remove("/scratch");

        foreach (var probe in new[] { asLink, asFile, missing })
            Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(probe, Snapshot()).Kind);
    }

    [Fact(DisplayName
        = "a connection string, a URL, an empty path, a file outside the directory or a sidecar name is " +
            "UnsafeLocation")]
    public void Location_forms_are_checked()
    {
        var probe = FakeShardProbe.With();
        var snapshot = Snapshot();
        ShardSnapshot With(ShardLocation bad) => snapshot with { Locations = [snapshot.Locations[0], bad] };
        var forms = new[]
        {
            new ShardLocation(1, "sqlite", "/scratch/b.db", "Data Source=/scratch/b.db", null),
            new ShardLocation(1, "sqlite", null, null, "sqlite:///scratch/b.db"),
            new ShardLocation(1, "sqlite", "", null, null),
            new ShardLocation(1, "sqlite", "/other/b.db", null, null),
            new ShardLocation(1, "sqlite", "/scratch/sub/b.db", null, null),
            new ShardLocation(1, "sqlite", "/scratch/b.db-wal", null, null),
            new ShardLocation(1, "sqlite", "/scratch/b.db-journal", null, null),
            new ShardLocation(1, "sqlite", "/scratch/", null, null),
        };
        foreach (var form in forms)
            Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(probe, With(form)).Kind);
    }

    [Fact(DisplayName = "two slots with one name, or one slot named as another's sidecar, are UnsafeLocation")]
    public void Overlapping_names_refuse()
    {
        var probe = FakeShardProbe.With();
        var same = Snapshot("/scratch", "/scratch/a.db", "/scratch/a.db");
        var sidecar = Snapshot("/scratch", "/scratch/a.db", "/scratch/a.db-wal");

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(probe, same).Kind);
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(probe, sidecar).Kind);
    }

    [Fact(DisplayName = "a hard-link alias (link count 2) or two slots that are one inode is UnsafeLocation")]
    public void Aliases_refuse()
    {
        var linked = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db");
        linked.Entries["/scratch/b.db"] = FakeShardProbe.Reg(101, 10, links: 2);
        var shared = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db");
        shared.Entries["/scratch/b.db"] = shared.Entries["/scratch/a.db"];

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(linked, Snapshot()).Kind);
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(shared, Snapshot()).Kind);
    }

    [Fact(DisplayName = "a database file that is a link or on another mount is UnsafeLocation")]
    public void File_kind_and_mount_are_checked()
    {
        var link = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db");
        link.Entries["/scratch/a.db"] = new ShardFileStat(FakeShardProbe.Link, 1, 100, 254, 1, 10);
        var mount = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db");
        mount.Entries["/scratch/a.db"] = FakeShardProbe.Reg(100, 99);

        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(link, Snapshot()).Kind);
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(mount, Snapshot()).Kind);
    }

    [Fact(DisplayName
        = "an existing sidecar must be a plain single-link file, and one without its database is unexpected")]
    public void Sidecars_are_checked()
    {
        var plain = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db", "/scratch/a.db-wal");
        var aliased = FakeShardProbe.With("/scratch/a.db", "/scratch/b.db");
        aliased.Entries["/scratch/a.db-shm"] = FakeShardProbe.Reg(500, 10, links: 2);
        var orphan = FakeShardProbe.With("/scratch/b.db", "/scratch/a.db-wal");

        Assert.NotNull(SqliteShardAdmission.Admit(plain, Snapshot()));
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(aliased, Snapshot()).Kind);
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(orphan, Snapshot()).Kind);
    }

    [Fact(DisplayName
        = "metadata the host cannot supply is UnsupportedProfile and an uninspectable path UnsafeLocation")]
    public void Probe_failures_map_to_refusals()
    {
        Assert.Equal(ShardingRefusalKind.UnsupportedProfile,
            Refused(new ThrowingProbe(new NotSupportedException()), Snapshot()).Kind);
        Assert.Equal(ShardingRefusalKind.UnsafeLocation, Refused(new ThrowingProbe(new IOException()),
            Snapshot()).Kind);
    }

    [Fact(DisplayName
        = "acquiring an absent file is UnavailableShard, a replaced one IdentityMismatch, a vanished one too")]
    public void Acquisition_rechecks_the_identity()
    {
        var probe = FakeShardProbe.With("/scratch/a.db");
        var admission = SqliteShardAdmission.Admit(probe, Snapshot());
        var present = admission.Files[0];
        var absent = admission.Files[1];

        Assert.Equal(ShardingRefusalKind.UnavailableShard,
            Assert.Throws<ShardingRefusedException>(() => admission.Acquire(absent)).Kind);
        Assert.NotNull(admission.Acquire(present));

        probe.Entries["/scratch/a.db"] = FakeShardProbe.Reg(777, 10);
        Assert.Equal(ShardingRefusalKind.IdentityMismatch,
            Assert.Throws<ShardingRefusedException>(() => admission.Acquire(present)).Kind);

        probe.Entries.Remove("/scratch/a.db");
        Assert.Equal(ShardingRefusalKind.IdentityMismatch,
            Assert.Throws<ShardingRefusedException>(() => admission.Acquire(present)).Kind);
    }

    [Fact(DisplayName
        = "a file that appears for a slot admitted as absent is IdentityMismatch, and the directory itself is " +
            "rechecked")]
    public void Appearing_file_and_replaced_directory_refuse()
    {
        var probe = FakeShardProbe.With();
        var admission = SqliteShardAdmission.Admit(probe, Snapshot());
        probe.Entries["/scratch/a.db"] = FakeShardProbe.Reg(900, 10);

        Assert.Equal(ShardingRefusalKind.IdentityMismatch,
            Assert.Throws<ShardingRefusedException>(() => admission.Present(admission.Files[0])).Kind);

        probe.Entries.Remove("/scratch/a.db");
        probe.Entries["/scratch"] = FakeShardProbe.Dir(55, 10);
        Assert.Equal(ShardingRefusalKind.IdentityMismatch,
            Assert.Throws<ShardingRefusedException>(() => admission.Acquire(admission.Files[0])).Kind);
    }

    [Fact(DisplayName = "no message names a path, a directory or an inode")]
    public void Messages_carry_no_path()
    {
        var probe = FakeShardProbe.With();
        probe.Entries["/scratch"] = FakeShardProbe.Reg(2, 10);

        var message = Refused(probe, Snapshot()).Message;

        Assert.DoesNotContain("/scratch", message);
    }

    private sealed class ThrowingProbe(Exception failure) : ISqliteShardProbe
    {
        public SqliteShardHost Host => new(true, Architecture.Arm64, true, true, true);

        public ShardFileStat? Stat(string path) => throw failure;

        public IReadOnlyList<string> MountInfo() => [];
    }
}
