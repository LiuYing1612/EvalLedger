using DesktopRecording.Contracts;
using NAudio.Wave;

namespace DesktopRecording.Windows7;

internal static class Timeline
{
    private sealed class Clip(Draft.Part part)
    {
        internal readonly string Path = part.Path;
        internal readonly TrackKind Kind = part.Kind;
        internal readonly long Start = part.Start, End = checked(part.Start + part.Duration());
    }

    internal static string Export(string folder, string destination, string prefix)
    {
        var clips = Draft.Parts(folder).Select(p => new Clip(p)).ToArray();
        if (clips.Length == 0) throw new InvalidOperationException("没有可保存的已完成分段。");
        var pictures = clips.Where(c => c.Kind == TrackKind.Picture).ToArray();
        bool video = pictures.Length != 0, audio = clips.Any(c => c.Kind != TrackKind.Picture);
        long end = clips.Max(c => c.End);
        if (!Directory.Exists(destination)) throw new DirectoryNotFoundException("保存目录不存在：" + destination);
        string directory = Path.GetFullPath(destination);
        string ext = video ? ".mp4" : ".m4a";
        string name = prefix + "-" + Directory.GetCreationTime(folder).ToString("yyyyMMdd-HHmmss") + "-" + Path.GetFileName(folder).Substring(5, 8);
        string output = Path.Combine(directory, name + ext);
        string temp = Path.Combine(directory, name + "-" + Guid.NewGuid().ToString("N") + ".partial" + ext);
        try
        {
            using (var writer = new MovieWriter(temp, video, audio))
            using (var mic = new AudioTrack(clips.Where(c => c.Kind == TrackKind.Microphone).ToArray()))
            using (var playback = new AudioTrack(clips.Where(c => c.Kind == TrackKind.Playback).ToArray()))
            using (var picture = new PictureTrack(pictures))
            {
                var black = video ? MovieWriter.BlackFrame() : Array.Empty<byte>();
                const int chunk = 2048;
                var mixed = new int[chunk * 2];
                var pcm = new byte[chunk * 4];
                long videoFrame = 0, audioFrame = 0;
                long totalAudio = (long)Math.Ceiling(end * (double)MovieWriter.SampleRate / TimeSpan.TicksPerSecond);
                while (true)
                {
                    long v = video ? MovieWriter.FrameTicks(videoFrame) : long.MaxValue;
                    long a = audio && audioFrame < totalAudio ? MovieWriter.AudioTicks(audioFrame) : long.MaxValue;
                    if (v >= end && a == long.MaxValue) break;
                    if (v < end && v <= a)
                    {
                        var frame = picture.At(v) ?? black;
                        writer.Picture(frame, v, Math.Min(end, MovieWriter.FrameTicks(++videoFrame)) - v);
                    }
                    else
                    {
                        int count = (int)Math.Min(chunk, totalAudio - audioFrame);
                        Array.Clear(mixed, 0, count * 2);
                        mic.Mix(audioFrame, count, mixed);
                        playback.Mix(audioFrame, count, mixed);
                        for (int i = 0; i < count * 2; i++)
                        {
                            int sample = Math.Max(short.MinValue, Math.Min(short.MaxValue, mixed[i]));
                            pcm[i * 2] = (byte)sample;
                            pcm[i * 2 + 1] = (byte)(sample >> 8);
                        }
                        audioFrame += count;
                        writer.Audio(pcm, count * 4, a, MovieWriter.AudioTicks(audioFrame) - a);
                    }
                }
                writer.Finish();
            }
            if (File.Exists(output)) output = Path.Combine(directory, name + "-" + Guid.NewGuid().ToString("N") + ext);
            File.Move(temp, output);
            return output;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    // All cursors advance monotonically. A long recording holds at most one
    // decoder per track, including across device format changes and silent gaps.
    private sealed class PictureTrack(Clip[] clips) : IDisposable
    {
        private int index = -1;
        private MovieReader? reader;
        internal byte[]? At(long time)
        {
            while (index + 1 < clips.Length && clips[index + 1].Start <= time)
            {
                reader?.Dispose(); reader = null;
                index++;
            }
            if (index < 0 || time >= clips[index].End) return null;
            reader ??= new MovieReader(clips[index].Path);
            return reader.At(time - clips[index].Start);
        }
        public void Dispose() => reader?.Dispose();
    }

    private sealed class AudioTrack(Clip[] clips) : IDisposable
    {
        private int index;
        private WaveFileReader? file;
        private MediaFoundationResampler? converter;
        private readonly byte[] buffer = new byte[2048 * 4];
        private static long Frame(long ticks) => (long)Math.Round(ticks * (double)MovieWriter.SampleRate / TimeSpan.TicksPerSecond);

        internal void Mix(long frame, int count, int[] sum)
        {
            int offset = 0;
            while (index < clips.Length && offset < count)
            {
                var clip = clips[index];
                var at = frame + offset;
                long start = Frame(clip.Start);
                long end = Frame(index + 1 < clips.Length ? Math.Min(clip.End, clips[index + 1].Start) : clip.End);
                if (at >= end)
                {
                    Close();
                    index++;
                    continue;
                }
                if (at < start)
                {
                    offset += (int)Math.Min(count - offset, start - at);
                    continue;
                }
                if (file == null)
                {
                    file = new WaveFileReader(clip.Path);
                    if (!file.WaveFormat.Equals(MovieWriter.Pcm))
                        converter = new MediaFoundationResampler(file, MovieWriter.Pcm);
                }
                int frames = (int)Math.Min(count - offset, end - at);
                int bytes = frames * 4, read = 0;
                IWaveProvider provider = (IWaveProvider?)converter ?? file;
                while (read < bytes)
                {
                    int n = provider.Read(buffer, read, bytes - read);
                    if (n == 0) break;
                    read += n;
                }
                for (int j = 0; j < read / 2; j++)
                    sum[offset * 2 + j] += (short)(buffer[j * 2] | buffer[j * 2 + 1] << 8);
                offset += frames;
            }
        }
        private void Close()
        {
            converter?.Dispose(); converter = null;
            file?.Dispose(); file = null;
        }
        public void Dispose() => Close();
    }
}
