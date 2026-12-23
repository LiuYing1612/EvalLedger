using System.IO;
using System.Text.Json;
using EvalLedger.Local;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using Microsoft.Data.Sqlite;

namespace EvalLedger.wpf.Tests;

internal static class LocalWorkspaceTests
{
    private static bool Rejects<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
    }

    public static async Task Run(string folder, Action<bool,string> check)
    {
        var local = new LocalWorkspaceClient(Path.Combine(folder, "personal"));
        var vm = new WorkspaceViewModel(local, new LocalDocumentReader());
        var form = new LoginViewModel(vm, () => "");
        check(form.WindowsSignIn && form.Account == local.WindowsAccount, "personal login uses Windows identity");
        check(!await vm.SignInAsync("unrelated-account", "", ""), "personal identity cannot be selected by typing a name");
        check(await vm.SignInAsync(form.Account, "", ""), "offline Windows login opens SQLite");
        var project = vm.Current.Id;
        var note = await vm.SaveNoteAsync(new Note("note-1", "评分排查", "空结果", "", DateTimeOffset.Now, ""));
        var revision = await vm.SaveNoteAsync(note with { Body = "空结果已复核", UpdatedAt = DateTimeOffset.Now });
        check(note.By == vm.User!.Name && revision.Revision == 2 && vm.Data.Notes.Single().Body == revision.Body, "note persisted with authenticated author and revision");
        try { await vm.SaveNoteAsync(note with { Body = "旧草稿" }); throw new Exception("stale edit accepted"); }
        catch (InvalidOperationException) { check(vm.Data.Notes.Single().Body == revision.Body, "stale note preserves current revision"); }
        var created = new WorkItem("work", 0, "task", 0, "排查", "", "", "", "", []);
        var first = new Update(DateTimeOffset.UtcNow, 0, "登记", "");
        var saved = await vm.SaveWorkAsync(created, first);
        var done = new Update(DateTimeOffset.UtcNow, 2, "完成", "");
        await vm.SaveWorkAsync(saved, done);
        var retry = await vm.SaveWorkAsync(saved, done);
        check(retry.Updates.Count == 2 && retry.Latest.Status == 2 && retry.Owner == vm.User.Name, "work retry keeps one completion");
        var firstReceipt = await vm.SaveWorkAsync(created,first);
        check(firstReceipt.Updates.Count == 1 && vm.Data.Work.Single().Latest.Status == 2, "replaying an earlier work request returns its receipt after later progress");
        await vm.SaveProjectAsync(project, "项目甲");
        var other = await vm.SaveProjectAsync(null, "项目乙");
        await vm.SwitchAsync(other);
        check(vm.Data.Work.Count == 0 && vm.Data.Notes.Count == 0, "local project isolation");
        var race = await local.SaveWorkAsync(other.Id, created, first);
        async Task<bool> Append(string text)
        {
            try { await local.SaveWorkAsync(other.Id, race, done with { Note = text }); return true; }
            catch (InvalidOperationException) { return false; }
        }
        var results = await Task.WhenAll(Append("第一次复核"), Append("第二次复核"));
        check(results.Count(ok => ok) == 1 && (await local.LoadAsync(other.Id)).Work.Single().Updates.Count == 2,
            "concurrent progress from the same revision appends only once");
        await vm.SwitchAsync(vm.Projects.Single(p => p.Id == project));
        var assets = new List<Asset> { new("report", "报告", "https://example.blob.core.windows.net/a/report?versionid=1", DateTimeOffset.UtcNow) };
        var snapshot = new Snapshot("saved-1", "", "历史作业", DateTimeOffset.UtcNow, 9, 11, 13, 13,
            new Evaluation("数据集", null, null, [], new() { ["id"] = JsonSerializer.SerializeToElement("job-one") }, []), assets, vm.User.Name);
        var file = Path.Combine(folder, "snapshot.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new SqliteWorkspace.SnapshotFile(1, project, snapshot)));
        await vm.ImportAsync(file);
        await vm.ImportAsync(file);
        try
        {
            await vm.SaveSnapshotAsync(snapshot with { Passed = 10 });
            throw new Exception("conflicting snapshot accepted");
        }
        catch (InvalidDataException) { check(vm.Data.Snapshots.Single().Passed == 9, "snapshot ID cannot replace an earlier observation"); }
        var previousDay = DateTimeOffset.Now.Date.AddDays(-1);
        var older = snapshot with { Id = "date-test", At = new DateTimeOffset(previousDay.AddDays(1).AddHours(9)),
            Assets = [assets[0] with { At = new DateTimeOffset(previousDay.AddHours(16).AddMinutes(20)) }] };
        var dateProject = await vm.SaveProjectAsync(null, "日期筛选");
        await vm.SwitchAsync(dateProject);
        try
        {
            await vm.ImportAsync(file);
            throw new Exception("unrelated project snapshot accepted");
        }
        catch (InvalidDataException) { check(vm.Data.Snapshots.Count == 0, "import checks project before writing"); }
        await File.WriteAllTextAsync(file,JsonSerializer.Serialize(new SqliteWorkspace.SnapshotFile(1,dateProject.Id,older)));
        await vm.ImportAsync(file);
        var filter = new RecordsViewModel(vm) { Basis = "Blob 最后修改时间", From = previousDay, To = previousDay, FromTime = "16:00", ToTime = "17:00" };
        check(filter.Rows.Count() == 1, "Blob last modified matches local hour window");
        filter.Basis = "采集时间";
        check(!filter.Rows.Any(),"same window does not match next-day registration");
        filter.From = filter.To = previousDay.AddDays(1);
        filter.FromTime = filter.ToTime = "";
        check(filter.Rows.Count() == 1,"next-day registration matches its own date");
        await vm.SwitchAsync(vm.Projects.Single(p => p.Id == project));
        await vm.AttachAsync(snapshot.Id, new Asset("linked", "后续报告", "https://example.blob.core.windows.net/a/later", null));
        var exported = Path.Combine(folder, "export.json");
        await local.ExportAsync(project, snapshot.Id, exported);
        var original = JsonSerializer.Deserialize<SqliteWorkspace.SnapshotFile>(await File.ReadAllTextAsync(exported), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        check(vm.Data.Snapshots.Count == 1 && original.Snapshot.Assets.Count == 1 && vm.Data.Snapshots[0].Assets.Count == 2,
            "duplicate imports and later evidence preserve point-in-time export");
        var backup = Path.Combine(folder, "backup.sqlite");
        await local.BackupAsync(backup);
        await vm.SignOutAsync();
        check(await vm.SignInAsync(form.Account, "", project) && vm.Data.Work.Single().Updates.Count == 2, "restart preserves work history");
        var fresh = new LocalWorkspaceClient(Path.Combine(folder, "recovered"));
        await fresh.SignInAsync(form.Account, "");
        await fresh.RestoreAsync(backup);
        var recovered = await fresh.LoadAsync(project);
        check(recovered.Snapshots.Single().Passed == 9 && recovered.Snapshots[0].Assets.Count == 2 &&
            recovered.Notes.Single().Revision == 2 && recovered.Work.Single().Number == saved.Number &&
            recovered.Work[0].Updates.SequenceEqual(retry.Updates) && (await fresh.ProjectsAsync()).Count == 3,
            "backup restores all projects, work history, note revision, original snapshot and later evidence");
        var incomplete = Path.Combine(folder, "missing-table.sqlite");
        File.Copy(backup, incomplete);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = incomplete, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DROP TABLE work_receipts";
            command.ExecuteNonQuery();
        }
        try { await fresh.RestoreAsync(incomplete); throw new Exception("incomplete backup accepted"); }
        catch (InvalidDataException) { check((await fresh.LoadAsync(project)).Notes.Single().Revision == 2, "incomplete backup leaves the live workspace intact"); }
        var unrelated = new SqliteWorkspace(Path.Combine(folder,"another.sqlite"), "another-principal", "different user");
        check(Rejects<UnauthorizedAccessException>(() => unrelated.Restore(backup)) && unrelated.Projects().Count == 1, "foreign owner backup rejected before replacing live database");
    }
}
