using DesktopRecording.Contracts;
using Microsoft.Win32;

namespace DesktopRecording.Windows;

internal sealed class WindowsRecordingSession : IRecordingSession
{
    private readonly string drafts, filePrefix;
    private readonly RecordingTake take;
    private readonly SemaphoreSlim gate = new(1);
    private readonly object desktop = new();
    private int lockGeneration;
    private bool locked;
    private bool finished;
    private string pictureWarning = "";

    internal WindowsRecordingSession(string drafts, string filePrefix)
    {
        this.drafts = drafts;
        this.filePrefix = filePrefix;
        take = new RecordingTake(drafts);
        SystemEvents.SessionSwitch += DesktopChanged;
    }

    private async void DesktopChanged(object sender, SessionSwitchEventArgs change)
    {
        if (change.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        try { await SetDesktopLockedAsync(change.Reason == SessionSwitchReason.SessionLock); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError("保存锁屏前的录制分段失败：{0}", ex.Message); }
    }

    internal Task SetDesktopLockedAsync(bool value)
    {
        lock (desktop)
        {
            locked = value;
            if (value) lockGeneration++;
        }
        return value ? PauseAsync() : Task.CompletedTask;
    }

    public bool Running => take.Running;
    public TimeSpan Elapsed => take.Elapsed;
    public bool Has(TrackKind kind) => take.Has(kind);
    public string PictureWarning => Volatile.Read(ref pictureWarning);
    public event Action<TrackKind, string>? SourceFailed
    {
        add => take.SourceFailed += value;
        remove => take.SourceFailed -= value;
    }

    public async Task SetSourceAsync(TrackKind kind, RecordingSource? source)
    {
        if (source != null && source.Kind != kind) throw new ArgumentException("来源与录制通道不匹配。", nameof(source));
        int generation;
        lock (desktop)
        {
            if (locked && source != null) throw new InvalidOperationException("锁屏期间无法录制。");
            generation = lockGeneration;
        }
        await gate.WaitAsync();
        try
        {
            if (finished) throw new InvalidOperationException("录制会话已结束。");
            if (source != null && take.IsCurrent(kind, source.Id)) return;
            CaptureSource? capture = source switch
            {
                null => null,
                WindowsRecordingEngine.PictureTarget target => CaptureSource.Picture(target.Item, message => Volatile.Write(ref pictureWarning, message), target.Id),
                AudioEndpoint audio => CaptureSource.Audio(audio, kind == TrackKind.Playback),
                _ => throw new ArgumentException("请选择此录制引擎提供的来源。", nameof(source))
            };
            if (source != null && await WindowsRecordingEngine.ProbeEncoderAsync(kind == TrackKind.Picture) is string error)
                throw new InvalidOperationException(error);
            Task applying;
            lock (desktop)
            {
                if (source != null && (locked || generation != lockGeneration)) throw new InvalidOperationException("桌面已锁定，请解锁后继续录制。");
                applying = take.SetAsync(kind, capture);
            }
            await applying;
        }
        finally { gate.Release(); }
    }

    public async Task PauseAsync()
    {
        await gate.WaitAsync();
        try { if (!finished) await take.PauseAsync(); }
        finally { gate.Release(); }
    }

    public async Task<string> StopAsync(string destination)
    {
        await gate.WaitAsync();
        try
        {
            if (finished) throw new InvalidOperationException("录制会话已结束。");
            finished = true;
            SystemEvents.SessionSwitch -= DesktopChanged;
            string result;
            try
            {
                await take.PauseAsync();
                result = await RecordingExport.SaveAsync(take.DirectoryPath, destination, filePrefix);
                RecordingTake.MarkSaved(take.DirectoryPath);
            }
            finally
            {
                take.Dispose();
                if (!RecordingTake.Parts(take.DirectoryPath).Any()) RecordingTake.Clean(drafts, take.DirectoryPath);
            }
            RecordingTake.Clean(drafts, take.DirectoryPath);
            return result;
        }
        finally { gate.Release(); }
    }
}
