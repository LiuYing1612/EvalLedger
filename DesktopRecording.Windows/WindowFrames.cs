using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Storage.Streams;

namespace DesktopRecording.Windows;

internal sealed class WindowFrames : IDisposable
{
    internal VideoSize OutputSize { get; }
    private readonly GraphicsCaptureItem item;
    private readonly IDirect3DDevice device;
    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession session;
    private global::Windows.Graphics.SizeInt32 size;
    private IBuffer? latest;
    private volatile bool closed;
    private readonly Stopwatch sinceFrame = Stopwatch.StartNew();

    internal WindowFrames(GraphicsCaptureItem item)
    {
        this.item = item;
        size = item.Size;
        OutputSize = VideoSize.ForCapture(size.Width, size.Height);
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            session = pool.CreateCaptureSession(item);
            item.Closed += ItemClosed;
            session.StartCapture();
        }
        catch
        {
            item.Closed -= ItemClosed;
            session?.Dispose();
            pool?.Dispose();
            device.Dispose();
            throw;
        }
    }
    private void ItemClosed(GraphicsCaptureItem sender, object args) => closed = true;

    internal async Task<IBuffer?> ReadAsync(Action<string> status)
    {
        if (closed) throw new InvalidOperationException("所选窗口或显示器已关闭，请重新选择画面。");
        using var frame = pool.TryGetNextFrame();
        if (frame == null)
        {
            if (sinceFrame.Elapsed.TotalSeconds > 3) status("画面暂无新帧，请检查所选窗口是否最小化。");
            if (latest == null && sinceFrame.Elapsed.TotalSeconds > 6) throw new InvalidOperationException("所选目标未提供可录制画面。");
            return latest;
        }
        var content = frame.ContentSize;
        if (content.Width <= 1 || content.Height <= 1) throw new InvalidOperationException("所选画面已不可用，可恢复窗口后重选。");
        if (content.Width != size.Width || content.Height != size.Height)
        {
            size = content;
            frame.Dispose();
            pool.Recreate(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            return latest;
        }
        // Each sample owns its buffer while the encoder consumes it asynchronously.
        var buffer = GC.AllocateUninitializedArray<byte>(OutputSize.Width * OutputSize.Height * 4).AsBuffer();
        if (content.Width == OutputSize.Width && content.Height == OutputSize.Height)
        {
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            bitmap.CopyToBuffer(buffer);
        }
        else
        {
            using var input = VideoFrame.CreateWithDirect3D11Surface(frame.Surface);
            using var canvas = new VideoFrame(BitmapPixelFormat.Bgra8, OutputSize.Width, OutputSize.Height);
            double scale = Math.Min(1, Math.Min((double)OutputSize.Width / content.Width, (double)OutputSize.Height / content.Height));
            var width = Math.Max(1, (int)Math.Round(content.Width * scale));
            var height = Math.Max(1, (int)Math.Round(content.Height * scale));
            var target = new BitmapBounds((uint)((OutputSize.Width - width) / 2), (uint)((OutputSize.Height - height) / 2),
                (uint)width, (uint)height);
            await input.CopyToAsync(canvas, new BitmapBounds(0, 0, (uint)content.Width, (uint)content.Height), target);
            canvas.SoftwareBitmap.CopyToBuffer(buffer);
        }
        latest = buffer;
        sinceFrame.Restart();
        status("");
        return latest;
    }

    public void Dispose()
    {
        item.Closed -= ItemClosed;
        session.Dispose();
        pool.Dispose();
        device.Dispose();
    }

    private static IDirect3DDevice CreateDevice()
    {
        const int bgra = 0x20;
        var result = D3D11CreateDevice(0, 1, 0, bgra, 0, 0, 7, out var native, out _, out var context);
        if (result < 0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 5, 0, bgra, 0, 0, 7, out native, out _, out context));
        nint dxgi = 0, projected = 0;
        try
        {
            var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out projected));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(projected);
        }
        finally
        {
            if (projected != 0) Marshal.Release(projected);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(context);
            Marshal.Release(native);
        }
    }
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels,
        uint count, uint sdk, out nint device, out int feature, out nint context);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
}
