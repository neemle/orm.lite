using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The getattrlist call of the macOS file-id read, source-generated (no runtime marshalling stub, no pointer in this
/// code: the request is a ref to a blittable struct and the buffer a span). It does not use <c>stat</c>, whose 64-bit
/// inode layout is chosen by a renamed symbol. The values are read from the macOS SDK headers (sys/attr.h, identical in
/// MacOSX15, MacOSX15.4 and MacOSX26): <c>struct attrlist</c> of a u_short bitmapcount, a u_int16_t reserved and five
/// attrgroup_t (u_int32_t) groups, bitmapcount ATTR_BIT_MAP_COUNT (5), and the common-group bits that
/// <see cref="MacAttrBuffer"/> names. The options are 0: no <c>FSOPT_NOFOLLOW</c>, so a link is followed, as the
/// canonical name already is. The library is <c>libSystem</c>, which the loader resolves to the system library; a wrong
/// name is a DllNotFoundException, which switches the probe off and keeps the path key, never a wrong id. Nothing here
/// ran on macOS in CI.
/// </summary>
internal static partial class MacFileApi
{
    // ATTR_BIT_MAP_COUNT: sys/attr.h line 91 of MacOSX26.sdk and 88 of MacOSX15.sdk.
    private const ushort BitMapCount = 5;

    [StructLayout(LayoutKind.Sequential)]
    internal struct AttrList
    {
        internal ushort BitmapCount;

        internal ushort Reserved;

        internal uint CommonAttr;

        internal uint VolAttr;

        internal uint DirAttr;

        internal uint FileAttr;

        internal uint ForkAttr;
    }

    [LibraryImport("libSystem", EntryPoint = "getattrlist", StringMarshalling = StringMarshalling.Utf8,
        SetLastError = true)]
    private static partial int GetAttrList(string path, ref AttrList request, Span<byte> buffer, nuint size,
        nuint options);

    /// <summary>One getattrlist of the path into the buffer: 0 when it filled the buffer, else the errno. A missing
    /// library or entry point is the exception of the loader.</summary>
    internal static int Query(string path, Span<byte> buffer)
    {
        var request = new AttrList
        {
            BitmapCount = BitMapCount,
            CommonAttr = MacAttrBuffer.ReturnedAttrs | MacAttrBuffer.FsId | MacAttrBuffer.FileIdBit,
        };
        if (GetAttrList(path, ref request, buffer, (nuint)buffer.Length, 0) == 0) return 0;
        var errno = Marshal.GetLastPInvokeError();
        return errno == 0 ? -1 : errno;
    }
}
