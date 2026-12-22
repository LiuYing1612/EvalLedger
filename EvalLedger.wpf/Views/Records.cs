using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private FrameworkElement Records()
    {
        var filter = new RecordsViewModel(vm);
        var table = new BrowserTable("", ["记录 ID", "数据集", "评测模型", "effort", "评测人", "评测时间", "采集人", "采集时间"], false, 0);
        table.GridView.RowHeight = 66;
        double[] widths = [1.4, 1.4, 1.6, 1.1, .65, 1.05, .65, 1.05];
        for (int i = 0; i < widths.Length; i++)
        {
            table.FormatColumn(i, widths[i], i is 4 or 6 ? 66 : 92);
            var column = (DataGridTextColumn)table.GridView.Columns[i];
            column.ElementStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        }
        var query = SearchBox("搜索记录 ID、数据集、模型或人员", filter, "Term");
        var basis = Select("时间依据", ["采集时间", "评测时间", "Blob 最后修改时间"]);
        Choose(basis, filter, "Basis");
        var from = Named(new DatePicker { Width = 130 }, "开始日期");
        var to = Named(new DatePicker { Width = 130 }, "结束日期");
        Bind(from, DatePicker.SelectedDateProperty, filter, "From");
        Bind(to, DatePicker.SelectedDateProperty, filter, "To");
        var count = Text("", 13, "muted");
        var tools = Bar(Button("项目配置", Configure), Button("同步摘要", async () => await Guard(async () =>
        {
            var result = await vm.SyncAsync();
            Info("同步摘要", $"{vm.SourceLabel}\n已共享 {result.Shared} 份 · 待同步 {result.Pending} 份\n本次更新 {result.Updated} 份。");
        })), Button("＋ 采集快照", Capture, true));
        var top = Toolbar(Bar(Text("评测记录  ", 27, "text", true), count), tools, 560);
        top.Margin = new Thickness(0, 14, 0, 20);
        query.Width = 320;
        query.HorizontalAlignment = HorizontalAlignment.Left;
        var filters = Toolbar(query, Bar(basis, from, Text(" 至 "), to, Link("清除筛选", filter.Reset)), 980);
        filters.Margin = new Thickness(12, 6, 12, 6);
        filters.SizeChanged += (_, _) => query.Width = Math.Min(340, Math.Max(140, filters.ActualWidth));
        void Refresh()
        {
            var rows = filter.Rows.ToList();
            count.Text = rows.Count == data.Snapshots.Count ? $"{rows.Count} 条" : $"{rows.Count} / {data.Snapshots.Count} 条";
            table.SetRows(rows.Select(s => new TableRow(s.Id,
            [s.Id, s.Evaluation.Dataset, string.Join("、", s.Evaluation.Models.Select(m => m.Model).Distinct()), string.Join(" / ", s.Evaluation.Models.Select(m => m.Effort).Distinct()), s.Evaluation.Evaluator ?? "未记录", Time(s.Evaluation.EvaluatedAt), s.Collector, Time(s.At)], () => OpenSnapshot(s.Id))),
            filter.Invalid ? "结束日期需晚于或等于开始日期。" : data.Snapshots.Count == 0 ? "当前项目暂无评测记录，可采集第一份快照。" : "没有符合筛选条件的评测记录。");
        }
        filter.PropertyChanged += (_, e) => { if (e.PropertyName == "Rows") Refresh(); };
        Refresh();
        resume = Refresh;
        return Above(top, Card(Above(filters, table), 1));
    }
    private void Capture()
    {
        var id = Input("Batch Job ID");
        var hints = new StackPanel();
        if (vm.LoginHint != null)
        {
            hints.Children.Add(Text("本地演示 · 选择内置作业清单生成快照。", 13, "muted"));
            foreach (var value in new[] { "demo-hurl-rest13-adf", "liuying-deepswe296-astra-medium-20261214-r1" })
                hints.Children.Add(Link(value, () => id.Text = value));
        }
        var dialog = new DialogWindow(this, "采集快照", Stack(Field("Batch Job ID", id), hints));
        Snapshot? result = null;
        dialog.Submit("采集", async () => result = await vm.CaptureAsync(Require(id, "请输入作业 ID。")));
        if (dialog.ShowDialog() == true && result != null)
        {
            resume?.Invoke();
            OpenSnapshot(result.Id);
        }
    }
    private void Configure()
    {
        var fields = new Dictionary<string, TextBox>();
        var form = Stack(Text(vm.SourceLabel + " · 项目配置", 13, "muted"));
        foreach (var (key, fallback) in new[] { ("Batch 账号", "eval-demo"), ("存储账号", "example"), ("容器", "evaluations"), ("团队目录", "team/snapshots") })
        {
            var input = Input(key, data.Configuration.GetValueOrDefault(key, vm.LoginHint != null ? fallback : ""));
            fields[key] = input;
            form.Children.Add(Field(key, input));
        }
        var network = Select("网络状态", ["在线", "离线"], data.Configuration.GetValueOrDefault("网络状态", "在线"));
        var scenario = Select("演示场景", ["正常", "共享上传中断", "缺少报告读取权限", "报告尚未生成", "远端 Job 已清理", "结果集原路径失效"], data.Configuration.GetValueOrDefault("演示场景", "正常"));
        if (vm.LoginHint != null)
        {
            form.Children.Add(Field("演示网络状态", network));
            form.Children.Add(Field("演示场景", scenario));
        }
        var dialog = new DialogWindow(this, "项目配置", form);
        dialog.Submit("保存", () =>
        {
            var values = fields.ToDictionary(p => p.Key, p => Require(p.Value, "请填写" + p.Key + "。"));
            if (vm.LoginHint != null)
            {
                values["网络状态"] = (string)network.SelectedItem;
                values["演示场景"] = (string)scenario.SelectedItem;
            }
            return vm.ConfigureAsync(values);
        });
        dialog.ShowDialog();
    }
    private void OpenSnapshot(string id, string tab = "概览")
    {
        var snapshot = data.Snapshots.Single(s => s.Id == id);
        Push(snapshot.Title, () => SnapshotDetail(id, tab));
    }
    private FrameworkElement SnapshotDetail(string id, string tab)
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void Refresh()
        {
            var s = data.Snapshots.Single(x => x.Id == id);
            var e = s.Evaluation;
            var previous = data.Snapshots.SkipWhile(x => x.Id != id).Skip(1).FirstOrDefault(x => x.JobId == s.JobId);
            var compare = Button("与上一份比较", () => { if (previous != null) Info("与上一份比较", previous.Id + "  →  " + s.Id + "\n\n模型通过率   " + Snapshot.Rate(previous.Passed, previous.Scored) + "  →  " + Snapshot.Rate(s.Passed, s.Scored) + "\nBatch 完成率   " + Snapshot.Rate(previous.Finished, previous.Total) + "  →  " + Snapshot.Rate(s.Finished, s.Total)); });
            compare.IsEnabled = previous != null;
            var tabs = Bar();
            foreach (var name in new[] { "概览", "关联产物", "共享状态" })
                tabs.Children.Add(Tab(name, () => { tab = name; Refresh(); }, name == tab));
            tabs.Margin = new Thickness(0, 14, 0, 0);
            var content = Stack(Ends(Stack(Text("评测记录详情 · " + vm.SourceLabel, 12, "muted"), Text(s.Title, 23, "text", true)), compare),
                Text($"评测人  {e.Evaluator ?? "未记录"}    评测时间  {Time(e.EvaluatedAt)}    采集人  {s.Collector}    采集时间  {Time(s.At)}", 13, "muted"), tabs);
            if (tab == "概览")
            {
                content.Children.Add(Section("记录与数据集", Facts(("评测记录 ID", s.Id), ("数据集", e.Dataset), ("数据集路径", s.Assets.Find(a => a.Key == "dataset")?.Path), ("评测结果集路径", s.Assets.Find(a => a.Key == "result")?.Path))));
                var scores = new BrowserTable("", ["评测模型", "effort", "pass", "fail", "infra", "unknown", "clean rate", "模型账号别名"], false) { Height = Math.Min(620, 34 + 33 * e.Models.Length) };
                scores.GridView.RowHeight = 33;
                scores.GridView.ColumnHeaderHeight = 32;
                string N(object? value) => value?.ToString() ?? "未记录";
                scores.SetRows(e.Models.Select(m => new TableRow(m.Model + m.Effort, [m.Model, m.Effort + (m.Cancelled ? " · 取消" : ""), N(m.Pass), N(m.Fail), N(m.Infra), N(m.Unknown), m.CleanRate == null ? "未记录" : m.CleanRate + "%", N(m.Account)])));
                content.Children.Add(Section("模型评分", Text($"模型通过率  {Snapshot.Rate(s.Passed, s.Scored)}  ({s.Passed} / {s.Scored} 有效评分)    Batch 已结束  {s.Finished} / {s.Total}    已结束未评分  {s.Finished - s.Scored}"), scores, Text("clean rate 取评分报告原值。", 12, "muted")));
                FrameworkElement Values(Dictionary<string, JsonElement> dict, params (string, string)[] names) => Facts(names.Select(pair => (pair.Item1, (object?)dict.GetValueOrDefault(pair.Item2).ToString())).ToArray());
                var job = Section("评测 Job", Values(e.Job, ("Batch Job ID", "id"), ("Run ID", "run"), ("Batch 账号", "batchAccount"), ("Batch 池", "pool"), ("任务并发数", "concurrency"), ("Batch 重试次数", "retries"), ("重新排队次数", "requeues"), ("发起入口", "source"), ("显式提交入参", "submitted")));
                var environment = Section("评测环境", Values(e.Environment, ("Skill", "skill"), ("Skill 版本", "skillVersion"), ("执行 CLI", "cli"), ("CLI 版本", "cliVersion"), ("Harbor 版本", "harborVersion"), ("运行环境", "runtime"), ("Python 版本", "python")));
                var pair = new Grid();
                pair.ColumnDefinitions.Add(new());
                pair.ColumnDefinitions.Add(new());
                pair.RowDefinitions.Add(new() { Height = GridLength.Auto });
                pair.RowDefinitions.Add(new() { Height = GridLength.Auto });
                Grid.SetColumn(environment, 1);
                pair.Children.Add(job);
                pair.Children.Add(environment);
                pair.SizeChanged += (_, _) =>
                {
                    bool stack = pair.ActualWidth < 820;
                    Grid.SetColumnSpan(job, stack ? 2 : 1);
                    Grid.SetColumn(environment, stack ? 0 : 1);
                    Grid.SetColumnSpan(environment, stack ? 2 : 1);
                    Grid.SetRow(environment, stack ? 1 : 0);
                };
                content.Children.Add(pair);
            }
            else if (tab == "关联产物")
            {
                foreach (var a in s.Assets)
                    content.Children.Add(Section(a.Label, Text(a.Path, 14, "accent"), Text("最后修改  " + Time(a.At), 12, "muted"), Text(a.Status, 12, "danger"),
                    Bar(Link("复制路径", async () => await Guard(() => { Clipboard.SetText(a.Path); return Task.CompletedTask; })), Link("查看" + a.Label, async () => await Guard(async () =>
                        Info(a.Label + " · " + vm.SourceLabel, await vm.PreviewAsync(id, a.Path)))))));
                content.Children.Add(Button("关联产物", () =>
                {
                    var label = Input("名称");
                    var path = Input("路径");
                    var dialog = new DialogWindow(this, "关联产物", Stack(Field("名称", label), Field("路径", path)));
                    dialog.Submit("保存", () => vm.AttachAsync(id, new Asset("linked", Require(label, "请输入名称。"), Require(path, "请输入路径。"), null)));
                    if (dialog.ShowDialog() == true)
                        Refresh();
                }));
            }
            else
            {
                var share = Button(s.Share == "待同步" ? "重试共享" : "登记共享", async () => await Guard(async () => { await vm.ShareAsync(id); Refresh(); }), true);
                share.IsEnabled = s.Share is "仅本地" or "待同步";
                content.Children.Add(Section("共享状态", Text(s.Share + " · " + vm.SourceLabel), Facts(("快照标识", s.Id), ("团队目录", data.Configuration.GetValueOrDefault("团队目录", "team/snapshots"))), share));
            }
            foreach (var section in content.Children.OfType<Border>())
            {
                section.Padding = new Thickness(0, 14, 0, 9);
                section.CornerRadius = new CornerRadius(0);
                section.BorderThickness = new Thickness(0, 1, 0, 0);
                Paint(section, Border.BackgroundProperty, "table-paper");
            }
            var sheet = Card(content, 28);
            Paint(sheet, Border.BackgroundProperty, "table-paper");
            host.Content = Scroll(sheet);
        }
        Refresh();
        resume = Refresh;
        return host;
    }
}
