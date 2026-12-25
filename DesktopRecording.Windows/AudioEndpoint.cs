using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DesktopRecording.Contracts;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DesktopRecording.Windows;

internal sealed class AudioEndpoint(TrackKind kind, string id, string name) : RecordingSource(kind, id, name)
{
    internal static List<AudioEndpoint> List(DataFlow direction)
    {
        using var devices = new MMDeviceEnumerator();
        var result = new List<AudioEndpoint>();
        foreach (var device in devices.EnumerateAudioEndPoints(direction, DeviceState.Active))
        {
            using (device) result.Add(new(direction == DataFlow.Capture ? TrackKind.Microphone : TrackKind.Playback, device.ID, device.FriendlyName));
        }
        return result;
    }

    internal float Peak()
    {
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDevice(Id);
        return device.AudioMeterInformation.MasterPeakValue;
    }

    // WASAPI timestamps are QPC in 100 ns units, including gaps where a silent
    // render endpoint sends no loopback packets.
    internal Task RecordAsync(string path, bool loopback, long origin, CancellationToken stop) =>
        Task.Run(() =>
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDevice(Id);
            using var client = device.AudioClient;
            var format = client.MixFormat;
            client.Initialize(AudioClientShareMode.Shared, loopback ? AudioClientStreamFlags.Loopback : AudioClientStreamFlags.None,
                1_000_000, 0, format, Guid.Empty);
            using var writer = new WaveFileWriter(path, format);
            var capture = client.AudioCaptureClient;
            var zeros = new byte[format.BlockAlign * 1024];
            var packet = Array.Empty<byte>();
            long written = 0;
            void Silence(long frames)
            {
                while (frames > 0)
                {
                    var count = (int)Math.Min(1024, frames);
                    writer.Write(zeros, 0, count * format.BlockAlign);
                    frames -= count;
                    written += count;
                }
            }
            long FrameAt(long ticks) => (long)Math.Round(ticks * (double)format.SampleRate / TimeSpan.TicksPerSecond);
            static long QpcTicks(long timestamp) => (long)(timestamp * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
            long ElapsedTicks() => QpcTicks(Stopwatch.GetTimestamp() - origin);
            var startTicks = QpcTicks(origin);
            var deviceCheck = Stopwatch.StartNew();
            client.Start();
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    if (deviceCheck.Elapsed.TotalSeconds >= 1)
                    {
                        if (device.State != DeviceState.Active) throw new IOException("所选音频设备已断开。");
                        deviceCheck.Restart();
                    }
                    while (capture.GetNextPacketSize() > 0)
                    {
                        var buffer = capture.GetBuffer(out var frames, out var flags, out _, out var timestamp);
                        try
                        {
                            var expected = flags.HasFlag(AudioClientBufferFlags.TimestampError) ? written :
                                Math.Min(FrameAt(timestamp - startTicks), FrameAt(ElapsedTicks()));
                            // Small packet jitter does not insert or discard individual samples.
                            if (Math.Abs(expected - written) < format.SampleRate / 500) expected = written;
                            Silence(expected - written);
                            int skip = (int)Math.Min(frames, Math.Max(0L, written - expected));
                            int remaining = frames - skip;
                            if (flags.HasFlag(AudioClientBufferFlags.Silent)) Silence(remaining);
                            else if (remaining > 0)
                            {
                                int bytes = remaining * format.BlockAlign;
                                if (packet.Length < bytes) packet = new byte[bytes];
                                Marshal.Copy(buffer + skip * format.BlockAlign, packet, 0, bytes);
                                writer.Write(packet, 0, bytes);
                                written += remaining;
                            }
                        }
                        finally { capture.ReleaseBuffer(frames); }
                    }
                    stop.WaitHandle.WaitOne(8);
                }
                Silence(FrameAt(ElapsedTicks()) - written);
            }
            finally { client.Stop(); }
        });
}
