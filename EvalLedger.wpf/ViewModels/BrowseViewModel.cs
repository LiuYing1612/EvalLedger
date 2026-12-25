using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

public sealed record BrowseEntry(string Key, string[] Cells, string? SnapshotTab = null);
public sealed class BrowseViewModel(ProjectData data)
{
    public static readonly string[] Topics = ["有效请求", "缺少令牌", "访问过期", "未知资源", "重复提交", "新增资源", "修改资源", "删除资源", "空查询参数", "分页起点", "分页末尾", "并发更新", "无效编码", "超时退出", "重试间隔", "连接中断", "空页响应", "重试上限"];
    public static string RunName(string key) => "R-" + key.Substring(1);
    public string Topic(string run, int number) => (data.Catalog.Datasets[data.Catalog.Runs[run].Dataset].Topics ?? Topics)[number - 1];
    public IEnumerable<BrowseEntry> Entries(string module, IEnumerable<string>? scope = null)
    {
        var c = data.Catalog;
        var runs = c.Runs.Where(x => scope == null || scope.Contains(x.Key)).OrderByDescending(x => x.Value.Date).ToList();
        if (module is "数据集" or "模型")
        {
            bool datasets = module == "数据集";
            var keys = datasets ? c.Datasets.Keys.AsEnumerable() : c.Models.Keys.AsEnumerable();
            foreach (var k in keys)
            {
                var hits = runs.Where(x => (datasets ? x.Value.Dataset : x.Value.Model) == k).ToList();
                if (scope != null && hits.Count == 0)
                    continue;
                var pubs = c.Publications.Values.Where(p => p.Refs.Intersect(hits.Select(x => x.Key)).Any()).ToList();
                yield return new(k, [datasets?c.Datasets[k].Name:c.Models[k].Name,datasets?c.Datasets[k].Total.ToString():c.Models[k].Version,
                    hits.Select(x=>datasets?x.Value.Model:x.Value.Dataset).Distinct().Count().ToString(),hits.Count.ToString(),pubs.Count(p=>p.Kind=="reports").ToString(),pubs.Count(p=>p.Kind=="studies").ToString()]);
            }
        }
        else if (module == "评测结果")
        {
            foreach (var (key, r) in runs)
            {
                var d = c.Datasets[r.Dataset];
                yield return new(key, [RunName(key), c.Models[r.Model].Name, d.Name, $"{d.Total - r.Miss.Length} / {d.Total}", r.Date]);
            }
        }
        else
        foreach (var (key, p) in c.Publications.Where(x => x.Value.Kind == (module == "分析报告" ? "reports" : "studies") && (scope == null || x.Value.Refs.Intersect(scope).Any())))
            yield return new(key, [p.Name, p.Summary, p.Refs.Length.ToString()]);
    }
    public IEnumerable<BrowseEntry> Snapshots(string module)
    {
        var seen = new HashSet<string>();
        foreach (var s in data.Snapshots)
        {
            var date = s.At.ToString("yyyy-MM-dd HH:mm");
            switch (module)
            {
                case "数据集":
                    var asset = s.Assets.FirstOrDefault(a => a.Key == "dataset");
                    if (asset != null && seen.Add(asset.Path))
                          yield return new(s.Id, [DatasetVersion(asset.Path), s.Evaluation.Dataset, date], "关联产物");
                    break;
                case "模型":
                    foreach (var g in s.Evaluation.Models.GroupBy(x => x.Model))
                    if (seen.Add(g.Key))
                        yield return new(s.Id, [g.Key, string.Join(" / ", g.Select(m => m.Effort).Distinct()), date], "概览");
                    break;
                case "评测结果":
                    yield return new(s.Id, [s.Title, s.ScoreCounts, date], "概览");
                    break;
                case "分析报告":
                    foreach (var a in s.Assets.Where(a => a.Key is "report" or "linked"))
                    if (seen.Add(a.Path))
                        yield return new(s.Id, [a.Label, s.Id, date], "关联产物");
                    break;
            }
        }
    }
    private static string DatasetVersion(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri))
            return path;
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        int root = Array.FindIndex(segments, segment => segment.Equals("datasets", StringComparison.OrdinalIgnoreCase));
        return root >= 0 && root < segments.Length - 1 ? string.Join("/", segments, root + 1, segments.Length - root - 1) : path;
    }
    public static string[] Headers(string module) => module switch
    {
        "数据集" => ["数据集", "样本量", "已跑模型", "评测结果", "分析报告", "深度分析报告"],
        "模型" => ["模型", "模型版本", "数据集版本", "评测结果", "分析报告", "深度分析报告"],
        "评测结果" => ["评测", "模型", "数据集版本", "通过 / 已评分", "采集时间"],
        _ => ["报告", "摘要", "引用评测"]
    };
}
