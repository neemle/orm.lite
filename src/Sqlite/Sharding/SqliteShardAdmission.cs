namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The physical admission of a layout, done on metadata alone BEFORE any SQLite call: the profile, the approved
/// directory (absolute, every component a real directory, on the admitted filesystem), each slot's file and its
/// sidecars (regular, one link, same mount) and the identity of every existing file. The identities are frozen, and
/// each later acquisition checks the current path against them again.
/// </summary>
internal sealed class SqliteShardAdmission
{
    private readonly ISqliteShardProbe _probe;

    private readonly string _directory;

    private ShardFileStat _frozen = null!;

    private SqliteShardAdmission(ISqliteShardProbe probe, string directory, IReadOnlyList<SqliteShardFile> files)
    {
        _probe = probe;
        _directory = directory;
        Files = files;
    }

    internal IReadOnlyList<SqliteShardFile> Files { get; }

    internal static SqliteShardAdmission Admit(ISqliteShardProbe probe, ShardSnapshot snapshot)
    {
        if (!SqliteShardProfile.Admits(probe.Host))
            throw new ShardingRefusedException(ShardingRefusalKind.UnsupportedProfile, "admission",
                "this host is outside the admitted file-identity profile; no file was touched.");
        var directory = SqliteShardPaths.Directory(snapshot.ApprovedDirectory);
        var files = snapshot.Locations.Select(l => SqliteShardPaths.File(l, directory)).ToList();
        SqliteShardPaths.RefuseOverlaps(files);
        var admission = new SqliteShardAdmission(probe, directory, files);
        admission._frozen = admission.ValidateDirectory();
        foreach (var file in files) admission.Identify(file);
        admission.RefuseSharedIdentities();
        return admission;
    }

    /// <summary>The check run immediately before each acquisition: the directory and the file are still the admitted
    /// ones. Returns the file's current metadata, or throws; an absent file is never opened.</summary>
    internal ShardFileStat Acquire(SqliteShardFile file)
    {
        var directory = ValidateDirectory();
        if (!directory.SameEntry(_frozen))
            throw Refused(ShardingRefusalKind.IdentityMismatch, SqliteShardReasons.DirectoryReplaced, null);
        return Present(file) ?? throw Refused(
            ShardingRefusalKind.UnavailableShard, SqliteShardReasons.FileMissing, file.ShardId);
    }

    /// <summary>The metadata of the file now, or null when it is absent; for an absent file no sidecar may
    /// exist.</summary>
    internal ShardFileStat? Present(SqliteShardFile file)
    {
        var stat = StatOf(file.Path);
        CheckSidecars(file, stat is not null);
        if (stat is null)
            return file.Identity is null ? null : throw Refused(
                ShardingRefusalKind.IdentityMismatch, SqliteShardReasons.FileGone, file.ShardId);
        RequirePlain(stat, file);
        if (file.Identity is null)
            throw Refused(ShardingRefusalKind.IdentityMismatch, SqliteShardReasons.FileAppeared, file.ShardId);
        return file.Identity.SameEntry(stat)
            ? stat
            : throw Refused(ShardingRefusalKind.IdentityMismatch, SqliteShardReasons.FileReplaced, file.ShardId);
    }

    /// <summary>Records the identity of a file this table has just created exclusively.</summary>
    internal void Adopt(SqliteShardFile file)
    {
        var stat = StatOf(file.Path) ?? throw Refused(
            ShardingRefusalKind.UnavailableShard, SqliteShardReasons.CreatedMissing, file.ShardId);
        RequirePlain(stat, file);
        file.Identity = stat;
        RefuseSharedIdentities();
    }

    private void Identify(SqliteShardFile file)
    {
        var stat = StatOf(file.Path);
        CheckSidecars(file, stat is not null);
        if (stat is null) return;
        RequirePlain(stat, file);
        file.Identity = stat;
    }

    // A sidecar of a file that does not exist is unexpected, and one that exists must be as plain as the file itself.
    private void CheckSidecars(SqliteShardFile file, bool fileExists)
    {
        foreach (var suffix in SqliteShardPaths.Sidecars)
        {
            if (StatOf(file.Path + suffix) is not { } sidecar) continue;
            if (!fileExists)
                throw Refused(ShardingRefusalKind.UnsafeLocation, SqliteShardReasons.OrphanSidecar, file.ShardId);
            RequirePlain(sidecar, file);
        }
    }

    private void RequirePlain(ShardFileStat stat, SqliteShardFile file)
    {
        if (!stat.IsRegular || stat.Links != 1 || stat.MountId != _frozen.MountId)
            throw Refused(ShardingRefusalKind.UnsafeLocation,
                SqliteShardReasons.NotPlain, file.ShardId);
    }

    private void RefuseSharedIdentities()
    {
        var seen = new List<(ShardFileStat Stat, SqliteShardFile File)>();
        foreach (var file in Files.Where(f => f.Identity is not null))
        {
            if (seen.Any(s => s.Stat.SameEntry(file.Identity!)))
                throw Refused(ShardingRefusalKind.UnsafeLocation, SqliteShardReasons.SharedFile, file.ShardId);
            seen.Add((file.Identity!, file));
        }
    }

    private ShardFileStat ValidateDirectory()
    {
        var stat = StatOf("/") ?? throw Refused(ShardingRefusalKind.UnsafeLocation,
            SqliteShardReasons.RootUninspectable, null);
        var current = "";
        foreach (var segment in _directory.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + segment;
            stat = StatOf(current);
            if (stat is null || !stat.IsDirectory)
                throw Refused(ShardingRefusalKind.UnsafeLocation,
                    SqliteShardReasons.DirectoryComponent, null);
        }
        var filesystem = Guard(() => SqliteMountTable.TypeOf(_probe.MountInfo(), stat.MountId));
        return filesystem == SqliteShardProfile.Filesystem
            ? stat
            : throw Refused(ShardingRefusalKind.UnsupportedProfile,
                SqliteShardReasons.WrongFilesystem, null);
    }

    private ShardFileStat? StatOf(string path) => Guard(() => _probe.Stat(path));

    private static T Guard<T>(Func<T> probe)
    {
        try
        {
            return probe();
        }
        catch (NotSupportedException)
        {
            throw Refused(ShardingRefusalKind.UnsupportedProfile, SqliteShardReasons.NoMetadata, null);
        }
        catch (IOException)
        {
            throw Refused(ShardingRefusalKind.UnsafeLocation, SqliteShardReasons.Uninspectable, null);
        }
    }

    private static ShardingRefusedException Refused(ShardingRefusalKind kind, string reason, string? shardId) =>
        new(kind, "admission", reason, shardId);
}
