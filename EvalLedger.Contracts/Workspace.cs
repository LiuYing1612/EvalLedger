using System.Text.Json;
using System.Text.Json.Serialization;

namespace EvalLedger.Contracts;

public sealed record Identity(string Name, string Team);
public sealed record Project(string Id, string Name)
{
    public override string ToString() => Name;
}
public sealed record Update(DateTimeOffset At, int Status, string Note, string By, string Kind = "progress", string? OperationId = null);
public sealed record WorkItem(string Id, int Number, string Type, int Priority, string Title, string Body,
    string Owner, string By, string Ref, List<Update> Updates)
{
    [JsonIgnore] public Update Latest => Updates[Updates.Count - 1];
    [JsonIgnore] public Update Progress => Updates.LastOrDefault(x => x.Kind != "edit") ?? Latest;
}
public sealed record Note(string Id, string Title, string Body, string By, DateTimeOffset At, string Ref,
    string? UpdatedBy = null, DateTimeOffset? UpdatedAt = null, long Revision = 0);
public sealed record Score(string Model, string Effort, int? Pass, int? Fail, int? Infra, int? Unknown,
    double? CleanRate, string? Account, bool Cancelled, int? Attempts);
public sealed record TaskObservation(string Id, string State, string? Node, DateTimeOffset? Started, DateTimeOffset? Ended,
    int? ExitCode, int? Retries, int? Requeues, string? FailureCode, Dictionary<string, string> Settings);
public sealed record Evaluation(string Dataset, string? Evaluator, DateTimeOffset? EvaluatedAt,
    Score[] Models, Dictionary<string, JsonElement> Job, Dictionary<string, JsonElement> Environment,
    TaskObservation[]? Tasks = null, bool ScoresAvailable = true);
public sealed record Asset(string Key, string Label, string Path, DateTimeOffset? At, string Status = "");
public sealed record ModelValidation(string Requested, string Returned, string Effort, string Agent, int Milliseconds, DateTimeOffset At);
public sealed record FeedEntry(string Title, string Summary, DateTimeOffset At, string? Snapshot = null);
public sealed record SyncSummary(int Shared, int Pending, int Updated);
public sealed record Snapshot(string Id, string Profile, string Title, DateTimeOffset At,
    int Passed, int Scored, int Finished, int Total, Evaluation Evaluation, List<Asset> Assets,
    string Collector = "未记录", string Share = "仅本地")
{
    [JsonIgnore] public string JobId => Evaluation.Job.TryGetValue("id", out var id) ? id.ToString() : string.Empty;
    [JsonIgnore] public string ScoreCounts => Evaluation.ScoresAvailable ? $"{Passed} / {Scored}" : "未记录";
    [JsonIgnore] public string ScoreRate => Evaluation.ScoresAvailable ? Rate(Passed, Scored) : "未记录";
    public static string Rate(int count, int denominator) => denominator > 0 ? $"{100.0 * count / denominator:0.0}%" : "—";
}
public sealed record Dataset(string Name, int Total, string Desc, string[]? Topics, string? Expectation, string? Mismatch);
public sealed record Model(string Name, string Version);
public sealed record Run(string Dataset, string Model, string Date, string Env, int[] Miss);
public sealed record Publication(string Kind, string Name, string Summary, string? Evidence, string[] Refs, JsonElement[][] Citations, string[] Related);
public sealed class Catalog
{
    public Dictionary<string, Dataset> Datasets { get; init; } = [];
    public Dictionary<string, Model> Models { get; init; } = [];
    public Dictionary<string, Run> Runs { get; init; } = [];
    public Dictionary<string, Publication> Publications { get; init; } = [];
}
public sealed class ProjectData
{
    public List<Snapshot> Snapshots { get; init; } = [];
    public List<WorkItem> Work { get; init; } = [];
    public List<Note> Notes { get; init; } = [];
    public Dictionary<string, string> Configuration { get; init; } = [];
    public ModelValidation? Validation
    {
        get; set;
    }
    [JsonIgnore] public Catalog Catalog { get; set; } = new();
    [JsonIgnore] public IReadOnlyList<FeedEntry> Announcements { get; set; } = [];
}
