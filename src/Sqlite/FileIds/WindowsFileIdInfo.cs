using System.Buffers.Binary;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The decoder of the Windows file-id reply: the 24-byte FILE_ID_INFO that <c>GetFileInformationByHandleEx</c> fills for
/// the information class <c>FileIdInfo</c> (Microsoft Learn, FILE_ID_INFO of winbase.h): the volume serial number as a
/// ULONGLONG at 0 and the 128-bit file identifier (FILE_ID_128, sixteen bytes) at 8. The pair identifies one file on one
/// computer. The sixteen bytes are kept as two little-endian halves (the first eight are <see cref="FileId.Low"/>, the
/// last eight <see cref="FileId.High"/>): the split only has to be the same for every read, since the file id is never
/// shown or ordered. Windows runs on little-endian CPUs only. It is a pure function over the buffer.
/// </summary>
internal static class WindowsFileIdInfo
{
    /// <summary>The size of FILE_ID_INFO: 8 bytes of volume serial number and 16 of file identifier.</summary>
    internal const int Length = 24;

    /// <summary>The id of a reply, or null when the buffer is not exactly <see cref="Length"/> bytes or both halves of
    /// the file identifier are zero (no file has the identifier zero).</summary>
    internal static FileId? Decode(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != Length) return null;
        var id = new FileId(
            BinaryPrimitives.ReadUInt64LittleEndian(raw), BinaryPrimitives.ReadUInt64LittleEndian(raw[16..]),
            BinaryPrimitives.ReadUInt64LittleEndian(raw[8..]));
        return id.IsNone ? null : id;
    }
}
