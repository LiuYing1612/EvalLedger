using System.Text.Json;
using Dapper;
using EvalLedger.Contracts;
using Microsoft.Data.Sqlite;
using Kernel.Net;
using System.Runtime.CompilerServices;

namespace EvalLedger.Local;

/// <summary>A private workspace, bound to a stable OS principal. Each operation opens its own connection.</summary>
public sealed partial class SqliteWorkspace
{
    private const int ApplicationId = 0x45564C31;
    private const int SchemaVersion = 1;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string path;
    private readonly string ownerId;
    private readonly string actor;
    private readonly Action<OperationResult>? report;

    public SqliteWorkspace(string databasePath, string ownerId, string displayName, Action<OperationResult>? report = null)
    {
        RequireText(ownerId, nameof(ownerId));
        RequireText(displayName, nameof(displayName));
        this.ownerId = ownerId;
        this.report = report;
        path = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var db = Open(path, SqliteOpenMode.ReadWriteCreate);
        using var tx = db.BeginTransaction();
        if (db.ExecuteScalar<int>("SELECT count(*) FROM sqlite_schema", transaction: tx) == 0)
        {
            db.Execute($"""
                PRAGMA application_id={ApplicationId};
                PRAGMA user_version={SchemaVersion};
                CREATE TABLE workspace (owner_id TEXT PRIMARY KEY, actor TEXT NOT NULL);
                CREATE TABLE projects (id TEXT PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE);
                CREATE TABLE work_items (
                    number INTEGER PRIMARY KEY AUTOINCREMENT, project TEXT NOT NULL REFERENCES projects(id),
                    id TEXT NOT NULL, body TEXT NOT NULL, UNIQUE(project,id));
                CREATE TABLE work_receipts (
                    project TEXT NOT NULL, id TEXT NOT NULL, operation TEXT NOT NULL, digest TEXT NOT NULL,
                    result TEXT NOT NULL, PRIMARY KEY(project,id,operation), FOREIGN KEY(project,id) REFERENCES work_items(project,id));
                CREATE TABLE notes (
                    project TEXT NOT NULL REFERENCES projects(id), id TEXT NOT NULL, body TEXT NOT NULL,
                    PRIMARY KEY(project,id));
                CREATE TABLE snapshots (
                    project TEXT NOT NULL REFERENCES projects(id), id TEXT NOT NULL, captured INTEGER NOT NULL,
                    body TEXT NOT NULL, PRIMARY KEY(project,id));
                CREATE INDEX snapshots_by_time ON snapshots(project,captured DESC,id);
                CREATE TABLE linked_assets (
                    project TEXT NOT NULL, snapshot TEXT NOT NULL, path TEXT NOT NULL, body TEXT NOT NULL,
                    PRIMARY KEY(project,snapshot,path), FOREIGN KEY(project,snapshot) REFERENCES snapshots(project,id));
                """, transaction: tx);
            db.Execute("INSERT INTO workspace VALUES (@ownerId,@displayName)", new { ownerId, displayName }, tx);
            db.Execute("INSERT INTO projects VALUES (@Id,@name,@name)", new { Id = Guid.NewGuid().ToString("N"), name = "个人项目" }, tx);
        }
        CheckIdentity(db, tx);
        actor = db.QuerySingle<string>("SELECT actor FROM workspace", transaction: tx);
        tx.Commit();
    }

    private static SqliteConnection Open(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = mode,
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private void CheckIdentity(SqliteConnection db, SqliteTransaction? tx = null)
    {
        if (db.ExecuteScalar<int>("PRAGMA application_id", transaction: tx) != ApplicationId ||
            db.ExecuteScalar<int>("PRAGMA user_version", transaction: tx) != SchemaVersion)
            throw new InvalidDataException("文件不是受支持的 EvalLedger 工作区备份。");
        if (db.QuerySingle<string>("SELECT owner_id FROM workspace", transaction: tx) != ownerId)
            throw new UnauthorizedAccessException("此工作区属于另一位 Windows 用户。");
    }

    public string Actor => actor;

    private static void RequireText(string value, string parameter)
    {
        if (value == null) throw new ArgumentNullException(parameter);
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("值不能为空或仅包含空白字符。", parameter);
    }

    private T InTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> operation, bool readOnly = false, [CallerMemberName] string name = "")
    {
        using var scope = new OperationScope("SQLite", name, report);
        using var db = Open(path, readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite);
        using var tx = db.BeginTransaction(deferred: readOnly);
        var result = operation(db, tx);
        tx.Commit();
        scope.Succeed();
        return result;
    }

    private static T Decode<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)
        ?? throw new InvalidDataException("工作区记录为空。");

    private static void RequireProject(SqliteConnection db, SqliteTransaction tx, string project)
    {
        if (db.ExecuteScalar<int>("SELECT count(*) FROM projects WHERE id=@project", new { project }, tx) == 0)
            throw new KeyNotFoundException("找不到此项目，请刷新工作区。");
    }

    public IReadOnlyList<Project> Projects() => InTransaction((db, tx) =>
        db.Query<Project>("SELECT id AS Id,name AS Name FROM projects ORDER BY rowid", transaction: tx).AsList(), true);

    public Project SaveProject(string? id, string name) => InTransaction((db, tx) =>
    {
        name = name.Trim();
        RequireText(name, nameof(name));
        var key = name.Normalize().ToUpperInvariant();
        if (id != null) RequireProject(db, tx, id);
        var project = new Project(id ?? Guid.NewGuid().ToString("N"), name);
        if (db.ExecuteScalar<int>("SELECT count(*) FROM projects WHERE name_key=@key AND id<>@Id",
            new { key, project.Id }, tx) != 0) throw new ArgumentException("项目名称已存在。");
        db.Execute("""
            INSERT INTO projects VALUES (@Id,@Name,@key)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,name_key=excluded.name_key
            """, new { project.Id, project.Name, key }, tx);
        return project;
    });

    public ProjectData Load(string project) => InTransaction((db, tx) => Load(db, tx, project), true);

    private static ProjectData Load(SqliteConnection db, SqliteTransaction tx, string project)
    {
        RequireProject(db, tx, project);
        var args = new { project };
        var data = new ProjectData
        {
            Work = db.Query<string>("SELECT body FROM work_items WHERE project=@project ORDER BY number", args, tx).Select(Decode<WorkItem>).ToList(),
            Notes = db.Query<string>("SELECT body FROM notes WHERE project=@project ORDER BY id", args, tx).Select(Decode<Note>).ToList(),
            Snapshots = db.Query<string>("SELECT body FROM snapshots WHERE project=@project ORDER BY captured DESC,id", args, tx).Select(Decode<Snapshot>).ToList()
        };
        var byId = data.Snapshots.ToDictionary(s => s.Id);
        foreach (var link in db.Query<(string Id, string Body)>("SELECT snapshot,body FROM linked_assets WHERE project=@project ORDER BY rowid", args, tx))
            byId[link.Id].Assets.Add(Decode<Asset>(link.Body));
        return data;
    }

    public WorkItem SaveWork(string project, WorkItem item, Update update) => InTransaction((db, tx) =>
    {
        RequireProject(db, tx, project);
        RequireText(item.Id, "item.Id");
        RequireText(item.Title, "item.Title");
        RequireText(update.Note, "update.Note");
        if (update.Status is < 0 or > 2 || item.Priority is < 0 or > 4 || item.Type is not ("task" or "bug"))
            throw new ArgumentException("工作项的状态、优先级或类型无效。");
        var args = new { project, item.Id };
        var request = JsonSerializer.SerializeToUtf8Bytes(new { item, update }, Json);
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        var digest = BitConverter.ToString(sha256.ComputeHash(request)).Replace("-", "");
        var operation = update.OperationId ?? digest;
        var receipt = db.QuerySingleOrDefault<(string? Digest, string? Result)>(
            "SELECT digest,result FROM work_receipts WHERE project=@project AND id=@Id AND operation=@operation", new { project, item.Id, operation }, tx);
        if (receipt.Digest != null)
        {
            if (receipt.Digest != digest) throw new InvalidOperationException("工作进展操作标识已用于其他内容。");
            return Decode<WorkItem>(receipt.Result!);
        }
        var previous = db.QuerySingleOrDefault<string>("SELECT body FROM work_items WHERE project=@project AND id=@Id", args, tx);
        var old = previous == null ? null : Decode<WorkItem>(previous);
        var expected = old?.Updates.Count ?? 0;
        var change = update with { By = actor };
        var saved = item with { Number = old?.Number ?? 0, By = old?.By ?? actor, Owner = old?.Owner ?? actor, Updates = [.. item.Updates, change] };
        if (item.Updates.Count != expected || old != null && !old.Updates.SequenceEqual(item.Updates))
            throw new InvalidOperationException("工作项已有新进展，请重新打开后再保存。");
        if (old == null)
        {
            var number = db.ExecuteScalar<int>("INSERT INTO work_items(project,id,body) VALUES (@project,@Id,'') RETURNING number", args, tx);
            saved = saved with { Number = number };
        }
        var body = JsonSerializer.Serialize(saved, Json);
        db.Execute("UPDATE work_items SET body=@body WHERE project=@project AND id=@Id", new { project, item.Id, body }, tx);
        db.Execute("INSERT INTO work_receipts VALUES (@project,@Id,@operation,@digest,@body)", new { project, item.Id, operation, digest, body }, tx);
        return saved;
    });

    public Note SaveNote(string project, Note draft) => InTransaction((db, tx) =>
    {
        RequireProject(db, tx, project);
        RequireText(draft.Id, "draft.Id");
        RequireText(draft.Title, "draft.Title");
        RequireText(draft.Body, "draft.Body");
        var prior = db.QuerySingleOrDefault<string>("SELECT body FROM notes WHERE project=@project AND id=@Id", new { project, draft.Id }, tx);
        var old = prior == null ? null : Decode<Note>(prior);
        var note = draft with
        {
            By = old?.By ?? actor,
            At = old?.At ?? draft.At,
            UpdatedBy = draft.UpdatedAt.HasValue ? actor : null,
            Revision = checked(draft.Revision + 1)
        };
        if (old == note) return old;
        if ((old?.Revision ?? 0) != draft.Revision) throw new InvalidOperationException("心得已有新版本，请保留草稿并重新打开。");
        db.Execute("INSERT INTO notes VALUES (@project,@Id,@body) ON CONFLICT(project,id) DO UPDATE SET body=excluded.body",
            new { project, note.Id, body = JsonSerializer.Serialize(note, Json) }, tx);
        return note;
    });
}
