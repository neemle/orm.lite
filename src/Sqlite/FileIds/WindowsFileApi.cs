using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The two kernel32 calls of the Windows file-id read, source-generated (no runtime marshalling stub, no pointer in this
/// code: the buffer is a span). No Windows SDK header is on the build machine, so every value is taken from two
/// independent sources that agree: Microsoft Learn (CreateFileW of fileapi.h; GetFileInformationByHandleEx, FILE_ID_INFO
/// and FILE_INFO_BY_HANDLE_CLASS of winbase.h and minwinbase.h) and the mingw-w64 headers (minwinbase.h, winnt.h and
/// fileapi.h of mingw-w64-headers/include, read in December 2026 from the project mirror). CreateFileW is called with
/// <c>dwDesiredAccess</c> 0, which the page says queries metadata without access to the file; share mode READ, WRITE and
/// DELETE (winnt.h FILE_SHARE_READ 0x1, FILE_SHARE_WRITE 0x2, FILE_SHARE_DELETE 0x4), so that the open never conflicts
/// with a handle held by this or another process; OPEN_EXISTING (fileapi.h, 3); no reparse-point flag, so that a link is
/// followed. GetFileInformationByHandleEx is then called with <c>FileIdInfo</c>, the 19th member of the enumeration
/// (counted in both sources, and 0x12 in the table of the function's page). The reply is the FILE_ID_INFO of 24 bytes
/// (a ULONGLONG and a FILE_ID_128 of sixteen BYTE, in both sources). The handle is closed on every path. Nothing here
/// ran on Windows.
/// </summary>
internal static partial class WindowsFileApi
{
    private const uint ShareReadWriteDelete = 0x1 | 0x2 | 0x4;

    private const uint OpenExisting = 3;

    private const int FileIdInfo = 0x12;

    private const nint InvalidHandle = -1;

    // The Win32 error to report when a call failed and left no error (it cannot be 0, which means success).
    private const int NoError = -1;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16,
        SetLastError = true)]
    private static partial nint CreateFile(string name, uint access, uint share, nint security, uint disposition,
        uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(nint handle, int information, Span<byte> buffer,
        uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary>One zero-access open of the path and one FileIdInfo read into the buffer: 0 when it filled the buffer,
    /// else the Win32 error. A missing library or entry point is the exception of the loader.</summary>
    internal static int Query(string path, Span<byte> buffer)
    {
        var handle = CreateFile(path, 0, ShareReadWriteDelete, 0, OpenExisting, 0, 0);
        if (handle == InvalidHandle) return Failed();
        try
        {
            return GetFileInformationByHandleEx(handle, FileIdInfo, buffer, (uint)buffer.Length) ? 0 : Failed();
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static int Failed()
    {
        var error = Marshal.GetLastPInvokeError();
        return error == 0 ? NoError : error;
    }
}
