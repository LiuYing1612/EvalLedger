using System.Diagnostics;
using System.IO;
using DesktopTesting;

namespace EvalLedger.wpf.Tests;

internal static class PackagedAppTest
{
    internal static async Task OpenPackagedAppAsync(string executable, Action<bool, string> check)
    {
        var info = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)! };
        using var app = Process.Start(info) ?? throw new IOException("无法启动发布版。");
        try
        {
            var timeout = Stopwatch.StartNew();
            while (!app.HasExited && app.MainWindowHandle == IntPtr.Zero && timeout.Elapsed.TotalSeconds < 15)
            {
                await Task.Delay(100);
                app.Refresh();
            }
            check(!app.HasExited && app.MainWindowTitle.Contains("EvalLedger"), "packaged executable opens the actual EvalLedger window");
            BackgroundDesktop.VerifyWindow(app.MainWindowHandle);
            app.CloseMainWindow();
            if (!await Task.Run(() => app.WaitForExit(8000))) throw new TimeoutException("发布版未及时关闭。");
            check(app.ExitCode == 0, "published app closes normally on the private desktop");
        }
        finally { if (!app.HasExited) app.Kill(); }
    }
}
