namespace EvalLedger.wpf.Client;

public interface IPersonalWorkspaceClient : IWorkspaceClient
{
    string WindowsAccount { get; }
    Task BackupAsync(string file);
    Task RestoreAsync(string file);
    Task<Snapshot> ImportAsync(string project, string file);
    Task ExportAsync(string project, string snapshot, string file);
    Task<Snapshot> SaveSnapshotAsync(string project, Snapshot snapshot);
}

public interface IWorkspaceClient : IWorkspaceService
{
    string SourceLabel
    {
        get;
    }
    string? LoginHint
    {
        get;
    }
    DocumentSource? InitialComparison(string project, int side);
}
