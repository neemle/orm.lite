using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.FileIds;

// ORML-446 (AC1, AC2, AC6) on a real SQLite file and a real hard link made with ln: every consumer of the database key
// shares one gate across the two names. Each fact follows the order that matters (the plan's T1): the first name is
// keyed while its file does not exist, the file then comes to exist, the link is made, and only then is the second name
// used. The second name can settle to the first only through the list of names that wait for their file, so these facts
// are the real proof of that list. A bind mount needs a privilege the CI runner does not give and is not tested. The
// facts run where the file-id read exists (Linux) and are reported as skipped elsewhere.
public sealed class SqliteHardLinkGateTests
{
    // Skipped, and reported as skipped, on a host without the Linux file-id read (the reason the runner shows).
    private const string LinuxOnly = "the hard-link facts need the Linux file-id read and the ln utility of the CI runner";

    private static readonly ExclusiveRequest Request = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static OrmLiteOptions Options(string path) =>
        new() { Provider = "sqlite", Pooling = false, Path = path };

    private static Task<OrmContext> OpenAsync(OrmLiteOptions options)
    {
        SqliteProviderFactory.Register();
        return IntegrationAdmission.OpenAsync(options);
    }

    private static void Link(string existing, string name)
    {
        using var ln = Process.Start(new ProcessStartInfo("ln", [existing, name]))!;
        ln.WaitForExit();
        Assert.Equal(0, ln.ExitCode);
    }

    private static DbDataSource Source(string path) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(path), DbLaneKind.Request);

    // A source on the first name whose key is fixed before its file exists, the file created through it, and a second
    // source on a hard link of the file. The key of the first is read here, so it is the key of a missing file.
    private static async Task<(SqliteProvider Provider, DbDataSource First, DbDataSource Second)> LinkedAsync(
        SqliteFiles files, TimeSpan busy)
    {
        var provider = new SqliteProvider(busy);
        var first = Source(files.Path("a.db"));
        var key = SqliteDatabaseKey.Of(first)!;
        Assert.True(SqliteFileIds.Default.IsAwaiting(key), "the key of the first name was fixed after its file");
        await using (var create = first.CreateConnection())
        {
            await create.OpenAsync();
            await SqliteFiles.ExecAsync(create, "CREATE TABLE t (x INTEGER)");
        }
        Link(files.Path("a.db"), files.Path("b.db"));
        return (provider, first, Source(files.Path("b.db")));
    }

    private static object GateOf(OrmContext context) =>
        typeof(GatedDataSource).GetProperty("Gate", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(context.DataSource)!;

    [SkippableFact(DisplayName = "T1 an exclusive scope on one name holds back a read through a hard link of the file, as it " +
        "does a read through the same name")]
    public async Task A_scope_holds_back_a_read_on_the_hard_link()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        await using var first = await OpenAsync(Options(files.Path("a.db")));
        Link(files.Path("a.db"), files.Path("b.db"));
        await using var second = await OpenAsync(Options(files.Path("b.db")));
        await using var same = await OpenAsync(Options(files.Path("a.db")));

        var scope = await first.Maintenance.AcquireExclusiveAsync(Request).Within();
        var onLink = second.DataSource.OpenConnectionAsync().AsTask();
        var onName = same.DataSource.OpenConnectionAsync().AsTask();
        await Waits.StaysPending(onName);
        await Waits.StaysPending(onLink);
        await scope.DisposeAsync();

        await using var opened = await onLink.Within();
        await using var control = await onName.Within();
        Assert.Equal(1L, await SqliteFiles.ScalarAsync(opened, "SELECT 1"));
    }

    [SkippableFact(DisplayName = "T2a the single-writer gate of one name makes a writer on a hard link wait, and the wait " +
        "that runs out is the gate's")]
    public async Task The_writer_gate_is_shared_by_the_hard_link()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var (provider, first, second) = await LinkedAsync(files, TimeSpan.FromMilliseconds(300));
        await using var held = await provider.EnterWriteAsync(first);

        var refusal = await Assert.ThrowsAsync<SqliteException>(() => provider.EnterWriteAsync(second).AsTask());

        Assert.NotNull(held);
        Assert.True(SqliteWriterGate.IsGateWait(refusal), refusal.Message);
    }

    [SkippableFact(DisplayName = "T2b the single-writer gate of one name makes a migration unit on a hard link wait for its " +
        "lock timeout")]
    public async Task The_migration_unit_gate_is_shared_by_the_hard_link()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var (provider, first, second) = await LinkedAsync(files, TimeSpan.FromSeconds(30));
        await using var held = await provider.EnterWriteAsync(first);
        var unit = second.CreateConnection();

        var refusal = await Assert.ThrowsAsync<SqliteException>(() => provider.BeginMigrationUnitAsync(
            unit, second, new MigrationOptions(LockTimeout: TimeSpan.FromMilliseconds(300))).AsTask());

        Assert.NotNull(held);
        Assert.True(SqliteWriterGate.IsGateWait(refusal), refusal.Message);
        Assert.Contains("0.3 seconds", refusal.Message, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "T3 two contexts on two names of one file report one key and share one gate, and a context " +
        "on another file has its own")]
    public async Task The_key_and_the_gate_are_one()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        await using var first = await OpenAsync(Options(files.Path("a.db")));
        Link(files.Path("a.db"), files.Path("b.db"));
        await using var second = await OpenAsync(Options(files.Path("b.db")));
        await using var other = await OpenAsync(Options(files.Path("other.db")));

        var key = first.Provider.DatabaseKeyOf(first.DataSource);

        Assert.NotNull(key);
        Assert.Equal(key, second.Provider.DatabaseKeyOf(second.DataSource));
        Assert.NotEqual(key, other.Provider.DatabaseKeyOf(other.DataSource));
        Assert.Same(GateOf(first), GateOf(second));
        Assert.NotSame(GateOf(first), GateOf(other));
    }

    [SkippableFact(DisplayName = "one name keeps one key across the creation of its file: a source made after the file exists " +
        "reports the key of the source made before")]
    public async Task One_name_has_one_key()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), LinuxOnly);
        using var files = new SqliteFiles();
        var (provider, first, _) = await LinkedAsync(files, TimeSpan.FromSeconds(1));

        var later = Source(files.Path("a.db"));

        Assert.Equal(provider.DatabaseKeyOf(first), provider.DatabaseKeyOf(later));
    }
}
