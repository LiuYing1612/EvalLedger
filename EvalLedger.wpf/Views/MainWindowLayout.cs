using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;

namespace EvalLedger.wpf.Views;

internal sealed class MainWindowLayout
{
    private readonly Window window;
    private readonly FrameworkElement surface;
    private readonly HwndSource source;
    private readonly Size defaultSize;
    private readonly Size minimumSize;
    private WorkspacePlacement? workspace;
    private Rect loginWorkArea;
    private bool moving, fitPending;

    private sealed record WorkspacePlacement(Rect Bounds, Rect WorkArea, WindowStyle Style, WindowChrome? Chrome);

    public MainWindowLayout(Window window, FrameworkElement surface)
    {
        this.window = window;
        this.surface = surface;
        source = (HwndSource)PresentationSource.FromVisual(window);
        defaultSize = new Size(window.Width, window.Height);
        minimumSize = new Size(window.MinWidth, window.MinHeight);
        source.AddHook(DisplayMessage);
        window.StateChanged += (_, _) => QueueFit();
    }

    public void EnterLogin()
    {
        var area = ReadWorkArea();
        workspace = new(window.RestoreBounds, area, window.WindowStyle, WindowChrome.GetWindowChrome(window));
        window.WindowState = WindowState.Normal;
        surface.Margin = default;
        window.WindowStyle = WindowStyle.None;
        const double cornerRadius = 12;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(0),
            // Without glass, WindowChrome passes this length to Win32 as the rounding ellipse's diameter.
            CornerRadius = new CornerRadius(2 * cornerRadius),
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            UseAeroCaptionButtons = false
        });
        loginWorkArea = Rect.Empty;
        FitLogin(area);
    }

    public void EnterWorkspace()
    {
        if (workspace is not { } saved)
            return;
        workspace = null;
        var area = ReadWorkArea();
        window.WindowState = WindowState.Normal;
        WindowChrome.SetWindowChrome(window, saved.Chrome);
        window.WindowStyle = saved.Style;
        window.MinWidth = Math.Min(minimumSize.Width, area.Width);
        window.MinHeight = Math.Min(minimumSize.Height, area.Height);
        var bounds = saved.Bounds;
        if (bounds.IsEmpty || saved.WorkArea != area || !area.Contains(bounds))
        {
            var desired = bounds.IsEmpty ? defaultSize : bounds.Size;
            var width = LayoutMath.Clamp(desired.Width, window.MinWidth, Math.Max(window.MinWidth, area.Width * .9));
            var height = LayoutMath.Clamp(desired.Height, window.MinHeight, Math.Max(window.MinHeight, area.Height * .9));
            bounds = Center(area, new Size(width, height));
        }
        // Windows maximizes on the monitor containing the normal window and uses these bounds for Restore.
        SetBounds(bounds);
        window.WindowState = WindowState.Maximized;
    }

    private void FitLogin(Rect area)
    {
        if (area == loginWorkArea)
            return;
        loginWorkArea = area;
        var size = new Size(.9 * Math.Min(defaultSize.Width, area.Width),
                            .9 * Math.Min(defaultSize.Height, area.Height));
        if (area.Width >= area.Height && area.Width <= defaultSize.Width && area.Height <= defaultSize.Height)
        {
            size.Width = Math.Min(size.Width, 960);
            size.Height = Math.Min(size.Height, 510);
        }
        window.MinWidth = Math.Min(minimumSize.Width, size.Width);
        window.MinHeight = Math.Min(minimumSize.Height, size.Height);
        SetBounds(Center(area, size));
    }

    private static Rect Center(Rect area, Size requested)
    {
        var width = Math.Min(area.Width, requested.Width);
        var height = Math.Min(area.Height, requested.Height);
        return new Rect(area.Left + (area.Width - width) / 2,
                        area.Top + (area.Height - height) / 2, width, height);
    }

    private void SetBounds(Rect bounds)
    {
        window.Width = bounds.Width;
        window.Height = bounds.Height;
        window.Left = bounds.Left;
        window.Top = bounds.Top;
    }

    private void FitWorkspace(Rect work)
    {
        var inset = new Thickness();
        if (window.WindowState == WindowState.Maximized)
        {
            // A maximized resizable HWND can extend beyond the work area on all four sides.
            var origin = source.CompositionTarget.TransformFromDevice.Transform(window.PointToScreen(new Point()));
            inset = new Thickness(Math.Max(0, work.Left - origin.X), Math.Max(0, work.Top - origin.Y),
                Math.Max(0, origin.X + window.ActualWidth - work.Right), Math.Max(0, origin.Y + window.ActualHeight - work.Bottom));
        }
        if (surface.Margin != inset)
            surface.Margin = inset;
    }

    private nint DisplayMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (workspace is null && window.WindowState != WindowState.Maximized && surface.Margin == default && !moving)
            return 0;
        switch (message)
        {
            case 0x0231: // WM_ENTERSIZEMOVE
                moving = true;
                return 0;
            case 0x0232: // WM_EXITSIZEMOVE
                moving = false;
                break;
            case 0x0047: // WM_WINDOWPOSCHANGED
            case 0x02E0: // WM_DPICHANGED
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x001A when wParam == 0x002F: // WM_SETTINGCHANGE, SPI_SETWORKAREA
                break;
            default:
                return 0;
        }
        QueueFit();
        return 0;
    }

    private void QueueFit()
    {
        if (moving || fitPending)
            return;
        fitPending = true;
        window.Dispatcher.InvokeAsync(() =>
        {
            fitPending = false;
            if (moving || source.IsDisposed)
                return;
            var area = ReadWorkArea();
            if (workspace != null)
                FitLogin(area);
            else
                FitWorkspace(area);
        }, DispatcherPriority.Loaded);
    }

    private Rect ReadWorkArea()
    {
        const int nearestMonitor = 2;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(source.Handle, nearestMonitor), ref info))
            return SystemParameters.WorkArea;
        var work = info.Work;
        var pixels = new Rect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
        return Rect.Transform(pixels, source.CompositionTarget.TransformFromDevice);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public int Flags; }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
