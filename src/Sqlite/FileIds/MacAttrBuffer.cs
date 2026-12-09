using System.Buffers.Binary;

namespace Neemle.OrmLite.Sqlite;

/// <summary>What a getattrlist reply held.</summary>
internal enum MacAttrReply
{
    /// <summary>The reply carries a file id.</summary>
    Id,

    /// <summary>This path has no id: the volume does not report the file system id or the file id, or the id is zero.
    /// The next path may still have one.</summary>
    NoId,

    /// <summary>The reply is not laid out as this decoder knows: it will be so for every path.</summary>
    Unexpected,
}

/// <summary>
/// The decoder of the macOS file-id reply of <c>getattrlist(2)</c> asked for <c>ATTR_CMN_RETURNED_ATTRS</c>,
/// <c>ATTR_CMN_FSID</c> and <c>ATTR_CMN_FILEID</c>. The manual page fixes the layout: a u_int32_t that holds the length
/// of the reply including itself; then the attributes in the order the page lists them, each aligned to four bytes,
/// the returned-attributes set first (an <c>attribute_set_t</c> of five u_int32_t, sys/attr.h), then the file system
/// id (an <c>fsid_t</c> of two int32_t, sys/_types/_fsid_t.h), then the file id (a u_int64_t). That is 4 + 20 + 8 + 8 =
/// 40 bytes: the set at 4, the fsid at 24 and the file id at 32. A volume that does not report an attribute leaves it
/// out of the set and out of the reply, so the set is read first and the reply is trusted only when it says that both
/// were returned and the length is the one this layout needs. Both macOS CPU families are little-endian. It is a pure
/// function over the buffer.
/// </summary>
internal static class MacAttrBuffer
{
    /// <summary>The size of the reply for the three attributes: length, set, fsid and file id.</summary>
    internal const int Length = 40;

    /// <summary>ATTR_CMN_FSID, a bit of the common attribute group: sys/attr.h line 411 of MacOSX26.sdk and 404 of
    /// MacOSX15.sdk, the same value.</summary>
    internal const uint FsId = 0x00000004;

    /// <summary>ATTR_CMN_FILEID, a bit of the common attribute group: sys/attr.h line 445 of MacOSX26.sdk and 438 of
    /// MacOSX15.sdk, the same value.</summary>
    internal const uint FileIdBit = 0x02000000;

    /// <summary>ATTR_CMN_RETURNED_ATTRS, a bit of the common attribute group: sys/attr.h line 456 of MacOSX26.sdk and 449
    /// of MacOSX15.sdk, the same value.</summary>
    internal const uint ReturnedAttrs = 0x80000000;

    /// <summary>Decodes the reply: the id (the volume is the two halves of the fsid, the file number the file id) or
    /// why there is none.</summary>
    internal static MacAttrReply Decode(ReadOnlySpan<byte> raw, out FileId id)
    {
        id = default;
        if (raw.Length < Length) return MacAttrReply.Unexpected;
        var returned = BinaryPrimitives.ReadUInt32LittleEndian(raw[4..]);
        if ((returned & (FsId | FileIdBit)) != (FsId | FileIdBit)) return MacAttrReply.NoId;
        if (BinaryPrimitives.ReadUInt32LittleEndian(raw) != Length) return MacAttrReply.Unexpected;
        var volume = ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(raw[24..]) << 32)
            | BinaryPrimitives.ReadUInt32LittleEndian(raw[28..]);
        id = new FileId(volume, 0, BinaryPrimitives.ReadUInt64LittleEndian(raw[32..]));
        return id.IsNone ? MacAttrReply.NoId : MacAttrReply.Id;
    }
}
