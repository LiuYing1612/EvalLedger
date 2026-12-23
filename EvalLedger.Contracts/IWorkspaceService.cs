namespace EvalLedger.Contracts;

public interface IWorkspaceService
{
    Task<Identity?> SignInAsync(string account, string password);
    Task SignOutAsync();
    Task<IReadOnlyList<Project>> ProjectsAsync();
    Task<Project> SaveProjectAsync(string? id, string name);
    Task<ProjectData> LoadAsync(string id);
    Task<WorkItem> SaveWorkAsync(string project, WorkItem item, Update update);
    Task<Note> SaveNoteAsync(string project, Note note);
    Task SaveAssetAsync(string project, string snapshot, Asset asset);
}

public interface IConnectedWorkspaceService
{
    Task<Snapshot> CaptureAsync(string project, string jobId);
    Task ShareAsync(string project, string snapshot);
    Task<SyncSummary> SyncAsync(string project);
    Task<string> PreviewAssetAsync(string project, string snapshot, string path);
    Task ConfigureAsync(string project, Dictionary<string, string> values);
    Task ValidateModelAsync(string project);
}
