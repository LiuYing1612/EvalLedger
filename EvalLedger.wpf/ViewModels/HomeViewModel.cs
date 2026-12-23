using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

public sealed class HomeViewModel : Observable
{
    private readonly ProjectData project;
    private int count = 3;
    public bool News
    {
        get; private set;
    }
    public bool Multiple => project.Announcements.Count > 0;
    public IEnumerable<FeedEntry> Feed => News ? project.Announcements.Take(count).Reverse() :
        project.Snapshots.Select(s => new FeedEntry(s.Title + " 更新评测快照", (s.Evaluation.ScoresAvailable ? $"{s.Passed} / {s.Scored} 通过" : "模型评分未记录") + $" · Batch 已结束 {s.Finished} / {s.Total}", s.At, s.Id))
            .Concat(project.Validation is { } v ? [new FeedEntry(v.Returned + " 端点验证", v.Agent + " · " + v.Milliseconds + " ms", v.At)] : Array.Empty<FeedEntry>()).OrderByDescending(s => s.At);
    public void SwitchFeed()
    {
        if (Multiple)
        {
            News = !News;
            Changed(nameof(Feed));
        }
    }
    public void RefreshFeed()
    {
        count = Math.Min(count + 1, project.Announcements.Count);
        Changed(nameof(Feed));
    }
    public IReadOnlyList<Snapshot> Samples
    {
        get;
    }
    private Snapshot? selected;
    public Snapshot? Selected
    {
        get => selected; set
        {
            if (Set(ref selected, value))
            {
                Changed(nameof(Distribution));
                Changed(nameof(ScoreRate));
                Changed(nameof(BatchRate));
                Changed(nameof(FooterLabel));
            }
        }
    }
    public string ScoreRate => Selected?.ScoreRate ?? "未记录";
    public string BatchRate => Selected is { } s ? Snapshot.Rate(s.Finished, s.Total) : "未记录";
    public string FooterLabel => Selected == Samples.LastOrDefault() ? "最新快照" : "选中快照";
    public Command OpenSelected { get; }
    public Command SelectPoint
    {
        get;
    }
    public (string Name, int Count, string Brush)[] Distribution => Selected == null ? [] : !Selected.Evaluation.ScoresAvailable ? [
        ("已结束（评分未记录）", Selected.Finished, "plot-blank"), ("未结束", Selected.Total - Selected.Finished, "plot-active")] : [
        ("通过",Selected.Passed,"plot-score"),("已评分未通过",Selected.Scored-Selected.Passed,"plot-batch"),
        ("结束未评分",Selected.Finished-Selected.Scored,"plot-blank"),("运行中",Selected.Total-Selected.Finished,"plot-active")];
    public HomeViewModel(ProjectData data, Action<string>? openSnapshot = null)
    {
        project = data;
        OpenSelected = new(_ => { if (Selected is { } s) openSnapshot?.Invoke(s.Id); });
        News = Multiple;
        var latest = data.Snapshots.OrderByDescending(s => s.At).FirstOrDefault();
        Samples = data.Snapshots.Where(s => s.JobId == latest?.JobId).OrderByDescending(s => s.At).Take(8).Reverse().ToList();
        selected = Samples.LastOrDefault();
        SelectPoint = new(p => { if (p is Snapshot s) Selected = s; });
    }
}
