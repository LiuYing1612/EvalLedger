using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DesktopRecording.Contracts;

namespace DesktopRecording.Windows7;

internal sealed class PictureTarget : RecordingSource
{
    private readonly IntPtr handle;
    private readonly uint pid, thread;
    private readonly string? monitor;
    private static readonly SemaphoreSlim printSlots = new(4);
    internal bool IsMonitor => monitor != null;

    private PictureTarget(IntPtr handle, uint pid, uint thread, string? monitor, string name)
        : base(TrackKind.Picture, monitor == null ? $"window-{handle}-{pid}-{thread}" : $"screen-{handle}-{monitor}", name)
    {
        this.handle = handle;
        this.pid = pid;
        this.thread = thread;
        this.monitor = monitor;
    }

    internal static PictureTarget Window(IntPtr hwnd, string title)
    {
        var tid = GetWindowThreadProcessId(hwnd, out uint process);
        if (tid == 0) throw new InvalidOperationException("所选窗口已关闭。");
        return new PictureTarget(hwnd, process, tid, null, title);
    }

    internal static List<PictureTarget> List(bool monitors, IntPtr owner)
    {
        var result = new List<PictureTarget>();
        if (monitors)
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                var info = Info(h);
                if (info != null) result.Add(new PictureTarget(h, 0, 0, info.DeviceName,
                    $"显示器 {info.DeviceName}  ({info.Rect.Right - info.Rect.Left} × {info.Rect.Bottom - info.Rect.Top})"));
                return true;
            }, IntPtr.Zero);
        }
        else
        {
            EnumWindows((h, _) =>
            {
                if (h == owner || h == GetShellWindow() || !IsWindowVisible(h)) return true;
                int length = GetWindowTextLength(h);
                if (length <= 0) return true;
                var title = new StringBuilder(length + 1);
                if (GetWindowText(h, title, title.Capacity) == 0) return true;
                var tid = GetWindowThreadProcessId(h, out var process);
                if (tid != 0)
                {
                    string application = "PID " + process;
                    try { using var app = Process.GetProcessById((int)process); application = app.ProcessName; }
                    catch (ArgumentException) { return true; }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { return true; }
                    result.Add(new PictureTarget(h, process, tid, null, application + "  —  " + title));
                }
                return true;
            }, IntPtr.Zero);
        }
        return result;
    }

    private static MonitorInfo? Info(IntPtr handle)
    {
        var info = new MonitorInfo();
        info.Size = Marshal.SizeOf(info);
        return GetMonitorInfo(handle, info) ? info : null;
    }

    internal byte[] Read(CancellationToken stop, Action<string> status)
    {
        if (monitor != null)
        {
            if (Info(handle)?.DeviceName != monitor) throw new IOException("所选显示器已断开，请重新选择。");
            using var frame = Canvas();
            using (var g = Graphics.FromImage(frame))
            {
                var screen = CreateDC("DISPLAY", monitor, null, IntPtr.Zero);
                if (screen == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开所选显示器。");
                try
                {
                    var width = GetDeviceCaps(screen, 8);
                    var height = GetDeviceCaps(screen, 10);
                    var rect = Fit(width, height);
                    var dest = g.GetHdc();
                    try
                    {
                        SetStretchBltMode(dest, 3); // COLORONCOLOR
                        if (!StretchBlt(dest, rect.X, rect.Y, rect.Width, rect.Height, screen, 0, 0, width, height,
                            0x40CC0020)) throw new Win32Exception(Marshal.GetLastWin32Error(), "所选显示器捕获失败。");
                    }
                    finally { g.ReleaseHdc(dest); }
                }
                finally { DeleteDC(screen); }
            }
            status("");
            return ConvertFrame(frame, out _);
        }

        if (!printSlots.Wait(0)) throw new IOException("窗口未响应，请稍后重新选择。");
        // PrintWindow is synchronous and executes the selected application's drawing
        // code. Bound outstanding calls so a hung target cannot block Pause or Stop.
        var capture = Task.Run(() =>
        {
            try { return Print(); }
            finally { printSlots.Release(); }
        });
        try
        {
            try
            {
                if (!capture.Wait(2500, stop)) throw new IOException("所选窗口未响应绘制请求，请重新选择画面。");
            }
            catch (AggregateException) { capture.GetAwaiter().GetResult(); throw; }
            stop.ThrowIfCancellationRequested();
            var data = capture.GetAwaiter().GetResult();
            status(data.Item2 ? "所选窗口返回黑色画面，部分 GPU 或受保护的窗口无法录制。" : "");
            return data.Item1;
        }
        finally
        {
            if (capture.IsCompleted) capture.Dispose();
            else _ = capture.ContinueWith(t => { _ = t.Exception; t.Dispose(); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private Tuple<byte[], bool> Print()
    {
        uint tid = GetWindowThreadProcessId(handle, out uint currentPid);
        if (tid != thread || currentPid != pid || !IsWindowVisible(handle))
            throw new IOException("所选窗口已关闭或隐藏，请重新选择画面。");
        if (IsIconic(handle)) throw new IOException("所选窗口已最小化，恢复后可重新选择。");
        if (GetWindowDisplayAffinity(handle, out uint affinity) && affinity != 0)
            throw new IOException("所选窗口受显示保护。");
        if (IsHungAppWindow(handle)) throw new IOException("所选窗口未响应。");
        if (!GetWindowRect(handle, out var rect)) throw new IOException("无法读取所选窗口尺寸。");
        int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        if (w < 2 || h < 2 || (long)w * h > 32000000) throw new IOException("所选窗口的尺寸无法捕获。");
        using var native = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(native))
        {
            var dc = g.GetHdc();
            try
            {
                if (!PrintWindow(handle, dc, 0)) throw new IOException("所选应用未提供可录制的窗口画面。");
                if (GetWindowThreadProcessId(handle, out currentPid) != thread || currentPid != pid)
                    throw new IOException("所选窗口已关闭，请重新选择画面。");
            }
            finally { g.ReleaseHdc(dc); }
        }
        using var frame = Canvas();
        using (var g = Graphics.FromImage(frame))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(native, Fit(w, h), 0, 0, w, h, GraphicsUnit.Pixel);
        }
        var nv12 = ConvertFrame(frame, out var black);
        return Tuple.Create(nv12, black);
    }

    private static Bitmap Canvas() => new(MovieWriter.Width, MovieWriter.Height, PixelFormat.Format32bppRgb);

    private static Rectangle Fit(int w, int h)
    {
        if (w <= 0 || h <= 0) throw new IOException("所选画面尺寸无效。");
        double scale = Math.Min((double)MovieWriter.Width / w, (double)MovieWriter.Height / h);
        int width = Math.Max(1, (int)(w * scale)), height = Math.Max(1, (int)(h * scale));
        return new Rectangle((MovieWriter.Width - width) / 2, (MovieWriter.Height - height) / 2, width, height);
    }

    // The Win7 H.264 MFT accepts NV12. Convert the top-down GDI bitmap to BT.601
    // studio-range luma and interleaved, 2x2-subsampled chroma.
    internal static unsafe byte[] ConvertFrame(Bitmap frame, out bool black)
    {
        int width = frame.Width, height = frame.Height;
        var output = new byte[width * height * 3 / 2];
        var bits = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        int bright = 0;
        try
        {
            for (int y = 0; y < height; y += 2)
            {
                byte* first = (byte*)bits.Scan0 + y * bits.Stride;
                byte* second = first + bits.Stride;
                int chroma = width * height + y / 2 * width;
                int luma = y * width;
                for (int x = 0; x < width; x += 2, first += 8, second += 8)
                {
                    int r = 0, g = 0, b = 0;
                    for (int row = 0; row < 2; row++)
                    {
                        byte* p = row == 0 ? first : second;
                        for (int col = 0; col < 2; col++, p += 4)
                        {
                            int value = (66 * p[2] + 129 * p[1] + 25 * p[0] + 128) >> 8;
                            output[luma + row * width + x + col] = (byte)(value + 16);
                            if (value > 10) bright++;
                            r += p[2]; g += p[1]; b += p[0];
                        }
                    }
                    output[chroma + x] = (byte)(((-38 * r - 74 * g + 112 * b + 512) >> 10) + 128);
                    output[chroma + x + 1] = (byte)(((112 * r - 94 * g - 18 * b + 512) >> 10) + 128);
                }
            }
        }
        finally { frame.UnlockBits(bits); }
        black = bright < 16;
        return output;
    }

    internal void Record(string path, long origin, CancellationToken stop, Action<string> status)
    {
        using var writer = new MovieWriter(path, true, false);
        byte[]? last = null;
        long stamp = 0;
        long Now() => (long)((Stopwatch.GetTimestamp() - origin) * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var next = Read(stop, status);
                long time = Now();
                if (last != null) writer.Picture(last, stamp, Math.Max(1, time - stamp));
                stamp = last == null ? 0 : time;
                last = next;
                var wait = time + MovieWriter.FrameTicks(1) - Now();
                if (wait > 0) stop.WaitHandle.WaitOne(TimeSpan.FromTicks(wait));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            if (last != null)
            {
                writer.Picture(last, stamp, Math.Max(1, Now() - stamp));
                writer.Finish();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class MonitorInfo
    {
        public int Size;
        public Rect Rect, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName = "";
    }

    private delegate bool WindowProc(IntPtr hwnd, IntPtr param);
    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr param);
    [DllImport("user32")] private static extern bool EnumWindows(WindowProc proc, IntPtr param);
    [DllImport("user32")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr rect, MonitorProc proc, IntPtr param);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, [In, Out] MonitorInfo info);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int count);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] private static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32")] private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("gdi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDC(string driver, string device, string? output, IntPtr init);
    [DllImport("gdi32")] private static extern bool DeleteDC(IntPtr handle);
    [DllImport("gdi32")] private static extern int GetDeviceCaps(IntPtr handle, int index);
    [DllImport("gdi32")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32", SetLastError = true)] private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h,
        IntPtr source, int sx, int sy, int sw, int sh, uint rop);
}
