namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The seam between the file-id registry and the platform: the identity of the file a path reaches. It is narrower than
/// <see cref="ISqliteShardProbe"/>, which carries the host, the mount table and a mount-id-strict stat for the sharding
/// admission; a test supplies fixed answers, so the registry rules run on any host and the real answers run only where
/// the platform has them.
/// </summary>
internal interface IFileIdProbe
{
    /// <summary>
    /// The identity of the file the path reaches, or null for the path key of today: the file does not exist, the entry
    /// is not a regular file (the Linux read refuses it; the macOS read gives an id to a directory too, which no database
    /// path names), the platform gives no id, or the read failed in any way. It never throws.
    /// </summary>
    FileId? Read(string path);

    /// <summary>
    /// Whether this probe can still tell one file from another: false for the probe of a host that has no read and for
    /// a probe that its breaker switched off. A name that no probe can read is not worth listing as waiting for its
    /// file (no read will ever find it), so the registry lists a name only while the probe is active.
    /// </summary>
    bool Active => true;
}
