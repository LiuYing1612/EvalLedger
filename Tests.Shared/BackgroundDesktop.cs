using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopTesting;

internal static class BackgroundDesktop
{
    private const string WorkerArgument = "--smoke-desktop=";
    private static string? workerDesktop;

    public static int Run(string[] args, Func<string[], int> runApplication)
    {
        if (args.Length > 0 && args[args.Length - 1].StartsWith(WorkerArgument, StringComparison.Ordinal))
        {
            var id = Guid.ParseExact(args[args.Length - 1].Substring(WorkerArgument.Length), "N");
            string desktop = DesktopName(id);
            using var stdout = File.CreateText(LogPath(desktop, "out"));
            using var stderr = File.CreateText(LogPath(desktop, "err"));
            stdout.AutoFlush = stderr.AutoFlush = true;
            Console.SetOut(stdout);
            Console.SetError(stderr);
            try
            {
                workerDesktop = desktop;
                VerifyThreadDesktop(GetCurrentThreadId());
                Console.WriteLine("WPF test desktop: " + desktop);
                return runApplication(args.Take(args.Length - 1).ToArray());
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        var workerId = Guid.NewGuid();
        string name = DesktopName(workerId);
        const uint createWindow = 0x0002;
        nint handle = CreateDesktopW(name, 0, 0, 0, createWindow, 0);
        if (handle == 0)
        {
            Console.Error.WriteLine("无法创建隔离测试桌面：" + new Win32Exception().Message);
            return 1;
        }
        try
        {
            Console.WriteLine("Running WPF smoke tests on a private desktop.");
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name };
            // Preserve both apphost and 'dotnet Smoke.dll' invocations, including quoted arguments.
            var command = new StringBuilder(Marshal.PtrToStringUni(GetCommandLineW()) + " " + WorkerArgument + workerId.ToString("N"));
            const uint noConsoleWindow = 0x08000000;
            using var current = System.Diagnostics.Process.GetCurrentProcess();
            if (!CreateProcessW(current.MainModule!.FileName!, command, 0, 0, false, noConsoleWindow, 0, null, ref startup, out var process))
                throw new Win32Exception();
            try
            {
                if (WaitForSingleObject(process.Process, uint.MaxValue) != 0 || !GetExitCodeProcess(process.Process, out int code))
                    throw new Win32Exception();
                return code;
            }
            finally
            {
                CloseHandle(process.Thread);
                CloseHandle(process.Process);
            }
        }
        catch (Win32Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            CloseDesktop(handle);
            Relay(LogPath(name, "out"), Console.Out);
            Relay(LogPath(name, "err"), Console.Error);
        }
    }

    private static string DesktopName(Guid id) => $"EvalLedger-Smoke-{id:N}";
    public static void VerifyWindow(nint hwnd) => VerifyThreadDesktop(GetWindowThreadProcessId(hwnd, out _));

    private static void VerifyThreadDesktop(uint threadId)
    {
        const int objectName = 2;
        var name = new StringBuilder(256);
        if (threadId == 0 || !GetUserObjectInformationW(GetThreadDesktop(threadId), objectName, name,
                name.Capacity * sizeof(char), out _) || name.ToString() != workerDesktop)
            throw new InvalidOperationException("测试窗口线程未连接到指定的隔离桌面。");
    }

    private static string LogPath(string desktop, string stream) => Path.Combine(Path.GetTempPath(), $"{desktop}.{stream}");
    private static void Relay(string path, TextWriter writer)
    {
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadLines(path))
            writer.WriteLine(line);
        File.Delete(path);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved;
        public string Desktop;
        public nint Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short ShowWindow, ReservedSize;
        public nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public uint ProcessId, ThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool GetUserObjectInformationW(nint handle, int index, StringBuilder value, int length, out int needed);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCommandLineW();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string executable, StringBuilder command, nint processSecurity, nint threadSecurity,
        bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfo startup, out ProcessInfo process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(nint process, out int exitCode);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
