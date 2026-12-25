using System.Runtime.InteropServices;
using NAudio.MediaFoundation;
using NAudio.Wave;
using static NAudio.MediaFoundation.MediaFoundationAttributes;

namespace DesktopRecording.Windows7;

internal sealed class MovieWriter : IDisposable
{
    internal const int Width = 1280, Height = 720, Fps = 15, SampleRate = 48000;
    internal static readonly WaveFormat Pcm = new(SampleRate, 16, 2);
    internal static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
    internal static readonly Guid Nv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    internal static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid Aac = new("00001610-0000-0010-8000-00aa00389b71");
    private static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly object StartupLock = new();
    private readonly IMFSinkWriter writer;
    private readonly int videoIndex, audioIndex;

    internal static void StartMediaFoundation()
    {
        lock (StartupLock) MediaFoundationApi.Startup();
    }

    internal MovieWriter(string path, bool video, bool audio)
    {
        StartMediaFoundation();
        var attrs = MediaFoundationApi.CreateAttributes(1);
        try
        {
            attrs.SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, 1);
            MediaFoundationInterop.MFCreateSinkWriterFromURL(path, null, attrs, out writer);
        }
        finally { Marshal.ReleaseComObject(attrs); }
        try
        {
            if (video) videoIndex = Add(VideoType(H264), VideoType(Nv12));
            if (audio)
            {
                var aac = MediaFoundationEncoder.SelectMediaType(Aac, Pcm, 128000)
                    ?? throw new InvalidOperationException("系统未提供 48 kHz 双声道 AAC 编码器。");
                audioIndex = Add(aac.MediaFoundationObject, MediaFoundationApi.CreateMediaTypeFromWaveFormat(Pcm));
            }
            writer.BeginWriting();
        }
        catch { Marshal.ReleaseComObject(writer); throw; }
    }

    private int Add(IMFMediaType output, IMFMediaType input)
    {
        try
        {
            writer.AddStream(output, out int index);
            writer.SetInputMediaType(index, input, null);
            return index;
        }
        finally { Marshal.ReleaseComObject(input); Marshal.ReleaseComObject(output); }
    }

    private static IMFMediaType VideoType(Guid subtype)
    {
        var type = MediaFoundationApi.CreateMediaType();
        type.SetGUID(MF_MT_MAJOR_TYPE, Video);
        type.SetGUID(MF_MT_SUBTYPE, subtype);
        type.SetUINT64(FrameSize, ((long)Width << 32) | Height);
        type.SetUINT64(FrameRate, ((long)Fps << 32) | 1L);
        type.SetUINT64(PixelAspect, (1L << 32) | 1L);
        type.SetUINT32(Interlace, 2); // MFVideoInterlace_Progressive
        if (subtype == H264) type.SetUINT32(MF_MT_AVG_BITRATE, 3000000);
        return type;
    }

    internal static long FrameTicks(long index) => index * TimeSpan.TicksPerSecond / Fps;
    internal static long AudioTicks(long frames) => frames * TimeSpan.TicksPerSecond / SampleRate;

    internal void Picture(byte[] nv12, long time, long duration) => Write(videoIndex, nv12, nv12.Length, time, duration);
    internal void Audio(byte[] pcm, int count, long time, long duration) => Write(audioIndex, pcm, count, time, duration);
    private void Write(int stream, byte[] bytes, int count, long time, long duration)
    {
        var buffer = MediaFoundationApi.CreateMemoryBuffer(count);
        try
        {
            buffer.Lock(out var address, out _, out _);
            try { Marshal.Copy(bytes, 0, address, count); }
            finally { buffer.Unlock(); }
            buffer.SetCurrentLength(count);
            var sample = MediaFoundationApi.CreateSample();
            try
            {
                sample.AddBuffer(buffer);
                sample.SetSampleTime(time);
                sample.SetSampleDuration(duration);
                writer.WriteSample(stream, sample);
            }
            finally { Marshal.ReleaseComObject(sample); }
        }
        finally { Marshal.ReleaseComObject(buffer); }
    }
    internal void Finish() => writer.DoFinalize();
    public void Dispose() => Marshal.ReleaseComObject(writer);

    internal static string? Probe(bool video)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (video ? ".mp4" : ".m4a"));
        try
        {
            using var writer = new MovieWriter(path, video, !video);
            if (video) writer.Picture(BlackFrame(), 0, FrameTicks(1));
            else writer.Audio(new byte[8192], 8192, 0, AudioTicks(2048));
            writer.Finish();
            return null;
        }
        catch (Exception ex) { return (video ? "H.264/MP4" : "AAC/M4A") + " 系统编码不可用：" + ex.Message; }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    internal static byte[] BlackFrame()
    {
        var pixels = new byte[Width * Height * 3 / 2];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i < Width * Height ? (byte)16 : (byte)128;
        return pixels;
    }
}

// Request NV12 directly from the H.264 decoder. The capture format has fixed,
// macroblock-aligned dimensions and needs no Win8 video processing attributes.
internal sealed class MovieReader : IDisposable
{
    private const int VideoStream = -4, MediaSource = -1;
    private readonly IMFSourceReader reader;
    internal long Duration { get; }
    internal byte[]? Frame { get; private set; }
    private byte[]? next;
    private long nextTime;
    private bool eof;

    internal MovieReader(string path)
    {
        MovieWriter.StartMediaFoundation();
        MediaFoundationInterop.MFCreateSourceReaderFromURL(path, null, out reader);
        try
        {
            var prop = Marshal.AllocCoTaskMem(24);
            try
            {
                Marshal.WriteInt16(prop, 0);
                Marshal.ThrowExceptionForHR(reader.GetPresentationAttribute(MediaSource, MF_PD_DURATION, prop));
                if (Marshal.ReadInt16(prop) != (short)VarEnum.VT_UI8) throw new InvalidDataException("缺少视频时长。");
                Duration = Marshal.ReadInt64(prop, 8);
            }
            finally { Marshal.FreeCoTaskMem(prop); }
            var type = MediaFoundationApi.CreateMediaType();
            try
            {
                type.SetGUID(MF_MT_MAJOR_TYPE, MovieWriter.Video);
                type.SetGUID(MF_MT_SUBTYPE, MovieWriter.Nv12);
                reader.SetCurrentMediaType(VideoStream, IntPtr.Zero, type);
            }
            finally { Marshal.ReleaseComObject(type); }
        }
        catch { Marshal.ReleaseComObject(reader); throw; }
    }

    internal byte[]? At(long time)
    {
        while (!eof && (next == null || nextTime <= time))
        {
            if (next != null) { var old = Frame; Frame = next; next = old; }
            while (true)
            {
                reader.ReadSample(VideoStream, 0, out _, out var flags, out var stamp, out var sample);
                if (flags.HasFlag(MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ERROR))
                    throw new InvalidDataException("无法解码录制视频。");
                if (sample == null)
                {
                    if (flags.HasFlag(MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM)) { eof = true; break; }
                    continue;
                }
                try
                {
                    sample.ConvertToContiguousBuffer(out var buffer);
                    try
                    {
                        buffer.Lock(out var pointer, out _, out int count);
                        try
                        {
                            int size = MovieWriter.Width * MovieWriter.Height * 3 / 2;
                            if (count != size) throw new InvalidDataException("录制视频分段尺寸无效。");
                            if (next == null) next = new byte[size];
                            Marshal.Copy(pointer, next, 0, size);
                        }
                        finally { buffer.Unlock(); }
                    }
                    finally { Marshal.ReleaseComObject(buffer); }
                }
                finally { Marshal.ReleaseComObject(sample); }
                nextTime = (long)stamp;
                break;
            }
        }
        return Frame;
    }
    public void Dispose() => Marshal.ReleaseComObject(reader);
}
