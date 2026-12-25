using System.IO;
using System.Text.Json;

namespace EvalLedger.wpf.Client;

public sealed class DemoWorkspaceClient : IWorkspaceClient, IConnectedWorkspaceService
{
    private sealed class Store
    {
        public List<Project> Projects { get; init; } = [];
        public Dictionary<string, ProjectData> Data { get; init; } = [];
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly string file;
    private readonly JsonElement fixture;
    private readonly Catalog catalog;

    public DemoWorkspaceClient(string folder)
    {
        file = Path.Combine(folder, "demo-workspace-v1.json");
        using var stream = typeof(DemoWorkspaceClient).Assembly.GetManifestResourceStream(typeof(DemoWorkspaceClient), "DemoFixtures.json")
            ?? throw new InvalidOperationException("程序集中缺少内置演示数据 DemoFixtures.json。");
        using var parsed = JsonDocument.Parse(stream);
        fixture = parsed.RootElement.Clone();
        catalog = fixture.GetProperty("catalog").Deserialize<Catalog>(Json)!;
    }

    public string SourceLabel => "本地演示";
    public string LoginHint => "账号  demo\n密码  EvalDemo123";
    public Task<Identity?> SignInAsync(string account, string password) =>
        Task.FromResult<Identity?>(account == "demo" && password == "EvalDemo123" ? new Identity("周宁", "模型研发组") : null);
    public Task SignOutAsync() => Task.CompletedTask;

    private Store Seed()
    {
        var store = new Store();
        foreach (var p in new[] { new Project("api", "接口回归评测"), new Project("swe", "DeepSWE 评测") })
        {
            store.Projects.Add(p);
            var data = new ProjectData();
            store.Data.Add(p.Id, data);
            foreach (var row in fixture.GetProperty("snapshots").EnumerateArray())
            {
                var snapshot = row.Deserialize<Snapshot>(Json)!;
                if (!row.TryGetProperty("collector", out _)) snapshot = snapshot with { Collector = "周宁" };
                if ((snapshot.Profile == "hurl" ? "api" : "swe") == p.Id)
                    data.Snapshots.Add(snapshot);
            }
            foreach (var row in fixture.GetProperty("work").EnumerateArray().Where(x => x.GetProperty("project").GetString() == p.Id))
                data.Work.Add(row.Deserialize<WorkItem>(Json)!);
            foreach (var row in fixture.GetProperty("notes").EnumerateArray().Where(x => x.GetProperty("project").GetString() == p.Id))
                data.Notes.Add(row.Deserialize<Note>(Json)!);
        }
        return store;
    }

    private Store Read() => File.Exists(file) ? JsonSerializer.Deserialize<Store>(File.ReadAllText(file), Json)
        ?? throw new InvalidDataException("演示工作区为空。") : Seed();

    // Serialize read/modify/replace across application instances. Readers only see complete files.
    private Task<T> Change<T>(Func<Store, T> action) => Task.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var gate = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var store = Read();
        var result = action(store);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(store, Json));
        Kernel.Net.AtomicFile.MoveReplacing(temp, file);
        return result;
    });

    public Task<IReadOnlyList<Project>> ProjectsAsync() => Task.Run<IReadOnlyList<Project>>(() => Read().Projects);
    public Task<ProjectData> LoadAsync(string id) => Task.Run(() =>
    {
        var data = Read().Data[id];
        if (id == "api")
            data.Catalog = catalog;
        if (id == "swe")
            data.Announcements = fixture.GetProperty("announcements").Deserialize<FeedEntry[]>(Json)!;
        foreach (var snapshot in data.Snapshots)
            for (int i = 0; i < snapshot.Assets.Count; i++)
            {
                var asset = snapshot.Assets[i];
                var issue = data.Configuration.GetValueOrDefault("网络状态") == "离线" ? "离线 · 此产物未缓存" :
                    (data.Configuration.GetValueOrDefault("演示场景"), asset.Key) switch
                    {
                        ("缺少报告读取权限", "report") => "缺少报告读取权限",
                        ("报告尚未生成", "report") => "报告尚未生成",
                        ("结果集原路径失效", "result") => "原路径已失效",
                        _ => ""
                    };
                snapshot.Assets[i] = asset with
                {
                    Status = issue
                };
            }
        return data;
    });
    public Task<Project> SaveProjectAsync(string? id, string name) => Change(store =>
    {
        name = name.Trim();
        if (name.Length == 0)
            throw new ArgumentException("请输入项目名称。");
        if (store.Projects.Any(p => p.Id != id && string.Equals(p.Name.Normalize(), name.Normalize(), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("项目名称已存在。");
        var project = new Project(id ?? Guid.NewGuid().ToString("N"), name);
        if (id is null)
        {
            store.Projects.Add(project);
            store.Data.Add(project.Id, new());
        }
        else
            store.Projects[store.Projects.FindIndex(p => p.Id == id)] = project;
        return project;
    });
    public Task<WorkItem> SaveWorkAsync(string project, WorkItem item, Update update) => Change(store =>
    {
        var list = store.Data[project].Work;
        var old = list.FindIndex(x => x.Id == item.Id);
        if (old >= 0 && !list[old].Updates.SequenceEqual(item.Updates))
            throw new InvalidOperationException("工作项已有新进展，请重新打开后再保存。");
        var number = old >= 0 ? list[old].Number : store.Data.Values.SelectMany(p => p.Work).Select(x => x.Number).DefaultIfEmpty(1000).Max() + 1;
        var saved = item with
        {
            Number = number,
            Updates = [.. item.Updates, update]
        };
        if (old >= 0)
            list[old] = saved;
        else
            list.Add(saved);
        return saved;
    });
    public Task<Note> SaveNoteAsync(string project, Note note) => Change(store =>
    {
        var list = store.Data[project].Notes;
        var index = list.FindIndex(x => x.Id == note.Id);
        if (index >= 0)
            list[index] = note;
        else
            list.Add(note);
        return note;
    });
    public Task<Snapshot> CaptureAsync(string project, string jobId) => Change(store =>
    {
        var data = store.Data[project];
        if (data.Configuration.GetValueOrDefault("网络状态") == "离线")
            throw new InvalidOperationException("离线演示中可查看已保存的快照。");
        if (data.Configuration.GetValueOrDefault("演示场景") == "远端 Job 已清理")
            throw new InvalidOperationException("演示作业已清理，可从历史快照查看产物地址。");
        var template = fixture.GetProperty("snapshots").EnumerateArray().Select(x => x.Deserialize<Snapshot>(Json)!)
            .FirstOrDefault(x => x.JobId == jobId.Trim()) ?? throw new ArgumentException("本地演示中没有这个作业 ID。");
        var saved = template with
        {
            Id = "demo-" + Guid.NewGuid().ToString("N").Substring(0, 12),
            At = DateTimeOffset.Now,
            Collector = "周宁"
        };
        if (data.Configuration.GetValueOrDefault("Batch 账号") is { Length: > 0 } batch)
            saved.Evaluation.Job["batchAccount"] = JsonSerializer.SerializeToElement(batch);
        var storage = data.Configuration.GetValueOrDefault("存储账号", "example");
        var container = data.Configuration.GetValueOrDefault("容器", "evaluations");
        saved = saved with
        {
            Assets = saved.Assets.Select(a => a with { Path = a.Path.Replace("https://example.blob.invalid/evaluations/", $"https://{storage}.blob.core.windows.net/{container}/") }).ToList()
        };
        data.Snapshots.Insert(0, saved);
        return saved;
    });
    public Task SaveAssetAsync(string project, string snapshot, Asset asset) => Change(store =>
    {
        if (!Uri.TryCreate(asset.Path, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || System.Web.HttpUtility.ParseQueryString(uri.Query).AllKeys.Any(k => string.Equals(k, "sig", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("请输入不含访问凭据的 HTTPS 产物地址，可保留版本标识。");
        var assets = store.Data[project].Snapshots.Single(s => s.Id == snapshot).Assets;
        if (assets.Any(a => a.Path == asset.Path))
            throw new ArgumentException("此路径已关联。");
        assets.Add(asset);
        return true;
    });
    public Task ShareAsync(string project, string snapshot) => Change(store =>
    {
        var list = store.Data[project].Snapshots;
        var index = list.FindIndex(s => s.Id == snapshot);
        var configuration = store.Data[project].Configuration;
        var interrupted = configuration.GetValueOrDefault("网络状态") == "离线" || configuration.GetValueOrDefault("演示场景") == "共享上传中断";
        list[index] = list[index] with
        {
            Share = interrupted ? "待同步" : "已登记演示共享"
        };
        return true;
    });
    public Task ConfigureAsync(string project, Dictionary<string, string> values) => Change(store =>
    {
        foreach (var (key, value) in values)
            store.Data[project].Configuration[key] = value;
        return true;
    });
    public Task<SyncSummary> SyncAsync(string project) => Change(store =>
    {
        var data = store.Data[project];
        int updated = 0;
        if (data.Configuration.GetValueOrDefault("网络状态") != "离线" && data.Configuration.GetValueOrDefault("演示场景") != "共享上传中断")
        {
            for (int i = 0; i < data.Snapshots.Count; i++)
            if (data.Snapshots[i].Share == "待同步")
            {
                data.Snapshots[i] = data.Snapshots[i] with
                {
                    Share = "已登记演示共享"
                };
                updated++;
            }
        }
        return new SyncSummary(data.Snapshots.Count(s => s.Share == "已登记演示共享"), data.Snapshots.Count(s => s.Share == "待同步"), updated);
    });
    public async Task<string> PreviewAssetAsync(string project, string snapshot, string path)
    {
        var s = (await LoadAsync(project)).Snapshots.Single(x => x.Id == snapshot);
        var asset = s.Assets.Single(a => a.Path == path);
        if (asset.Status != "")
            throw new InvalidOperationException(asset.Status);
        return asset.Key switch
        {
            "dataset" => JsonSerializer.Serialize(new { dataset = s.Evaluation.Dataset, total = s.Total, location = asset.Path }, new JsonSerializerOptions { WriteIndented = true }),
            "result" => string.Join("\n", s.Evaluation.Models.Select(m => JsonSerializer.Serialize(new { model = m.Model, effort = m.Effort, pass = m.Pass, fail = m.Fail, infra = m.Infra, unknown = m.Unknown }))),
            "report" => $"{s.Title}\n\n模型通过率 {Snapshot.Rate(s.Passed, s.Scored)}（{s.Passed} / {s.Scored} 有效评分）\nBatch 完成率 {Snapshot.Rate(s.Finished, s.Total)}（{s.Finished} / {s.Total}）\n\n数据集  {s.Evaluation.Dataset}\n作业  {s.JobId}",
            _ => "已登记外部报告地址。\n" + asset.Path
        };
    }
    public DocumentSource? InitialComparison(string project, int side) => project == "swe"
        ? new DocumentSource($"DeepSWE-v{side + 1}", true, fixture.GetProperty("directories")[side].Deserialize<Dictionary<string, string>>()) : null;
    public Task ValidateModelAsync(string project) => Change(store =>
    {
        store.Data[project].Validation = new("gpt-6.3-astra", "gpt-6.3-astra", "medium", "copilot-cli", 842, DateTimeOffset.Now);
        return true;
    });
}
