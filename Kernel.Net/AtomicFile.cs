#if NETFRAMEWORK
using System.ComponentModel;
using System.Runtime.InteropServices;
#endif

namespace Kernel.Net;

public static class AtomicFile
{
    /// <summary>Commits a staged file in the destination directory, replacing any previous file.</summary>
    public static void MoveReplacing(string source, string destination)
    {
#if NETFRAMEWORK
        const uint replaceExisting = 1;
        if (!MoveFileEx(source, destination, replaceExisting))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException(error.Message, error);
        }
#else
        File.Move(source, destination, overwrite: true);
#endif
    }

#if NETFRAMEWORK
    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool MoveFileEx(string source, string destination, uint flags);
#endif
}
