using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

public sealed class LoginViewModel : Observable
{
    private string account = "", password = "", error = "";
    public string Account
    {
        get => account; set => Set(ref account, value);
    }
    public string Password
    {
        get => password; set => Set(ref password, value);
    }
    public string Error
    {
        get => error; private set => Set(ref error, value);
    }
    public event Action<string>? InvalidField;
    public AsyncCommand Submit
    {
        get;
    }
    public string? DemoHint
    {
        get;
    }
    public bool WindowsSignIn { get; }
    public LoginViewModel(WorkspaceViewModel workspace, Func<string> preferredProject)
    {
        DemoHint = workspace.LoginHint == null ? null : workspace.SourceLabel + "\n" + workspace.LoginHint;
        WindowsSignIn = workspace.PersonalClient != null;
        if (WindowsSignIn) Account = workspace.PersonalClient!.WindowsAccount;
        Submit = new(async () =>
        {
            Error = "";
            if (string.IsNullOrWhiteSpace(Account))
            {
                Fail("请输入账号。", "账号");
                return;
            }
            if (!WindowsSignIn && Password.Length == 0)
            {
                Fail("请输入密码。", "密码");
                return;
            }
            if (!await workspace.SignInAsync(Account.Trim(), Password, preferredProject()))
            {
                Fail("账号或密码不匹配。", "重输");
                return;
            }
            Password = "";
        }, e => Fail(e.Message, ""));
    }
    private void Fail(string message, string field)
    {
        Error = message;
        InvalidField?.Invoke(field);
    }
}
public sealed class WorkspaceViewModel(IWorkspaceClient client, IDocumentReader documents) : Observable
{
    private int generation;
    private string module = "首页";
    public Identity? User
    {
        get; private set;
    }
    public IReadOnlyList<Project> Projects { get; private set; } = [];
    public Project Current { get; private set; } = null!;
    public ProjectData Data { get; private set; } = new();
    public string SourceLabel => client.SourceLabel;
    public string? LoginHint => client.LoginHint;
    public IPersonalWorkspaceClient? PersonalClient => client as IPersonalWorkspaceClient;
    private IConnectedWorkspaceService Connected => client as IConnectedWorkspaceService ?? throw new InvalidOperationException("此操作需要在线数据源。");
    public async Task<Snapshot> SaveSnapshotAsync(Snapshot snapshot)
    {
        var project = Current.Id;
        var saved = await PersonalClient!.SaveSnapshotAsync(project,snapshot);
        await Reload(project);
        return saved;
    }
    public async Task<Snapshot> ImportAsync(string file)
    {
        var project = Current.Id;
        var saved = await PersonalClient!.ImportAsync(project, file);
        await Reload(project);
        return saved;
    }
    public string Module
    {
        get => module; private set => Set(ref module, value);
    }
    public Command Navigate => new(p => { if (p is string name) { Module = name; PageRequested?.Invoke(name); } });
    public event Action<string>? PageRequested;
    public event Action? SignedIn;
    private readonly Dictionary<string, ComparisonViewModel> comparisons = [];
    public ComparisonViewModel Comparison()
    {
        if (!comparisons.TryGetValue(Current.Id, out var state))
            comparisons[Current.Id] = state = new(documents, client.InitialComparison(Current.Id, 0), client.InitialComparison(Current.Id, 1));
        return state;
    }
    public async Task<bool> SignInAsync(string account, string password, string preferred)
    {
        var user = await client.SignInAsync(account, password);
        if (user == null)
            return false;
        var available = await client.ProjectsAsync();
        var project = available.FirstOrDefault(p => p.Id == preferred) ?? available.First();
        var data = await client.LoadAsync(project.Id);
        User = user;
        Projects = available;
        Current = project;
        Data = data;
        Module = "首页";
        Changed("");
        SignedIn?.Invoke();
        return true;
    }
    public async Task SignOutAsync()
    {
        await client.SignOutAsync();
        ++generation;
        foreach (var view in comparisons.Values)
            view.Cancel();
        comparisons.Clear();
        User = null;
        Data = new();
        Projects = [];
        Changed("");
    }
    public async Task<bool> SwitchAsync(Project next)
    {
        var id = ++generation;
        var state = await client.LoadAsync(next.Id);
        if (id != generation || User == null)
            return false;
        Current = next;
        Data = state;
        Changed(nameof(Current));
        Changed(nameof(Data));
        return true;
    }
    public async Task<Project> SaveProjectAsync(string? id, string name)
    {
        var saved = await client.SaveProjectAsync(id, name);
        Projects = await client.ProjectsAsync();
        Changed(nameof(Projects));
        return saved;
    }
    private async Task Reload(string id)
    {
        var state = await client.LoadAsync(id);
        if (User != null && Current.Id == id)
        {
            Data = state;
            Changed(nameof(Data));
        }
    }
    public async Task<WorkItem> SaveWorkAsync(WorkItem item, Update update)
    {
        string id = Current.Id;
        var saved = await client.SaveWorkAsync(id, item, update);
        await Reload(id);
        return saved;
    }
    public async Task<Note> SaveNoteAsync(Note note)
    {
        string id = Current.Id;
        var saved = await client.SaveNoteAsync(id, note);
        await Reload(id);
        return saved;
    }
    public async Task<Snapshot> CaptureAsync(string job)
    {
        string id = Current.Id;
        var saved = await Connected.CaptureAsync(id, job);
        await Reload(id);
        return saved;
    }
    public async Task AttachAsync(string snapshot, Asset asset)
    {
        string id = Current.Id;
        await client.SaveAssetAsync(id, snapshot, asset);
        await Reload(id);
    }
    public async Task ShareAsync(string snapshot)
    {
        string id = Current.Id;
        try { await Connected.ShareAsync(id, snapshot); }
        finally { await Reload(id); }
    }
    public async Task<SyncSummary> SyncAsync()
    {
        string id = Current.Id;
        try { return await Connected.SyncAsync(id); }
        finally { await Reload(id); }
    }
    public Task<string> PreviewAsync(string snapshot, string path) => Connected.PreviewAssetAsync(Current.Id, snapshot, path);
    public async Task ConfigureAsync(Dictionary<string, string> fields)
    {
        string id = Current.Id;
        await Connected.ConfigureAsync(id, fields);
        await Reload(id);
    }
    public async Task ValidateModelAsync()
    {
        string id = Current.Id;
        await Connected.ValidateModelAsync(id);
        await Reload(id);
    }
}
