using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private static void Bind(FrameworkElement target, DependencyProperty property, object source, string name, BindingMode mode = BindingMode.TwoWay) =>
        target.SetBinding(property, new Binding(name) { Source = source, Mode = mode, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
    private static string Time(DateTimeOffset? date) => date?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "未记录";
    private static TextBox SearchBox(string label, object model, string property)
    {
        var box = Input(label);
        box.MinWidth = 170;
        box.SetResourceReference(StyleProperty, "SearchField");
        Bind(box, TextBox.TextProperty, model, property);
        return box;
    }
    private static void Choose(ComboBox control, object model, string field) => Bind(control, ComboBox.SelectedItemProperty, model, field);
    private FrameworkElement WorkList()
    {
        var list = new WorkListViewModel(vm);
        var table = new BrowserTable("", ["ID", "类型", "标题", "状态", "优先级", "负责人", "最近更新"], false, 2);
        table.GridView.RowHeight = 62;
        table.GridView.ColumnHeaderHeight = 39;
        table.FormatColumn(0, .65, 62);
        table.FormatColumn(1, .85, 74, "WorkType");
        table.FormatColumn(2, 4.65, 220, "WorkTitle");
        table.FormatColumn(3, .98, 76, "WorkStatus");
        table.FormatColumn(4, .85, 68);
        table.FormatColumn(5, .95, 82, "WorkOwner");
        table.FormatColumn(6, 1, 98);
        var term = SearchBox("搜索 ID、标题或进展", list, "Term");
        var type = Select("按类型筛选", ["全部类型", "任务", "缺陷"]);
        Choose(type, list, "Type");
        var tabs = Bar();
        var empty = Link("", () => { if (list.Filtered) list.Reset(); else EditWork(null); });
        var filters = Toolbar(tabs, Bar(term, type, Button("＋ 新建工作项", () => EditWork(null), true)), 860);
        filters.Margin = new Thickness(12, 4, 10, 0);
        var grid = new DockPanel();
        DockPanel.SetDock(filters, Dock.Top);
        grid.Children.Add(filters);
        DockPanel.SetDock(empty, Dock.Bottom);
        grid.Children.Add(empty);
        grid.Children.Add(table);
        void Refresh()
        {
            var rows = list.Rows.ToList();
            table.SetRows(rows.Select(x => new TableRow(x.Id, [x.Number.ToString(), WorkListViewModel.TypeName(x), x.Title, WorkListViewModel.Stages[x.Latest.Status], WorkListViewModel.Priorities[x.Priority], x.Owner, x.Latest.At.ToString("MM-dd HH:mm")], () => Push("#" + x.Number, () => WorkDetail(x.Id)), x.Progress.Note, System.Globalization.StringInfo.GetNextTextElement(x.Owner))), "没有匹配的工作项");
            tabs.Children.Clear();
            foreach (var s in new[] { "全部" }.Concat(WorkListViewModel.Stages))
            {
                var count = list.Matches.Count(x => s == "全部" || WorkListViewModel.Stages[x.Latest.Status] == s);
                tabs.Children.Add(Tab(s + "  " + count, () => list.Stage = s, list.Stage == s));
            }
            empty.Content = list.Filtered ? "清除筛选" : "登记第一项工作";
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        list.PropertyChanged += (_, e) => { if (e.PropertyName == "Rows") Refresh(); };
        Refresh();
        resume = Refresh;
        return Card(grid, 1);
    }
    private FrameworkElement WorkDetail(string id)
    {
        var host = new ContentControl();
        bool showHistory = false;
        void Refresh()
        {
            var x = data.Work.Single(w => w.Id == id);
            var actions = Bar(Button("编辑工作项", () => EditWork(x, refresh: Refresh)));
            if (x.Latest.Status != 2)
                actions.Children.Add(Button("＋ 记录进展", () => EditWork(x, true, Refresh), true));
            var summary = Section(WorkListViewModel.TypeName(x) + "   #" + x.Number, Ends(Text(x.Title, 23, "text", true), actions),
                Facts(("状态", WorkListViewModel.Stages[x.Latest.Status]), ("负责人", x.Owner), ("优先级", WorkListViewModel.Priorities[x.Priority]), ("项目", project.Name)));
            var stack = Stack(summary, Bar(Button("详情", () => { showHistory = false; Refresh(); }, !showHistory), Button("历史记录   " + x.Updates.Count, () => { showHistory = true; Refresh(); }, showHistory)));
            if (showHistory)
            {
                foreach (var u in x.Updates.AsEnumerable().Reverse())
                    stack.Children.Add(Section(u.Kind == "edit" ? "编辑工作项" : WorkListViewModel.Stages[u.Status], Text(u.Note), Text(u.By + " · " + Time(u.At), 12, "muted")));
            }
            else
            {
                stack.Children.Add(Section("工作描述", Text(x.Body)));
                stack.Children.Add(Section("最近进展", Text(x.Progress.Note), Text(Time(x.Progress.At), 12, "muted")));
                stack.Children.Add(Section("关联证据", EvidenceLink(x.Ref)));
                stack.Children.Add(Section("登记信息", Facts(("登记人", x.By), ("登记时间", Time(x.Updates[0].At)), ("最近更新", Time(x.Latest.At)))));
            }
            host.Content = Scroll(stack);
        }
        Refresh();
        resume = Refresh;
        return host;
    }
    private Dictionary<string, string> EvidenceOptions()
    {
        var options = new Dictionary<string, string> { { "", "无关联证据" } };
        if (data.Catalog.Runs.ContainsKey("r104"))
        {
            options.Add("result", "R-104 · 复测结果集");
            options.Add("sample", "R-103 · 第 17 题 / 空页响应");
            options.Add("report", "空页响应的判分分歧");
        }
        foreach (var s in data.Snapshots)
            options["snap:" + s.Id] = s.Title + " · " + s.Id;
        foreach (var (key, p) in data.Catalog.Publications)
            options["pub:" + key] = p.Name + " · " + key;
        return options;
    }
    private FrameworkElement EvidenceLink(string key)
    {
        if (key == "")
            return Text("尚未关联证据", 13, "muted");
        return Link(EvidenceOptions().GetValueOrDefault(key, "关联证据"), () =>
        {
            if (key.StartsWith("snap:"))
                OpenSnapshot(key.Substring(5));
            else if (key == "sample")
                OpenSample("r103", 17);
            else if (key == "result")
                OpenCatalogNode("r104");
            else
                OpenCatalogNode(key == "report" ? "empty" : key.Substring(4));
        });
    }
    private FrameworkElement EvidenceField(DeskEditorViewModel editor)
    {
        var box = Named(new ComboBox { ItemsSource = EvidenceOptions(), DisplayMemberPath = "Value", SelectedValuePath = "Key" }, "关联证据");
        Bind(box, ComboBox.SelectedValueProperty, editor, "Evidence");
        return Field("关联证据", box);
    }
    private static TextBox EditField(string name, DeskEditorViewModel model, string property, bool multi = false)
    {
        var box = Input(name, "", multi);
        Bind(box, TextBox.TextProperty, model, property);
        return box;
    }
    private void EditWork(WorkItem? item, bool progress = false, Action? refresh = null)
    {
        var editor = new DeskEditorViewModel
        {
            Title = item?.Title ?? "",
            Body = item?.Body ?? "",
            Evidence = item?.Ref ?? "",
            Type = item == null ? "任务" : WorkListViewModel.TypeName(item),
            Priority = WorkListViewModel.Priorities[item?.Priority ?? 0],
            Stage = WorkListViewModel.Stages[item?.Latest.Status ?? 0]
        };
        var title = EditField("标题", editor, "Title");
        var note = EditField("进展说明", editor, "Progress", true);
        var fields = Stack();
        if (progress)
        {
            var stage = Select("状态", WorkListViewModel.Stages);
            Choose(stage, editor, "Stage");
            fields.Children.Add(Field("状态", stage));
            fields.Children.Add(Field("进展说明", note));
        }
        else
        {
            var type = Select("类型", ["任务", "缺陷"]);
            Choose(type, editor, "Type");
            var priority = Select("优先级", WorkListViewModel.Priorities);
            Choose(priority, editor, "Priority");
            fields.Children.Add(Field("标题", title));
            fields.Children.Add(Bar(Field("类型", type), Field("优先级", priority)));
            fields.Children.Add(Field("工作描述", EditField("工作描述", editor, "Body", true)));
            fields.Children.Add(EvidenceField(editor));
        }
        var dialog = new DialogWindow(this, progress ? "记录进展" : item == null ? "新建工作项" : "编辑工作项", fields);
        dialog.Submit("保存", async () => { Require(progress ? note : title, progress ? "请填写进展说明。" : "请填写标题。"); await editor.SaveWork(vm, item, progress); (refresh ?? resume)?.Invoke(); });
        dialog.ShowDialog();
    }
    private FrameworkElement Knowledge()
    {
        var index = new KnowledgeViewModel(vm);
        var query = SearchBox("搜索标题或正文", index, "Term");
        var list = Stack();
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var count = Text("", 12, "muted");
        void Edit(Note? n)
        {
            var editor = new DeskEditorViewModel { Title = n?.Title ?? "", Body = n?.Body ?? "", Evidence = n?.Ref ?? "" };
            var title = EditField("标题", editor, "Title");
            var content = EditField("正文", editor, "Body", true);
            var dialog = new DialogWindow(this, n == null ? "写心得" : "编辑心得", Stack(Field("标题", title), Field("正文", content), EvidenceField(editor)));
            dialog.Submit("保存", async () => { Require(title, "请填写标题。"); Require(content, "请填写正文。"); var saved = await editor.SaveNote(vm, n); index.Term = ""; index.Selected = saved; index.Refresh(); });
            dialog.ShowDialog();
        }
        void Refresh()
        {
            list.Children.Clear();
            var rows = index.Rows.ToList();
            count.Text = rows.Count + " 篇";
            foreach (var n in rows)
            {
                var btn = Button(n.Title, () => index.Selected = n);
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var excerpt = Text(n.Body.Replace("\n", " "), 13, "muted");
                excerpt.TextWrapping = TextWrapping.NoWrap;
                excerpt.TextTrimming = TextTrimming.CharacterEllipsis;
                var title = Text(n.Title, 14, "text", true);
                excerpt.Margin = new Thickness(0, 5, 0, 9);
                btn.Content = Stack(title, excerpt, Ends(Text(n.By, 12, "muted"), Text((n.UpdatedAt ?? n.At).ToString("MM-dd HH:mm"), 11, "muted")));
                btn.Margin = new Thickness(0);
                btn.BorderThickness = new Thickness(3, 0, 0, 1);
                Paint(btn, Control.BorderBrushProperty, n.Id == index.Selected?.Id ? "accent" : "line");
                Paint(btn, Control.BackgroundProperty, "surface");
                btn.Padding = new Thickness(14, 14, 14, 14);
                if (n.Id == index.Selected?.Id)
                    Paint(btn, Control.BackgroundProperty, "selected");
                list.Children.Add(btn);
            }
            if (rows.Count == 0)
                list.Children.Add(Text(index.Term.Length > 0 ? "没有找到包含该关键词的心得。" : "这个项目还没有心得。"));
            if (index.Selected is not { } selected)
            {
                detail.Content = Text("选择一条心得查看原文。");
                return;
            }
            var prose = Text(selected.Body, 15);
            prose.MaxWidth = 760;
            prose.HorizontalAlignment = HorizontalAlignment.Left;
            prose.LineHeight = 28;
            prose.Margin = new Thickness(0, 24, 0, 24);
            var heading = Text(selected.Title, 27, "text", true);
            heading.Margin = new Thickness(0, 13, 0, 9);
            var byline = Text("作者  " + selected.By + "     记录于  " + Time(selected.At) + (selected.UpdatedAt == null ? "" : "   最近编辑  " + Time(selected.UpdatedAt)), 12, "muted");
            var evidence = Card(Bar(Icon("files", 15, "muted"), Text("   关联证据  ", 13, "muted"), EvidenceLink(selected.Ref)), 7);
            detail.Content = Scroll(Stack(Ends(Bar(Icon("file-text", 15, "muted"), Text("   项目心得", 12, "muted")), Button("编辑心得", () => Edit(selected))), heading, byline, prose, evidence));
        }
        count.Margin = new Thickness(8, 0, 0, 0);
        var listHeader = Stack(Ends(Bar(Text("项目心得", 16, "text", true), count), Button("＋ 写心得", () => Edit(null), true)), query);
        listHeader.Margin = new Thickness(12, 7, 12, 9);
        var left = Card(Above(listHeader, Scroll(list)), 0);
        left.CornerRadius = new CornerRadius(0);
        left.BorderThickness = new Thickness(0, 0, 1, 0);
        var right = Card(detail, 0);
        right.BorderThickness = new Thickness(0);
        Paint(right, Border.BackgroundProperty, "table-paper");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new());
        grid.RowDefinitions.Add(new());
        grid.RowDefinitions.Add(new());
        grid.Children.Add(left);
        grid.Children.Add(right);
        grid.SizeChanged += (_, _) =>
        {
            bool narrow = grid.ActualWidth <= 720;
            right.Padding = new Thickness(narrow ? 16 : 38);
            left.BorderThickness = narrow ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
            grid.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(Math.Max(290, grid.ActualWidth * .34));
            grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            grid.RowDefinitions[0].Height = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
            grid.RowDefinitions[1].Height = new GridLength(narrow ? 1.4 : 0, GridUnitType.Star);
            Grid.SetColumn(right, narrow ? 0 : 1);
            Grid.SetRow(right, narrow ? 1 : 0);
        };
        index.PropertyChanged += (_, _) => Refresh();
        Refresh();
        resume = index.Refresh;
        return Card(grid, 1);
    }
}
