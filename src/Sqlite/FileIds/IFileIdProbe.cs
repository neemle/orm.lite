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
    /// is not a regular file, the platform gives no id, or the read failed in any way. It never throws.
    /// </summary>
    FileId? Read(string path);
}
