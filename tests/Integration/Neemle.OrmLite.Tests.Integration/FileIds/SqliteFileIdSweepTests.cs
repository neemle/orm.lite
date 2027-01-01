using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.FileIds;

// The sweep of the file-id registry over real files, every outcome for an entry in one call. The process-wide registry
// sweeps once enough files have been keyed, and what it then finds depends on which earlier tests have removed theirs,
// so the coverage of the sweep in this tier moved from run to run. This test reaches each outcome on every run.
public sealed class SqliteFileIdSweepTests
{
    [SkippableFact(DisplayName = "a sweep over real files keeps a name that still reaches its file, removes a name whose " +
        "file is gone, and leaves an entry that got another name while the old one was read")]
    public void A_sweep_judges_each_entry_of_real_files()
    {
        Skip.IfNot(OperatingSystem.IsLinux(), "the file-id read of the CI runner is the Linux one");
        using var files = new SqliteFiles();
        var kept = files.Path("kept.db");
        var gone = files.Path("gone.db");
        var before = files.Path("before.db");
        var after = files.Path("after.db");
        foreach (var path in new[] { kept, gone, before }) File.WriteAllText(path, "x");
        var probe = new HookedProbe(FileIdProbes.Current);
        var ids = new SqliteFileIds(probe);
        foreach (var path in new[] { kept, gone, before }) Assert.Equal(path, ids.Settle(path));
        File.Delete(gone);
        File.Move(before, after);
        probe.Once(before, () => Assert.Equal(after, ids.Settle(after)));

        Assert.Equal(1, ids.Sweep());

        Assert.Equal(0, ids.Sweep());
        Assert.Equal(kept, ids.Settle(kept));
        Assert.Equal(after, ids.Settle(after));
    }

    // The real read, with one action run just before the next read of one path: what another caller does meanwhile.
    private sealed class HookedProbe(IFileIdProbe real) : IFileIdProbe
    {
        private string? _path;

        private Action? _action;

        public void Once(string path, Action action) => (_path, _action) = (path, action);

        public FileId? Read(string path)
        {
            if (_action is { } action && path == _path)
            {
                _action = null;
                action();
            }
            return real.Read(path);
        }
    }
}
