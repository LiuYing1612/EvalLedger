using System.Text.Json;
using EvalLedger.Contracts;
using EvalLedger.Local;

// "write <file>" and "verify <file>" let separate CLR versions/architectures exchange a real backup.
var scratch = Path.Combine(Path.GetTempPath(), "EvalLedger-interop-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
try
{
    if (args.Length == 0)
    {
        var fixture = Path.Combine(scratch, "backup.sqlite");
        Write(fixture);
        Verify(fixture);
    }
    else if (args.Length == 2 && args[0] == "write") Write(Path.GetFullPath(args[1]));
    else if (args.Length == 2 && args[0] == "verify") Verify(Path.GetFullPath(args[1]));
    else throw new ArgumentException("Use no arguments, write <new backup>, or verify <existing backup>.");
    Console.WriteLine($"{AppContext.TargetFrameworkName} / {IntPtr.Size * 8}-bit workspace checks passed.");
}
finally
{
    Directory.Delete(scratch, recursive: true);
}

DateTimeOffset Recorded() => new(2025, 1, 2, 3, 4, 5, TimeSpan.FromHours(8));
WorkItem Draft() => new("work-1", 0, "task", 2, "复核", "", "", "", "", []);
Update FirstUpdate() => new(Recorded(), 0, "登记", "", OperationId: "first");
Update LastUpdate() => new(Recorded().AddDays(1), 2, "完成", "");

void Write(string backup)
{
    if (File.Exists(backup)) throw new IOException("Choose a new fixture file.");
    var store = new SqliteWorkspace(Path.Combine(scratch, "original.sqlite"), "owner", "用户");
    var project = store.SaveProject(store.Projects().Single().Id, "主项目");
    store.SaveProject(null, "第二个项目");
    var work = store.SaveWork(project.Id, Draft(), FirstUpdate());
    store.SaveWork(project.Id, work, LastUpdate());
    var note = store.SaveNote(project.Id, new Note("note-1", "记录", "初稿", "", Recorded(), ""));
    store.SaveNote(project.Id, note with { Body = "第二版", UpdatedAt = Recorded().AddDays(1) });
    var evaluation = new Evaluation("数据", null, null, [],
        new() { ["id"] = JsonSerializer.SerializeToElement("job-1") }, []);
    store.SaveSnapshot(project.Id, new Snapshot("snapshot-1", "", "测试快照", Recorded(), 1, 2, 2, 2, evaluation, []));
    store.Backup(backup);
    store.AddAsset(project.Id, "snapshot-1", new Asset("a", "报告", "https://example.test/report", Recorded()));
    store.Backup(backup);
}

void Verify(string backup)
{
    var traces = new List<Kernel.Net.OperationResult>();
    var store = new SqliteWorkspace(Path.Combine(scratch, "restored.sqlite"), "owner", "用户", traces.Add);
    store.Restore(backup);
    var projects = store.Projects();
    var project = projects.Single(p => p.Name == "主项目").Id;
    var data = store.Load(project);
    Check(projects.Count == 2 && store.Load(projects.Single(p => p.Name == "第二个项目").Id).Work.Count == 0, "projects");
    Check(data.Notes.Single() is { Revision: 2, Body: "第二版", By: "用户" }, "note revision and author");
    var first = store.SaveWork(project, Draft(), FirstUpdate());
    var last = store.SaveWork(project, first, LastUpdate());
    Check(first.Updates.Count == 1 && last.Updates.Count == 2 && last.Number == 1 &&
        data.Work.Single().Updates.SequenceEqual(last.Updates), "both explicit and derived work receipts");
    var snapshot = data.Snapshots.Single();
    Check(snapshot.JobId == "job-1" && snapshot.Assets.Single().Key == "a" && snapshot.At == Recorded(), "snapshot and linked asset");
    using var stream = new MemoryStream();
    store.ExportSnapshot(project, snapshot.Id, stream);
    stream.Position = 0;
    Check(store.ImportSnapshot(project, stream).Assets.Count == 0, "immutable point-in-time snapshot export and repeat import");
    Check(traces.All(trace => trace.Outcome == "Success" && trace.TraceId.Length == 32), "operation traces");

    var foreign = new SqliteWorkspace(Path.Combine(scratch, "foreign.sqlite"), "other-owner", "其他用户");
    try { foreign.Restore(backup); }
    catch (UnauthorizedAccessException)
    {
        Check(foreign.Projects().Single().Name == "个人项目", "rejected restore preserves destination");
        return;
    }
    throw new InvalidOperationException("Accepted another owner's backup.");
}

static void Check(bool condition, string operation)
{
    if (!condition) throw new InvalidDataException("Failed workspace check: " + operation);
}
