using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DesktopRecording.Contracts;

public enum TrackKind { Picture, Microphone, Playback }

public class RecordingSource
{
    public RecordingSource(TrackKind kind, string id, string name) => (Kind, Id, Name) = (kind, id, name);
    public TrackKind Kind { get; }
    public string Id { get; }
    public string Name { get; }
    public override string ToString() => Name;
}

// A null reason means the capability is available. The device lists belong to
// this probe and can change before the next recording starts.
public sealed class RecordingCapabilities
{
    public string? PictureError { get; }
    public string? Mp4Error { get; }
    public string? AacError { get; }
    public string? MicrophoneError { get; }
    public string? PlaybackError { get; }
    public string? ApplicationAudioError { get; }
    public IReadOnlyList<RecordingSource> Microphones { get; }
    public IReadOnlyList<RecordingSource> PlaybackDevices { get; }

    public RecordingCapabilities(string? pictureError, string? mp4Error, string? aacError,
        string? microphoneError, string? playbackError, string? applicationAudioError,
        IReadOnlyList<RecordingSource> microphones, IReadOnlyList<RecordingSource> playbackDevices)
    {
        PictureError = pictureError;
        Mp4Error = mp4Error;
        AacError = aacError;
        MicrophoneError = microphoneError;
        PlaybackError = playbackError;
        ApplicationAudioError = applicationAudioError;
        Microphones = microphones;
        PlaybackDevices = playbackDevices;
    }
}

public interface IRecordingEngine
{
    Task<RecordingCapabilities> GetCapabilitiesAsync();
    Task<RecordingSource?> PickPictureAsync();
    float GetAudioLevel(RecordingSource source);
    IRecordingSession CreateSession();
    bool HasRecoverableRecording();
    Task<string> RecoverAsync(string destination);
}

public interface IRecordingSession
{
    bool Running { get; }
    TimeSpan Elapsed { get; }
    bool Has(TrackKind kind);
    event Action<TrackKind, string>? SourceFailed;
    string PictureWarning { get; }
    Task SetSourceAsync(TrackKind kind, RecordingSource? source);
    Task PauseAsync();
    // Finishes the session. On an export error the completed segments remain recoverable.
    Task<string> StopAsync(string destination);
}
