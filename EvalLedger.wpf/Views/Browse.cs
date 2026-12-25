using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private BrowserTable CatalogTable(string module, string title, IEnumerable<string>? scope = null)
    {
        var table = new BrowserTable(title, BrowseViewModel.Headers(module));
        if (module == "数据集")
        {
            table.FormatColumn(0, 1.45, 155, "IndexName");
            string[] units = ["", "题", "个", "次", "份", "份"];
            for (int i = 1; i < units.Length; i++)
                table.GridView.Columns[i].Header += " / " + units[i];
        }
        table.SetRows(new BrowseViewModel(data).Entries(module, scope).Select(x => new TableRow(x.Key, x.Cells, () => OpenCatalogNode(x.Key))), "当前项目暂无" + module + "。");
        return table;
    }
    private FrameworkElement Browse(string name)
    {
        var index = new BrowseViewModel(data);
        var linked = index.Snapshots(name).ToList();
        var top = CatalogTable(name, name switch
        {
            "数据集" => "数据集版本",
            "模型" => "模型列表",
            "评测结果" => "评测列表",
            _ => "报告列表"
        });
        if (linked.Count == 0)
            return TableCard(top);
        var titles = name switch
        {
            "数据集" => new[] { "数据集版本", "任务集", "最近采集" },
            "模型" => ["模型配置", "推理强度", "最近采集"],
            "评测结果" => ["快照", "通过 / 已评分", "采集时间"],
            _ => ["报告", "关联快照", "采集时间"]
        };
        var lower = new BrowserTable("来自评测记录", titles);
        lower.SetRows(linked.Select(x => new TableRow(x.Key + x.Cells[0], x.Cells, () => OpenSnapshot(x.Key, x.SnapshotTab!))));
        if (!index.Entries(name).Any())
            return TableCard(lower);
        var grid = new Grid { MinHeight = 400 };
        var up = new RowDefinition();
        var down = new RowDefinition();
        grid.RowDefinitions.Add(up);
        grid.RowDefinitions.Add(new()
        {
            Height = new GridLength(Tablet.TabletDevices.Cast<TabletDevice>().Any(x => x.Type == TabletDeviceType.Touch) ? 24 : 12)
        });
        grid.RowDefinitions.Add(down);
        var divider = Named(new Thumb { Cursor = Cursors.SizeNS, Focusable = true, ToolTip = "拖动调整上下表高度 · ↑ ↓ Home End" }, "调整" + name + "上下表格高度");
        double ratio = preferences.Dividers.GetValueOrDefault(name, .8);
        divider.SetResourceReference(StyleProperty, "HorizontalGrip");
        double Available() => Math.Max(0, grid.ActualHeight - grid.RowDefinitions[1].ActualHeight - 388);
        void Size()
        {
            up.Height = new GridLength(194 + Available() * ratio);
            down.Height = new GridLength(1, GridUnitType.Star);
        }
        void SetRatio(double value)
        {
            ratio = LayoutMath.Clamp(value, 0, 1);
            preferences.Dividers[name] = ratio;
            Size();
        }
        divider.DragDelta += (_, e) => SetRatio(ratio + e.VerticalChange / Math.Max(1, Available()));
        divider.DragCompleted += (_, _) => SavePrefs();
        divider.KeyDown += (_, e) => { double? value = e.Key switch { Key.Up => ratio - .05, Key.Down => ratio + .05, Key.Home => 0, Key.End => 1, _ => (double?)null }; if (value.HasValue) { SetRatio(value.Value); SavePrefs(); e.Handled = true; } };
        grid.SizeChanged += (_, _) => Size();
        var lowerCard = TableCard(lower);
        Grid.SetRow(lowerCard, 2);
        Grid.SetRow(divider, 1);
        grid.Children.Add(TableCard(top));
        grid.Children.Add(divider);
        grid.Children.Add(lowerCard);
        var host = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = grid };
        host.SizeChanged += (_, _) => grid.Height = Math.Max(grid.MinHeight, host.ActualHeight - 1);
        return host;
    }
    private static Border TableCard(BrowserTable table)
    {
        var card = Card(table, 0);
        card.Padding = new Thickness(16, 11, 16, 5);
        Paint(card, Border.BackgroundProperty, "table-paper");
        return card;
    }
    private void OpenCatalogNode(string key)
    {
        var c = data.Catalog;
        if (c.Datasets.TryGetValue(key, out var dataset) || c.Models.ContainsKey(key))
        {
            bool isData = dataset != null;
            var name = isData ? dataset!.Name : c.Models[key].Name;
            Push(name, () =>
            {
                var scope = c.Runs.Where(x => (isData ? x.Value.Dataset : x.Value.Model) == key).Select(x => x.Key).ToArray();
                var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
                var tabs = Bar();
                void Pick(string page)
                {
                    tabs.Children.Clear();
                    string opposite = isData ? "模型" : "数据集";
                    foreach (var n in new[] { opposite, "评测结果", "分析报告", "深度分析报告" })
                        tabs.Children.Add(Button(n + "  " + new BrowseViewModel(data).Entries(n, scope).Count(), () => Pick(n), page == n));
                    if (page != opposite)
                    {
                        host.Content = CatalogTable(page, "", scope);
                        return;
                    }
                    var related = new BrowserTable(opposite, [opposite, "评测次数", "最近评测"]);
                    var groups = scope.GroupBy(k => isData ? c.Runs[k].Model : c.Runs[k].Dataset);
                    related.SetRows(groups.Select(group =>
                    {
                        var other = group.Key;
                        var runs = group.OrderByDescending(k => c.Runs[k].Date).ToArray();
                        var title = isData ? c.Models[other].Name : c.Datasets[other].Name;
                        return new TableRow(other, [title, runs.Length + " 次评测", c.Runs[runs[0]].Date], () => Push(title + " · " + runs.Length + " 次评测", () => Above(
                            Bar(Link("查看" + opposite + "资料", () => OpenCatalogNode(other))), Card(CatalogTable("评测结果", "关联评测", runs), 2))));
                    }));
                    host.Content = related;
                }
                Pick(isData ? "模型" : "数据集");
                return Card(Above(Stack(Text("关联汇总", 18, "text", true), Text(isData ? dataset!.Total + " 道样本 · " + dataset.Desc : "模型版本 · " + c.Models[key].Version, 13, "muted"), tabs), host));
            });
            return;
        }
        if (c.Runs.TryGetValue(key, out var r))
        {
            Push(BrowseViewModel.RunName(key), () =>
            {
                var d = c.Datasets[r.Dataset];
                var m = c.Models[r.Model];
                var table = new BrowserTable("逐题结果", ["题号", "样本", "评分"]);
                var state = Select("状态", ["全部", "未通过", "通过"]);
                var order = Select("题号", ["升序", "降序"]);
                void Filter()
                {
                    var rows = Enumerable.Range(1, d.Total).Where(i => state.SelectedIndex == 0 || (state.SelectedIndex == 1) == r.Miss.Contains(i));
                    if (order.SelectedIndex == 1)
                        rows = rows.Reverse();
                    table.SetRows(rows.Select(i => new TableRow(i.ToString(), [i.ToString("00"), new BrowseViewModel(data).Topic(key, i), r.Miss.Contains(i) ? "未通过" : "通过"], () => OpenSample(key, i))));
                }
                state.SelectionChanged += (_, _) => Filter();
                order.SelectionChanged += (_, _) => Filter();
                Filter();
                var related = Bar();
                foreach (var (k, p) in c.Publications.Where(x => x.Value.Refs.Contains(key)))
                    related.Children.Add(Link(p.Name, () => OpenCatalogNode(k)));
                return Above(Section("运行记录", Bar(Link(d.Name, () => OpenCatalogNode(r.Dataset)), Link(m.Name, () => OpenCatalogNode(r.Model)), Text($"通过 {d.Total - r.Miss.Length} / {d.Total} 题 · 环境 {r.Env} · {r.Date}")), related, Bar(Text("状态"), state, Text("  题号"), order)), Card(table, 3));
            });
            return;
        }
        if (c.Publications.TryGetValue(key, out var pub))
        {
            Push(pub.Name, () =>
            {
                var citations = Bar();
                foreach (var citation in pub.Citations)
                {
                    var run = citation[0].GetString()!;
                    var i = citation[1].GetInt32();
                    citations.Children.Add(Link(BrowseViewModel.RunName(run) + " · 第 " + i + " 题", () => OpenSample(run, i)));
                }
                var related = Bar();
                foreach (var k in pub.Related)
                    related.Children.Add(Link(c.Publications[k].Name, () => OpenCatalogNode(k)));
                var refs = CatalogTable("评测结果", "涉及的评测", pub.Refs);
                refs.Height = 240;
                return Scroll(Stack(Section(pub.Kind == "studies" ? "研究问题" : "本轮结论", Text(pub.Summary)), Section("分析依据与证据", Text(pub.Evidence ?? "按引用的运行与样本回查判分依据。"), citations), Card(refs), Section("关联报告", related)));
            });
        }
    }
    private void OpenSample(string key, int i)
    {
        var c = data.Catalog;
        var run = c.Runs[key];
        var dataset = c.Datasets[run.Dataset];
        Push("第 " + i + " 题 · " + new BrowseViewModel(data).Topic(key, i), () =>
        {
            var failed = run.Miss.Contains(i);
            var reports = Bar();
            foreach (var (k, p) in c.Publications.Where(x => x.Value.Citations.Any(q => q[0].GetString() == key && q[1].GetInt32() == i)))
                reports.Children.Add(Link(p.Name, () => OpenCatalogNode(k)));
            return Scroll(Stack(Section("样本与判定", Facts(("题目要求", dataset.Expectation ?? (i == 17 ? "返回空页，题面未限定状态码。" : new BrowseViewModel(data).Topic(key, i))), ("实际结果", failed ? (dataset.Mismatch ?? (i == 17 ? "返回 HTTP 204。断言只接受 200 和空数组。" : "未通过本轮断言。")) : "本轮通过该项断言。"))),
                Section("关联记录", Bar(Link(BrowseViewModel.RunName(key), () => OpenCatalogNode(key)), Link(dataset.Name, () => OpenCatalogNode(run.Dataset)), Link(c.Models[run.Model].Name, () => OpenCatalogNode(run.Model))), reports)));
        });
    }
}
