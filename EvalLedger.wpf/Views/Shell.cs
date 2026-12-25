using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private readonly WorkspaceViewModel vm;
    private readonly Preferences preferences;
    private Identity? identity => vm.User;
    private IReadOnlyList<Project> projects => vm.Projects;
    private Project project => vm.Current;
    private ProjectData data => vm.Data;
    private string module => vm.Module;
    private bool collapsed;
    private readonly WorkspaceHeader headerView = new();
    private ComboBox projectPicker => headerView.ProjectPicker;
    private readonly Border trailBar = new();
    private readonly Grid shell = new(), workspace = new();
    private readonly ColumnDefinition railColumn = new();
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel railItems = new();
    private readonly ContentControl accountHost = new();
    private readonly TextBlock status = Text("", 12, "muted");
    private readonly StackPanel crumbs = new() { Orientation = Orientation.Horizontal };
    private readonly Stack<PageEntry> history = new();
    private Action? resume;
    private string pageTitle = "";
    private int projectRequest;
    private record PageEntry(string Title, object Content, Action? Resume, IInputElement? Focus, ProjectData Version,
        List<(ScrollViewer Viewer, double Left, double Top)> Scrolls);
    private static readonly (string Name, string Icon, string Group)[] Menu = [
        ("首页","activity","工作区"),("我负责的工作","panels-top-left","工作区"),("项目知识库","files","工作区"),
        ("评测记录","file-clock","模型评测"),("数据集","files","模型评测"),("模型","box","模型评测"),("评测结果","activity","模型评测"),
        ("分析报告","file-text","模型评测"),("深度分析报告","git-compare-arrows","模型评测"),("文档对比","git-compare-arrows","已固定")];
    private string[] More => vm.PersonalClient == null
        ? ["工具目录", "工作区设置", "个人工作台", "模型验证"]
        : ["工具目录", "工作区设置", "个人工作台"];
    private void InitializeWorkspace()
    {
        SetTheme(preferences.Dark, false);
        StateChanged += (_, _) => headerView.UpdateWindowState(WindowState);
        vm.PageRequested += DisplayModule;
        vm.SignedIn += () => { windowLayout.EnterWorkspace(); BuildShell(); Navigate("首页"); };
        SourceInitialized += (_, _) =>
        {
            windowLayout = new MainWindowLayout(this, Surface);
            ShowLogin();
        };
        InputBindings.Add(new KeyBinding(new Command(_ => { if (identity != null) SearchTools(); }), Key.K, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Command(_ => { if (identity != null && history.Count > 0) Back(); }), Key.Left, ModifierKeys.Alt));
        SizeChanged += (_, _) => { if (identity != null) SizeShell(); };
        Status(status);
    }
    private void SavePrefs()
    {
        try
        {
            preferences.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "偏好仅在本次打开有效 · " + e.Message; }
    }
    private void SetTheme(bool dark, bool save = true)
    {
        preferences.Dark = dark;
        var merged = Application.Current.Resources.MergedDictionaries;
        var next = new ResourceDictionary();
        next.MergedDictionaries.Add(new ResourceDictionary { Source = Ui.ResourceUri("wpf/Colors." + (dark ? "Dark" : "Light") + ".xaml") });
        foreach (var resources in merged.Skip(1))
            next.MergedDictionaries.Add(resources);
        Application.Current.Resources = next;
        headerView.UpdateTheme(dark);
        if (save)
            SavePrefs();
    }
    private async Task Guard(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) { Info("操作未完成", e.Message); }
    }
    private void BuildShell()
    {
        if (shell.Children.Count > 0)
        {
            projectPicker.SelectionChanged -= ProjectChanged;
            projectPicker.ItemsSource = projects;
            projectPicker.SelectedItem = project;
            projectPicker.SelectionChanged += ProjectChanged;
            Surface.Content = shell;
            SizeShell();
            PaintRail();
            return;
        }
        shell.Children.Clear();
        shell.RowDefinitions.Clear();
        Paint(shell, Panel.BackgroundProperty, "bg");
        shell.RowDefinitions.Add(new()
        {
            Height = new GridLength(43)
        });
        shell.RowDefinitions.Add(new());
        projectPicker.ItemsSource = projects;
        projectPicker.SelectedItem = project;
        projectPicker.SelectionChanged += ProjectChanged;
        headerView.Search.Click += (_, _) => SearchTools();
        headerView.Theme.Click += (_, _) => SetTheme(!preferences.Dark);
        shell.Children.Add(headerView);
        workspace.Children.Clear();
        workspace.ColumnDefinitions.Clear();
        workspace.ColumnDefinitions.Add(railColumn);
        workspace.ColumnDefinitions.Add(new()
        {
            Width = new GridLength(4)
        });
        workspace.ColumnDefinitions.Add(new());
        var rail = new DockPanel();
        Paint(rail, Panel.BackgroundProperty, "nav-paper");
        DockPanel.SetDock(accountHost, Dock.Bottom);
        rail.Children.Add(accountHost);
        rail.Children.Add(Scroll(railItems));
        workspace.Children.Add(rail);
        var grip = CreateRailGrip();
        Grid.SetColumn(grip, 1);
        workspace.Children.Add(grip);
        var inner = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
        var trail = new ScrollViewer { Content = crumbs, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalAlignment = VerticalAlignment.Center };
        trailBar.Child = trail;
        trailBar.Height = 42;
        trailBar.Padding = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(trailBar, Dock.Top);
        inner.Children.Add(trailBar);
        inner.Children.Add(body);
        Grid.SetColumn(inner, 2);
        workspace.Children.Add(inner);
        Grid.SetRow(workspace, 1);
        shell.Children.Add(workspace);
        Surface.Content = shell;
        collapsed = preferences.Collapsed ?? (ActualWidth <= 1100);
        SizeShell();
        PaintRail();
    }
    private const double CollapsedRailWidth = 56;
    private double MaxRailWidth => Math.Max(CollapsedRailWidth, Math.Min(360, ActualWidth * .4));
    private double MinExpandedRailWidth => Math.Min(144, MaxRailWidth);
    private Thumb CreateRailGrip()
    {
        var grip = Named(new Thumb { Cursor = Cursors.SizeWE, Focusable = true, ToolTip = "收展导航栏 · 左右键调整宽度" }, "收展或调整导航栏");
        grip.SetResourceReference(StyleProperty, "SidebarGrip");
        double startWidth = 0;
        double? dragWidth = null;
        bool startedCollapsed = false;
        grip.DragStarted += (_, _) =>
        {
            startWidth = grip.TranslatePoint(new Point(), workspace).X;
            startedCollapsed = collapsed;
            dragWidth = null;
        };
        grip.DragDelta += (_, e) =>
        {
            // Thumb reports displacement relative to its moving origin. Resolve it in the stationary grid.
            double target = grip.TranslatePoint(new Point(e.HorizontalChange, 0), workspace).X;
            if (dragWidth == null && Math.Abs(target - startWidth) < SystemParameters.MinimumHorizontalDragDistance)
                return;
            dragWidth = LayoutMath.Clamp(target, CollapsedRailWidth, MaxRailWidth);
            double labelThreshold = collapsed ? MinExpandedRailWidth : Math.Min(120, MinExpandedRailWidth);
            SetRailCollapsed(dragWidth.Value < labelThreshold);
            railColumn.Width = new GridLength(dragWidth.Value);
        };
        grip.DragCompleted += (_, e) =>
        {
            if (e.Canceled)
            {
                SetRailCollapsed(startedCollapsed);
                SizeShell();
            }
            else if (dragWidth.HasValue)
                CommitRail(collapsed, dragWidth);
            else
                CommitRail(!collapsed);
        };
        grip.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
                CommitRail(!collapsed);
            else if (e.Key is Key.Left or Key.Right)
            {
                double width = railColumn.Width.Value;
                bool fold = e.Key == Key.Left && (collapsed || width <= MinExpandedRailWidth);
                CommitRail(fold, width + (e.Key == Key.Right ? 8 : -8));
            }
            else return;
            e.Handled = true;
        };
        return grip;
    }
    private void SizeShell()
    {
        if (shell.RowDefinitions.Count == 0)
            return;
        shell.RowDefinitions[0].Height = new GridLength(ActualWidth <= 670 ? 46 : 43);
        railColumn.Width = new GridLength(collapsed ? CollapsedRailWidth : LayoutMath.Clamp(preferences.RailWidth, MinExpandedRailWidth, MaxRailWidth));
    }
    private void SetRailCollapsed(bool value)
    {
        if (collapsed == value) return;
        collapsed = value;
        PaintRail();
    }
    private void CommitRail(bool fold, double? width = null)
    {
        if (!fold && width.HasValue)
            preferences.RailWidth = LayoutMath.Clamp(width.Value, MinExpandedRailWidth, MaxRailWidth);
        SetRailCollapsed(fold);
        preferences.Collapsed = fold;
        SizeShell();
        SavePrefs();
    }
    private void PaintRail()
    {
        const double iconSize = 32;
        const double iconInset = (CollapsedRailWidth - iconSize) / 2;
        const double buttonInset = 6;
        const double contentInset = iconInset - buttonInset;
        railItems.Children.Clear();
        var mark = Card(Icon("network", 20, "nav-ink"), 6);
        mark.Width = mark.Height = iconSize;
        mark.CornerRadius = new CornerRadius(9);
        mark.BorderThickness = new Thickness(0);
        Paint(mark, Border.BackgroundProperty, "nav-mark");
        var team = Text(vm.PersonalClient != null ? vm.SourceLabel : identity!.Team, 14, "nav-ink", true);
        team.TextWrapping = TextWrapping.NoWrap;
        team.TextTrimming = TextTrimming.CharacterEllipsis;
        team.Margin = new Thickness(9, 0, 0, 0);
        var identityBar = new DockPanel { ToolTip = identity!.Team };
        identityBar.Children.Add(mark);
        identityBar.Children.Add(team);
        team.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        identityBar.Margin = new Thickness(iconInset, 16, 0, 14);
        railItems.Children.Add(identityBar);
        foreach (var group in Menu.GroupBy(x => x.Group))
        {
            if (group.Key != "工作区")
            {
                var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
                Paint(rule, Border.BackgroundProperty, "nav-edge");
                var groupLabel = Text(group.Key, 11, "nav-muted");
                groupLabel.Margin = new Thickness(0, 0, 9, 0);
                var heading = new DockPanel { Margin = new Thickness(15, 14, 12, 8) };
                if (!collapsed)
                    heading.Children.Add(groupLabel);
                heading.Children.Add(rule);
                railItems.Children.Add(heading);
            }
            foreach (var entry in group)
            {
                bool active = module == entry.Name;
                var btn = Button(entry.Name, () => { });
                btn.SetBinding(ButtonBase.CommandProperty, nameof(vm.Navigate));
                btn.CommandParameter = entry.Name;
                btn.MinHeight = 39;
                btn.Margin = new Thickness(buttonInset, 2, buttonInset, 2);
                btn.Padding = new Thickness(contentInset, 1, collapsed ? 0 : contentInset, 1);
                btn.HorizontalContentAlignment = collapsed ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                btn.BorderThickness = new Thickness(0);
                Paint(btn, Control.BackgroundProperty, active ? "nav-wash" : "nav-paper");
                var icon = Card(Icon(entry.Icon, 18, active ? "nav-on-key" : "nav-ink"), 5);
                icon.Width = icon.Height = iconSize;
                icon.BorderThickness = new Thickness(0);
                Paint(icon, Border.BackgroundProperty, active ? "nav-key" : "nav-paper");
                icon.CornerRadius = new CornerRadius(8);
                if (collapsed)
                    btn.Content = icon;
                else
                {
                    var name = Text(entry.Name, 13, active ? "nav-key" : "nav-ink", active);
                    name.Margin = new Thickness(9, 0, 0, 0);
                    name.TextWrapping = TextWrapping.NoWrap;
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    var row = new DockPanel();
                    row.Children.Add(icon);
                    row.Children.Add(name);
                    btn.Content = row;
                }
                btn.ToolTip = entry.Name;
                if (active)
                    AutomationProperties.SetItemStatus(btn, "当前页面");
                btn.GotKeyboardFocus += (_, _) => { if (collapsed) ToolTipService.SetIsEnabled(btn, true); if (collapsed && btn.ToolTip is string s) { var tip = new ToolTip { Content = s, PlacementTarget = btn, Placement = PlacementMode.Right }; btn.ToolTip = tip; tip.IsOpen = true; } };
                btn.LostKeyboardFocus += (_, _) => { if (btn.ToolTip is ToolTip tip) { tip.IsOpen = false; btn.ToolTip = entry.Name; } };
                if (entry.Name == "首页")
                    BindHomeMenu(btn);
                railItems.Children.Add(btn);
            }
        }
        var account = Button("我的账号", Account);
        FrameworkElement avatar;
        if (vm.PersonalClient != null)
        {
            var person = Icon("account", 16, "nav-key");
            person.HorizontalAlignment = HorizontalAlignment.Center;
            var circle = Card(person, 0);
            circle.CornerRadius = new CornerRadius(iconSize / 2);
            circle.BorderThickness = new Thickness(0);
            Paint(circle, Border.BackgroundProperty, "nav-wash");
            avatar = circle;
        }
        else
        {
            avatar = Image("assets/account-avatar.png", iconSize, iconSize);
            avatar.Clip = new EllipseGeometry(new Point(iconSize / 2, iconSize / 2), iconSize / 2, iconSize / 2);
        }
        avatar.Width = avatar.Height = iconSize;
        var actor = Text(identity.Name.Split('\\').Last(), 13, "text", true);
        actor.TextWrapping = TextWrapping.NoWrap;
        actor.TextTrimming = TextTrimming.CharacterEllipsis;
        var nameBlock = Stack(actor, Text("我的账号", 11, "nav-muted"));
        nameBlock.Margin = new Thickness(7, 0, 0, 0);
        nameBlock.VerticalAlignment = VerticalAlignment.Center;
        account.MinHeight = 50;
        account.Margin = new Thickness(buttonInset, 4, buttonInset, 9);
        account.Padding = new Thickness(contentInset, 2, collapsed ? 0 : contentInset, 2);
        account.HorizontalContentAlignment = collapsed ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        account.BorderThickness = new Thickness(0);
        Paint(account, Control.BackgroundProperty, "nav-paper");
        if (collapsed)
            account.Content = avatar;
        else
        {
            var row = new DockPanel();
            row.Children.Add(avatar);
            row.Children.Add(nameBlock);
            account.Content = Ends(row, Icon("chevron-right", 12));
        }
        account.ToolTip = identity.Name + " · " + vm.SourceLabel + " · 项目管理";
        accountHost.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = account };
        Paint(footer, Border.BorderBrushProperty, "nav-edge");
        accountHost.Content = footer;
    }
    private async void ProjectChanged(object sender, SelectionChangedEventArgs e)
    {
        if (projectPicker.SelectedItem is not Project next)
            return;
        await Guard(() => OpenProject(next));
    }
    private async Task OpenProject(Project next)
    {
        var request = ++projectRequest;
        try
        {
            if (!await vm.SwitchAsync(next))
                return;
            preferences.Project = next.Id;
            SavePrefs();
            Navigate(module);
        }
        catch { if (request == projectRequest) projectPicker.SelectedItem = project; throw; }
    }
    private void Navigate(string name) => vm.Navigate.Execute(name);
    private void DisplayModule(string name)
    {
        history.Clear();
        resume = null;
        pageTitle = name;
        body.Content = name switch
        {
            "首页" => Home(),
            "我负责的工作" => WorkList(),
            "项目知识库" => Knowledge(),
            "评测记录" => Records(),
            "文档对比" => Comparison(),
            "工作区设置" => Settings(),
            "工具目录" => CatalogPage(),
            "个人工作台" => Workbench(),
            "模型验证" => ModelCheck(),
            _ => Browse(name)
        };
        Trail();
        PaintRail();
    }
    private void Push(string title, Func<FrameworkElement> build)
    {
        var scrolls = Descendants<ScrollViewer>(body).Select(v => (v, v.HorizontalOffset, v.VerticalOffset)).ToList();
        history.Push(new(pageTitle, body.Content, resume, Keyboard.FocusedElement, data, scrolls));
        resume = null;
        pageTitle = title;
        body.Content = build();
        Trail();
    }
    private void Back()
    {
        if (history.Count == 0)
            return;
        var p = history.Pop();
        pageTitle = p.Title;
        body.Content = p.Content;
        resume = p.Resume;
        if (p.Version != data)
            resume?.Invoke();
        Trail();
        Dispatcher.BeginInvoke(() =>
        {
            if (body.Content != p.Content)
                return;
            if (p.Focus is UIElement element && element.IsVisible)
                element.Focus();
            foreach (var (viewer, left, top) in p.Scrolls)
            {
                viewer.ScrollToHorizontalOffset(left);
                viewer.ScrollToVerticalOffset(top);
            }
        }, DispatcherPriority.Input);
    }
    private void Trail()
    {
        trailBar.Height = pageTitle == "首页" ? 8 : 42;
        crumbs.Visibility = pageTitle == "首页" ? Visibility.Collapsed : Visibility.Visible;
        crumbs.Children.Clear();
        crumbs.Children.Add(Text("首页", 12, "muted"));
        var paths = history.Reverse().ToList();
        void ReturnTo(int index)
        {
            int count = paths.Count - index;
            for (int j = 0; j < count; j++)
                Back();
        }
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths.Count >= 4 && i > 0 && i < paths.Count - 1)
            {
                if (i != 1)
                    continue;
                var more = Link("…", () => { });
                Named(more, "展开查看路径");
                var menu = new ContextMenu();
                for (int j = 1; j < paths.Count - 1; j++)
                {
                    int target = j;
                    var item = new MenuItem { Header = paths[j].Title };
                    item.Click += (_, _) => ReturnTo(target);
                    menu.Items.Add(item);
                }
                more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
                crumbs.Children.Add(more);
                continue;
            }
            int index = i;
            crumbs.Children.Add(Text("   ›   ", 12, "muted"));
            crumbs.Children.Add(Link(paths[i].Title, () => ReturnTo(index)));
        }
        if (pageTitle != "首页")
            crumbs.Children.Add(Text("   ›   " + pageTitle, 13, "text", true));
        if (paths.Count > 0)
        {
            var back = Link("‹", Back);
            Named(back, "返回" + paths[paths.Count - 1].Title);
            crumbs.Children.Insert(0, back);
        }
    }
    private void Account()
    {
        var items = Stack(Text(identity!.Name + " · " + identity.Team, 16, "text", true), Text(vm.SourceLabel, 12, "muted"));
        DialogWindow? dialog = null;
        void Command(string label, Action action) => items.Children.Add(Button(label, () => { dialog!.Close(); action(); }));
        items.Children.Add(Text("项目管理", 15, "text", true));
        foreach (var p in projects)
            Command("重命名 · " + p.Name, () => EditProject(p));
        Command("创建项目", () => EditProject(null));
        Command("工具目录", () => Navigate("工具目录"));
        Command("工作区设置", () => Navigate("工作区设置"));
        Command("退出登录", async () => await Guard(LeaveWorkspace));
        dialog = new(this, "我的账号", items);
        dialog.ShowDialog();
    }
    private async Task LeaveWorkspace()
    {
        if (recordingPanel != null) await recordingPanel.FinishBeforeLeavingAsync();
        ++projectRequest;
        await vm.SignOutAsync();
        history.Clear();
        body.Content = null;
        projectPicker.SelectionChanged -= ProjectChanged;
        ShowLogin();
    }
    private void EditProject(Project? current)
    {
        var box = Input("项目名称", current?.Name ?? "");
        var form = new DialogWindow(this, current == null ? "创建项目" : "重命名项目", Field("项目名称", box));
        form.Submit("保存", async () =>
        {
            Require(box, "请输入项目名称。");
            projectPicker.SelectionChanged -= ProjectChanged;
            Project saved;
            try
            {
                saved = await vm.SaveProjectAsync(current?.Id, box.Text);
            }
            catch { projectPicker.SelectionChanged += ProjectChanged; throw; }
            var target = current == null || project.Id == saved.Id ? saved : projects.Single(p => p.Id == project.Id);
            projectPicker.ItemsSource = projects;
            projectPicker.SelectedItem = target;
            projectPicker.SelectionChanged += ProjectChanged;
            await OpenProject(target);
        });
        form.ShowDialog();
    }
    private void SearchTools()
    {
        var query = Input("查找工具");
        var list = Named(new ListBox { MinHeight = 150, MaxHeight = 330 }, "工具搜索结果");
        var dialog = new DialogWindow(this, "查找工具", Stack(query, list));
        void Refresh()
        {
            list.ItemsSource = Menu.Select(x => x.Name).Concat(More).Where(n => SearchMatch(n, query.Text)).ToArray();
            list.SelectedIndex = 0;
        }
        void Open()
        {
            if (list.SelectedItem is string n)
            {
                dialog.Close();
                Navigate(n);
            }
        }
        query.TextChanged += (_, _) => Refresh();
        query.KeyDown += (_, e) => { if (e.Key == Key.Down) { list.Focus(); e.Handled = true; } if (e.Key == Key.Enter) { Open(); e.Handled = true; } };
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Open(); };
        list.MouseDoubleClick += (_, _) => Open();
        Refresh();
        dialog.ShowDialog();
    }
    private static bool SearchMatch(string name, string term)
    {
        var words = name switch
        {
            "评测记录" => "快照 成绩 Batch 采集 产物",
            "我负责的工作" => "任务 缺陷 跟进",
            "文档对比" => "文件 目录 文本 差异",
            "项目知识库" => "心得 经验",
            "工作区设置" => "配置 主题 备份 恢复",
            _ => ""
        };
        return (name + words).Contains(term.Trim(), StringComparison.OrdinalIgnoreCase);
    }
    private void Info(string title, string message) => new DialogWindow(this, title, Text(message)).ShowDialog();
    private static FrameworkElement Field(string name, FrameworkElement input)
    {
        var label = Text(name, 13, "muted", true);
        label.Margin = new Thickness(2, 9, 2, 3);
        return Stack(label, input);
    }
    private static string Require(TextBox box, string message)
    {
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            box.Focus();
            throw new ArgumentException(message);
        }
        return box.Text.Trim();
    }
}
