using System.Text.Json;
using Dapper;
using EvalLedger.Contracts;
using Microsoft.Data.Sqlite;

namespace EvalLedger.Local;

public sealed partial class SqliteWorkspace
{
    public sealed record SnapshotFile(int Version, string ProjectId, Snapshot Snapshot);

    public static void ValidateAsset(Asset asset)
    {
        if (string.IsNullOrWhiteSpace(asset.Label) || !Uri.TryCreate(asset.Path, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 ||
            System.Web.HttpUtility.ParseQueryString(uri.Query).AllKeys.Any(k => string.Equals(k, "sig", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("产物需要名称和不含访问凭据的 HTTPS 地址。");
    }

    public Snapshot SaveSnapshot(string project, Snapshot snapshot) => InTransaction((db, tx) => SaveSnapshot(db, tx, project, snapshot));

    private static Snapshot SaveSnapshot(SqliteConnection db, SqliteTransaction tx, string project, Snapshot snapshot)
    {
        RequireProject(db, tx, project);
        if (string.IsNullOrWhiteSpace(snapshot.Id) || string.IsNullOrWhiteSpace(snapshot.Title) || snapshot.At == default ||
            snapshot.Evaluation?.Job == null || !snapshot.Evaluation.Job.TryGetValue("id", out var job) ||
            job.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(job.GetString()) ||
            snapshot.Evaluation.Models == null || snapshot.Evaluation.Environment == null || snapshot.Assets == null ||
            snapshot.Passed < 0 || snapshot.Scored < snapshot.Passed || snapshot.Finished < snapshot.Scored || snapshot.Total < snapshot.Finished ||
            !snapshot.Evaluation.ScoresAvailable && snapshot.Scored != 0 || snapshot.Evaluation.Models.Any(m => m == null || string.IsNullOrWhiteSpace(m.Model)) ||
            snapshot.Evaluation.Tasks?.Any(t => t == null || string.IsNullOrWhiteSpace(t.Id) || t.Settings == null) == true)
            throw new InvalidDataException("快照缺少记录标识、采集时间或 Batch Job ID，或统计值无效。");
        foreach (var asset in snapshot.Assets) ValidateAsset(asset);
        var saved = snapshot with { Share = "仅本地" };
        var body = JsonSerializer.Serialize(saved, Json);
        var args = new { project, saved.Id, captured = saved.At.UtcDateTime.Ticks, body };
        db.Execute("INSERT INTO snapshots VALUES (@project,@Id,@captured,@body) ON CONFLICT(project,id) DO NOTHING", args, tx);
        var prior = db.QuerySingle<string>("SELECT body FROM snapshots WHERE project=@project AND id=@Id", args, tx);
        if (prior != body) throw new InvalidDataException("已有相同标识但内容不同的快照。请核对来源。");
        return saved;
    }

    public void AddAsset(string project, string snapshot, Asset asset) => InTransaction((db, tx) =>
    {
        ValidateAsset(asset);
        var original = db.QuerySingleOrDefault<string>("SELECT body FROM snapshots WHERE project=@project AND id=@snapshot", new { project, snapshot }, tx)
            ?? throw new KeyNotFoundException("当前项目没有这份快照。");
        if (Decode<Snapshot>(original).Assets.Any(a => a.Path == asset.Path)) throw new ArgumentException("此路径已关联。");
        var count = db.Execute("INSERT INTO linked_assets VALUES (@project,@snapshot,@Path,@body) ON CONFLICT DO NOTHING",
            new { project, snapshot, asset.Path, body = JsonSerializer.Serialize(asset, Json) }, tx);
        if (count == 0) throw new ArgumentException("此路径已关联。");
        return true;
    });

    public Snapshot ImportSnapshot(string project, Stream input)
    {
        var file = JsonSerializer.Deserialize<SnapshotFile>(input, Json);
        if (file is not { Version: 1, Snapshot: not null } || file.ProjectId != project)
            throw new InvalidDataException("快照格式版本或所属项目与当前项目不匹配。");
        return SaveSnapshot(project, file.Snapshot);
    }

    public void ExportSnapshot(string project, string id, Stream output)
    {
        var body = InTransaction((db, tx) => db.QuerySingleOrDefault<string>(
            "SELECT body FROM snapshots WHERE project=@project AND id=@id", new { project, id }, tx), true);
        if (body == null) throw new KeyNotFoundException("当前项目没有这份快照。");
        JsonSerializer.Serialize(output, new SnapshotFile(1, project, Decode<Snapshot>(body)), Json);
    }

    private string ExternalPath(string file)
    {
        var full = Path.GetFullPath(file);
        if (new[] { path, path + "-wal", path + "-shm", path + "-journal" }.Contains(full, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("请选择独立备份文件。");
        return full;
    }

    public void Backup(string destination)
    {
        var target = ExternalPath(destination);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = Open(path, SqliteOpenMode.ReadOnly))
            using (var copy = Open(temp, SqliteOpenMode.ReadWriteCreate))
            {
                source.BackupDatabase(copy);
                using var tx = copy.BeginTransaction(deferred: true);
                ValidateBackup(copy, tx);
                tx.Commit();
            }
            Kernel.Net.AtomicFile.MoveReplacing(temp, target);
        }
        finally { File.Delete(temp); }
    }

    public void Restore(string backup)
    {
        using var source = Open(ExternalPath(backup), SqliteOpenMode.ReadOnly);
        using var consistentRead = source.BeginTransaction(deferred: true);
        ValidateBackup(source, consistentRead);
        using var target = Open(path, SqliteOpenMode.ReadWrite);
        source.BackupDatabase(target);
        consistentRead.Commit();
    }

    private void ValidateBackup(SqliteConnection db, SqliteTransaction tx)
    {
        CheckIdentity(db, tx);
        if (db.ExecuteScalar<string>("PRAGMA integrity_check", transaction: tx) != "ok" ||
            db.Query("PRAGMA foreign_key_check", transaction: tx).Any() ||
            db.ExecuteScalar<int>("SELECT count(*) FROM projects", transaction: tx) == 0)
            throw new InvalidDataException("备份未通过完整性检查。");
        var tables = db.Query<string>("SELECT name FROM sqlite_schema WHERE type='table'", transaction: tx).ToHashSet();
        if (!tables.IsSupersetOf(["workspace", "projects", "work_items", "work_receipts", "notes", "snapshots", "linked_assets"]))
            throw new InvalidDataException("备份缺少工作区数据表。");
        foreach (var project in db.Query<Project>("SELECT id AS Id, name AS Name FROM projects", transaction: tx))
            Load(db, tx, project.Id);
    }
}
