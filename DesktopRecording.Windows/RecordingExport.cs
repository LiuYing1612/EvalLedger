using System.IO;
using DesktopRecording.Contracts;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.UI;

namespace DesktopRecording.Windows;

internal static class RecordingExport
{
    internal static async Task<string> SaveAsync(string folder, string destination, string filePrefix = "Recording")
    {
        var parts = RecordingTake.Parts(folder).ToList();
        if (parts.Count == 0) throw new InvalidOperationException("没有可保存的录制分段。");
        var composition = new MediaComposition();
        var video = parts.Where(p => p.Kind == TrackKind.Picture).ToList();
        var end = TimeSpan.Zero;
        foreach (var part in parts.Where(p => p.Kind != TrackKind.Picture))
        {
            var file = await StorageFile.GetFileFromPathAsync(part.Path);
            var track = await BackgroundAudioTrack.CreateFromFileAsync(file);
            track.Delay = part.Start;
            composition.BackgroundAudioTracks.Add(track);
            if (part.Start + track.OriginalDuration > end) end = part.Start + track.OriginalDuration;
        }
        var cursor = TimeSpan.Zero;
        VideoSize outputSize = default;
        void BlackUntil(TimeSpan time)
        {
            if (time <= cursor) return;
            composition.Clips.Add(MediaClip.CreateFromColor(Color.FromArgb(255, 0, 0, 0), time - cursor));
            cursor = time;
        }
        for (int i = 0; i < video.Count; i++)
        {
            var part = video[i];
            var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(part.Path));
            var format = clip.GetVideoEncodingProperties();
            if ((long)format.Width * format.Height > (long)outputSize.Width * outputSize.Height)
                outputSize = new VideoSize((int)format.Width, (int)format.Height);
            BlackUntil(part.Start);
            if (i + 1 < video.Count && cursor + clip.OriginalDuration > video[i + 1].Start)
                clip.TrimTimeFromEnd = cursor + clip.OriginalDuration - video[i + 1].Start;
            composition.Clips.Add(clip);
            cursor += clip.TrimmedDuration;
        }
        BlackUntil(end);
        bool hasVideo = video.Count > 0;
        string ext = hasVideo ? ".mp4" : ".m4a";
        var dest = await StorageFolder.GetFolderFromPathAsync(Path.GetFullPath(destination));
        var name = filePrefix + "-" + Directory.GetCreationTime(folder).ToString("yyyyMMdd-HHmmss") + "-" + Path.GetFileName(folder)[5..13];
        var final = Path.Combine(dest.Path, name + ext);
        var temp = await dest.CreateFileAsync(name + "-" + Guid.NewGuid().ToString("N") + ".partial" + ext,
            CreationCollisionOption.FailIfExists);
        var tempPath = temp.Path;
        try
        {
            var profile = hasVideo ? VideoEncoder.Profile(outputSize, composition.BackgroundAudioTracks.Count > 0)
                : MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
            var result = await composition.RenderToFileAsync(temp, MediaTrimmingPreference.Precise, profile);
            if (result != TranscodeFailureReason.None) throw new IOException("录制文件导出失败：" + result);
            File.Move(tempPath, final);
            return final;
        }
        finally { File.Delete(tempPath); }
    }
}
