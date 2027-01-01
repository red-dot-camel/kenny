using System.Runtime.InteropServices;
using System.Text;

namespace Kenny.Core.Transfer;

/// <summary>
/// Forces the names in a folder to the disk. On Linux, flushing a file promises only its content, not that its folder
/// lists it after a power failure. .NET cannot open a folder for this.
/// </summary>
internal static class DirectoryFlush
{
    const int ReadOnly = 0;

    internal static void FlushDurably(string folder)
    {
        if (OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Durable directory flushing is not supported on Windows.");
        var handle = open(Encoding.UTF8.GetBytes(folder + '\0'), ReadOnly);
        if (handle < 0)
            throw new IOException("A folder could not be opened to flush it.", Marshal.GetLastPInvokeError());
        try
        {
            if (fsync(handle) != 0)
                throw new IOException("A folder could not be flushed.", Marshal.GetLastPInvokeError());
        }
        finally
        {
            _ = close(handle);
        }
    }

    [DllImport("libc", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    static extern int open(byte[] path, int flags);

    [DllImport("libc", SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    static extern int fsync(int handle);

    [DllImport("libc"), DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    static extern int close(int handle);
}
