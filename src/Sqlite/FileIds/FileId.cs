namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The identity of one file on one host as a platform reports it: the volume it lives on and a 128-bit file number
/// split in two halves (a platform with a 64-bit number leaves <see cref="High"/> at zero). Two names of one file give
/// equal values; the value says nothing about the path. All-zero halves are no id: a probe never returns them.
/// </summary>
internal readonly struct FileId(ulong volume, ulong high, ulong low) : IEquatable<FileId>
{
    internal ulong Volume { get; } = volume;

    internal ulong High { get; } = high;

    internal ulong Low { get; } = low;

    /// <summary>True when both halves of the file number are zero, which no file system gives to a file.</summary>
    internal bool IsNone => High == 0 && Low == 0;

    public bool Equals(FileId other) => Volume == other.Volume && High == other.High && Low == other.Low;

    public override bool Equals(object? obj) => obj is FileId other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Volume, High, Low);

    public static bool operator ==(FileId left, FileId right) => left.Equals(right);

    public static bool operator !=(FileId left, FileId right) => !left.Equals(right);

    public override string ToString() => $"{Volume:x}:{High:x}:{Low:x}";
}
