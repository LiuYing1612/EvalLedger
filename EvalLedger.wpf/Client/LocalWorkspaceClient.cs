using System.IO;
using System.Security.Principal;
using EvalLedger.Local;
using Kernel.Net;

namespace EvalLedger.wpf.Client;

public sealed class LocalWorkspaceClient : IPersonalWorkspaceClient
{
    private readonly string folder;
    private readonly string sid;
    private readonly Action<OperationResult>? report;
    private SqliteWorkspace? session;
    private SqliteWorkspace Store => session ?? throw new InvalidOperationException("请先进入本机工作区。");
    public string WindowsAccount { get; }
    public string SourceLabel => "本机工作区";
    public string? LoginHint => null;

    public LocalWorkspaceClient(string folder, Action<OperationResult>? report = null)
    {
        this.folder = folder;
        this.report = report;
        using var identity = WindowsIdentity.GetCurrent();
        sid = identity.User?.Value ?? throw new InvalidOperationException("无法读取当前 Windows 用户。");
        WindowsAccount = identity.Name;
    }

    public async Task<Identity?> SignInAsync(string account, string password)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User?.Value != sid || !string.Equals(account, WindowsAccount, StringComparison.OrdinalIgnoreCase)) return null;
        session = await Task.Run(() => new SqliteWorkspace(Path.Combine(folder, sid, "workspace.sqlite"), sid, WindowsAccount, report));
        return new Identity(session.Actor, "Windows 个人工作区");
    }

    public Task SignOutAsync()
    {
        session = null;
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<Project>> ProjectsAsync() => Task.Run(Store.Projects);
    public Task<Project> SaveProjectAsync(string? id, string name) => Task.Run(() => Store.SaveProject(id, name));
    public Task<ProjectData> LoadAsync(string id) => Task.Run(() => Store.Load(id));
    public Task<WorkItem> SaveWorkAsync(string project, WorkItem item, Update update) => Task.Run(() => Store.SaveWork(project, item, update));
    public Task<Note> SaveNoteAsync(string project, Note note) => Task.Run(() => Store.SaveNote(project, note));
    public Task SaveAssetAsync(string project, string snapshot, Asset asset) => Task.Run(() => Store.AddAsset(project, snapshot, asset));
    public Task<Snapshot> SaveSnapshotAsync(string project, Snapshot snapshot) => Task.Run(() => Store.SaveSnapshot(project, snapshot with { Collector = Store.Actor }));
    public Task BackupAsync(string file) => Task.Run(() => Store.Backup(file));
    public Task RestoreAsync(string file) => Task.Run(() => Store.Restore(file));
    public Task<Snapshot> ImportAsync(string project, string file) => Task.Run(() =>
    {
        using var input = File.OpenRead(file);
        return Store.ImportSnapshot(project, input);
    });
    public Task ExportAsync(string project, string snapshot, string file) => Task.Run(() =>
    {
        if (!string.Equals(Path.GetExtension(file), ".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 .json 快照文件。");
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                Store.ExportSnapshot(project, snapshot, output);
            File.Move(temp, file, overwrite: true);
        }
        finally { File.Delete(temp); }
    });
    public DocumentSource? InitialComparison(string project, int side) => null;
}
