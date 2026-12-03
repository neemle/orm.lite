namespace Neemle.OrmLite.Sqlite;

/// <summary>The fixed, safe reason texts of the sharding refusals: each names what was wrong and never a path, a key, a
/// parameter or a native error.</summary>
internal static class SqliteShardReasons
{
    internal const string GateWait =
        "the file's writer gate was not free within the busy timeout.";

    internal const string DirectoryReplaced =
        "the approved directory was replaced.";

    internal const string FileMissing =
        "the file does not exist; only the migration creates it.";

    internal const string FileGone =
        "the admitted file is gone.";

    internal const string FileAppeared =
        "a file appeared that this table did not create.";

    internal const string FileReplaced =
        "the admitted file was replaced.";

    internal const string CreatedMissing =
        "the created file is missing.";

    internal const string OrphanSidecar =
        "a sidecar exists without its database file.";

    internal const string NotPlain =
        "a file or sidecar is not a plain single-link file on the approved mount.";

    internal const string SharedFile =
        "two slots are one physical file.";

    internal const string RootUninspectable =
        "the root cannot be inspected.";

    internal const string DirectoryComponent =
        "a component of the approved directory is missing, a link or not a directory.";

    internal const string WrongFilesystem =
        "the approved directory is not on an admitted local filesystem.";

    internal const string NoMetadata =
        "the host cannot supply the required file metadata.";

    internal const string Uninspectable =
        "a path could not be inspected.";

    internal const string DirectoryShape =
        "the approved directory is not an absolute, normalised path.";

    internal const string LocationForm =
        "only a plain file path is admitted as a slot location.";

    internal const string OutsideDirectory =
        "the file is not directly inside the approved directory.";

    internal const string NameShape =
        "the file name is empty or is a sidecar name.";

    internal const string NameOverlap =
        "two slots share a file name or a sidecar name.";

    internal const string NoStamp =
        "the file holds no readable stamp.";

    internal const string NoStampOrHistory =
        "the file holds no readable stamp or history.";

    internal const string NeverAdopt =
        "the file exists; an existing file is never adopted.";

    internal const string StampMismatch =
        "the file's stamp does not name this set, slot, routing version and slot count.";
}
