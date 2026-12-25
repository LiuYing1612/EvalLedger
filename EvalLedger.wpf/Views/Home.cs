using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private Action? editHome;
    private readonly Dictionary<string, BoardLayoutViewModel> boards = [];
    private void BindHomeMenu(Button button)
    {
        var menu = new ContextMenu();
        var action = new MenuItem { Header = "编辑首页布局" };
        action.Click += (_, _) => { if (module != "首页") Navigate("首页"); editHome?.Invoke(); };
        menu.Items.Add(action);
        button.ContextMenu = menu;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        timer.Tick += (_, _) => { timer.Stop(); menu.PlacementTarget = button; menu.IsOpen = true; };
        button.PreviewMouseLeftButtonDown += (_, _) => timer.Start();
        button.PreviewMouseLeftButtonUp += (_, _) => timer.Stop();
        button.MouseLeave += (_, _) => timer.Stop();
        button.Unloaded += (_, _) => timer.Stop();
        button.KeyDown += (_, e) => { if (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) { menu.PlacementTarget = button; menu.IsOpen = true; e.Handled = true; } };
    }
    private FrameworkElement Home()
    {
        var state = new HomeViewModel(data, id => OpenSnapshot(id));
        if (!boards.TryGetValue(project.Id, out var layout))
            boards[project.Id] = layout = new(preferences.Boards.GetValueOrDefault(project.Id));
        bool showStart = vm.PersonalClient != null && state.Selected == null && !state.Multiple &&
                         !state.Feed.Any() && !layout.IsCustom;
        if (showStart && !layout.Editing)
        {
            editHome = () =>
            {
                layout.FitDefault(body.ActualHeight);
                layout.Begin();
                body.Content = Home();
            };
            return new ProjectStartView(new ProjectStartViewModel(vm, RegisterSnapshot, ImportSnapshot,
                error => Info("导入未完成", error.Message)));
        }
        var board = new Canvas { VerticalAlignment = VerticalAlignment.Top };
        var editor = Bar();
        var scroller = Scroll(board);
        var root = Above(editor, scroller);
        var trendHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var distHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void Chart()
        {
            var s = state.Selected;
            if (s == null)
            {
                trendHost.Content = Stack(Text("评测趋势", 18, "text", true), Text("保存第一份评测快照后，即可查看趋势。"), Link("打开评测记录", () => Navigate("评测记录")));
                distHost.Content = Stack(Text("状态分布", 18, "text", true), Text("当前项目暂无评测快照。"));
                return;
            }
            trendHost.Content ??= new TrendView(state);
            var ring = new Grid { Width = 146, Height = 146, Margin = new Thickness(0, 0, 0, 16) };
            var canvas = new Canvas();
            ring.Children.Add(canvas);
            double start = -90;
            foreach (var part in state.Distribution)
            {
                if (part.Count <= 0 || s.Total == 0)
                    continue;
                double degrees = 360.0 * part.Count / s.Total;
                Point At(double a) => new(73 + 63 * Math.Cos(a * Math.PI / 180), 73 + 63 * Math.Sin(a * Math.PI / 180));
                var arc = new PathFigure { StartPoint = At(start) };
                arc.Segments.Add(new ArcSegment(At(start + Math.Max(.01, degrees - 2.2)), new Size(63, 63), 0, degrees > 180, SweepDirection.Clockwise, true));
                var segment = new Path { Data = new PathGeometry([arc]), StrokeThickness = 15 };
                Paint(segment, Shape.StrokeProperty, part.Brush);
                canvas.Children.Add(segment);
                start += degrees;
            }
            var total = Stack(Text(s.Total.ToString(), 33, "text", true), Text("组合总数", 12, "muted"));
            foreach (TextBlock line in total.Children)
                line.TextAlignment = TextAlignment.Center;
            total.HorizontalAlignment = HorizontalAlignment.Center;
            total.VerticalAlignment = VerticalAlignment.Center;
            ring.Children.Add(total);
            var summary = Stack(ring);
            foreach (var part in state.Distribution)
            {
                var swatch = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0) };
                Paint(swatch, Border.BackgroundProperty, part.Brush);
                var percentage = Text(Snapshot.Rate(part.Count, s.Total), 11, "muted");
                percentage.Width = 57;
                percentage.TextAlignment = TextAlignment.Right;
                var row = Ends(Bar(swatch, Text(part.Name, 13)), Bar(Text(part.Count.ToString(), 13, "text", true), percentage));
                row.Margin = new Thickness(0, 3, 0, 3);
                summary.Children.Add(row);
            }
            summary.VerticalAlignment = VerticalAlignment.Center;
            var stamp = Text("快照采集于 " + s.At.ToString("MM-dd HH:mm:ss"), 12, "muted");
            stamp.Margin = new Thickness(0, 5, 0, 0);
            distHost.Content = Above(Stack(Text("配置组合状态分布", 18, "text", true), stamp), summary);
        }
        state.PropertyChanged += (_, e) => { if (e.PropertyName == "Selected") Chart(); };
        Chart();
        var recent = new BrowserTable("", ["评测", "采集时间", "通过 / 已评分", "通过率"], false, 0);
        recent.FormatColumn(1, 1.25, 130);
        recent.SetRows(data.Snapshots.Take(6).Select(s => new TableRow(s.Id, [s.Title, s.At.ToLocalTime().ToString("MM-dd HH:mm:ss"), s.ScoreCounts, s.ScoreRate], () => OpenSnapshot(s.Id))));
        var recentTitle = Ends(Text("最近快照", 19, "text", true), Link("全部记录   ›", () => Navigate("评测记录")));
        recentTitle.Margin = new Thickness(0, 0, 0, 7);
        var activity = FeedPanel(state);
        var widgets = new Dictionary<string, FrameworkElement> { { "trend", trendHost }, { "distribution", distHost }, { "recent", Above(recentTitle, recent) }, { "activity", activity } };
        double BoardWidth() => Math.Max(100, board.ActualWidth);
        void ArrangeCards(bool keepExtent = false)
        {
            double width = BoardWidth();
            bool narrow = width < 750 && !layout.Editing;
            layout.FitDefault(narrow ? 728 : scroller.ViewportHeight);
            double bottom = 0;
            for (int i = 0; i < board.Children.Count; i++)
            {
                var tile = layout.Tiles[i];
                var card = (Border)board.Children[i];
                double x = narrow ? 0 : tile.X * width;
                double y = narrow ? bottom : tile.Y;
                card.Width = narrow ? width : Math.Max(100, Math.Min(width - x, width * tile.W) - 3);
                card.Height = tile.H;
                Canvas.SetLeft(card, x);
                Canvas.SetTop(card, y);
                bottom = Math.Max(bottom, y + tile.H + 6);
            }
            var height = Math.Max(0, bottom - 6);
            board.Height = keepExtent ? Math.Max(board.Height, height) : height;
        }
        void PaintBoard()
        {
            foreach (var old in board.Children.OfType<Border>())
                if (old.Child is DockPanel dp)
                    dp.Children.Clear();
            board.Children.Clear();
            editor.Children.Clear();
            if (layout.Editing)
            {
                editor.Children.Add(Text("编辑首页布局", 15, "text", true));
                editor.Children.Add(Button("钉入卡片", () => Pin()));
                editor.Children.Add(Button("保存布局", () => { preferences.Boards[project.Id] = layout.Save(); SavePrefs(); PaintBoard(); }, true));
                editor.Children.Add(Button("撤销", () => { layout.Cancel(); if (showStart) body.Content = Home(); else PaintBoard(); }));
            }
            else if (layout.Tiles.Count == 0)
                editor.Children.Add(Button("钉入第一张卡片", () => Pin()));
            editor.Visibility = editor.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            for (int i = 0; i < layout.Tiles.Count; i++)
            {
                int index = i;
                var tile = layout.Tiles[i];
                var host = new DockPanel();
                var card = Card(host, tile.Key is "trend" or "recent" ? 20 : 12);
                void Adjust(bool resize, double dx, double dy)
                {
                    layout.Adjust(index, resize, dx, dy, BoardWidth(), Mouse.LeftButton == MouseButtonState.Pressed && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
                    ArrangeCards(keepExtent: true);
                }
                if (layout.Editing)
                {
                    var handles = Bar();
                    foreach (bool resize in new[] { false, true })
                    {
                        var tip = resize ? "缩放" : "移动";
                        var grip = Named(new Thumb { Width = 48, Height = 20, Focusable = true, ToolTip = tip, Cursor = resize ? Cursors.SizeNWSE : Cursors.SizeAll }, tip + tile.Key);
                        grip.DragDelta += (_, e) => Adjust(resize, e.HorizontalChange, e.VerticalChange);
                        grip.KeyDown += (_, e) => { int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1; var (x, y) = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) }; if (x != 0 || y != 0) { Adjust(resize, x, y); e.Handled = true; } };
                        handles.Children.Add(Text(tip, 11));
                        handles.Children.Add(grip);
                    }
                    handles.Children.Add(Link("位置与大小", () => EditSize(index, BoardWidth())));
                    handles.Children.Add(Link("移除", () => { layout.Remove(tile.Key); PaintBoard(); }));
                    DockPanel.SetDock(handles, Dock.Top);
                    host.Children.Add(handles);
                }
                host.Children.Add(widgets[tile.Key]);
                board.Children.Add(card);
            }
            ArrangeCards();
        }
        void Pin(Point? position = null)
        {
            var options = Stack();
            var dialog = new DialogWindow(this, "钉入卡片", options);
            foreach (var (key, name) in BoardLayoutViewModel.Titles.Where(p => layout.Tiles.All(t => t.Key != p.Key)))
                options.Children.Add(Button(name, () => { layout.Add(key, position?.X / Math.Max(1, board.ActualWidth), position?.Y); dialog.Close(); PaintBoard(); }));
            if (options.Children.Count == 0)
                options.Children.Add(Text("全部卡片均已钉入。"));
            dialog.ShowDialog();
        }
        void EditSize(int index, double width)
        {
            var t = layout.Tiles[index];
            var names = new[] { "横向位置", "纵向位置", "宽度", "高度" };
            var values = new[] { t.X * width, t.Y, t.W * width, t.H };
            var inputs = names.Select((name, i) => Input(name, Math.Round(values[i]).ToString())).ToArray();
            var dialog = new DialogWindow(this, "位置与大小", Stack(names.Select((n, i) => (UIElement)Field(n, inputs[i])).ToArray()));
            dialog.Submit("应用", () =>
            {
                for (int i = 0; i < inputs.Length; i++)
                {
                    if (!double.TryParse(inputs[i].Text, out values[i]) || !LayoutMath.IsFinite(values[i]))
                    {
                        inputs[i].Focus();
                        throw new ArgumentException("请输入有效数值。");
                    }
                }
                layout.Set(index, t with
                {
                    X = values[0] / width,
                    Y = values[1],
                    W = values[2] / width,
                    H = values[3]
                });
                PaintBoard();
                return Task.CompletedTask;
            });
            dialog.ShowDialog();
        }
        board.Background = Brushes.Transparent;
        board.MouseLeftButtonUp += (_, e) => { if (layout.Editing && e.OriginalSource == board) Pin(e.GetPosition(board)); };
        editHome = () => { layout.Begin(); PaintBoard(); };
        board.SizeChanged += (_, e) => { if (e.WidthChanged) ArrangeCards(); };
        scroller.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource == scroller && e.ViewportHeightChange != 0 && !layout.Editing && !layout.IsCustom)
                ArrangeCards();
        };
        PaintBoard();
        return root;
    }
    private FrameworkElement FeedPanel(HomeViewModel model)
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var rotate = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        bool playing = SystemParameters.ClientAreaAnimation;
        void Open(FeedEntry entry)
        {
            if (entry.Snapshot != null)
                OpenSnapshot(entry.Snapshot);
            else
                Info(entry.Title, entry.Summary + "\n" + Time(entry.At) + " · " + vm.SourceLabel);
        }
        void Render()
        {
            var list = Stack();
            var rows = model.Feed.ToList();
            foreach (var row in rows)
            {
                var button = Link(row.Title, () => Open(row));
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.Margin = new Thickness(0, 0, 0, 8);
                button.Padding = new Thickness(2, 3, 2, 3);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                var kind = Text(row.Snapshot != null ? "评测快照" : model.News ? "模型公告" : "模型验证", 11, "violet");
                var chip = Card(kind, 3);
                chip.BorderThickness = new Thickness(0);
                Paint(chip, Border.BackgroundProperty, "violet-tint");
                var headline = Text(row.Title, 14, "text", true);
                headline.Margin = new Thickness(0, 6, 0, 2);
                button.Content = Stack(Ends(Bar(chip), Text(row.At.ToString("MM-dd HH:mm"), 11, "muted")), headline);
                list.Children.Add(button);
            }
            if (rows.Count == 0)
                list.Children.Add(Text("当前项目暂无动态。", 13, "muted"));
            var top = Ends(Text(model.Multiple ? "模型动态" : "项目动态", 16, "text", true), Link("查看全部", () =>
            {
                var contents = Stack();
                foreach (var r in rows)
                    contents.Children.Add(Section(r.Title, Text(r.Summary), Text(Time(r.At), 12, "muted")));
                new DialogWindow(this, model.News ? "模型公告" : "项目动态", contents).ShowDialog();
            }));
            var controls = Bar();
            if (model.Multiple)
            {
                controls.Children.Add(Link("‹", model.SwitchFeed));
                controls.Children.Add(Link(model.News ? "模型公告" : "项目动态", model.SwitchFeed));
                controls.Children.Add(Link("›", model.SwitchFeed));
                controls.Children.Add(Link(playing ? "暂停轮播" : "播放轮播", () => { playing = !playing; rotate.IsEnabled = playing; Render(); }));
                if (model.News)
                    controls.Children.Add(Link("刷新公告", model.RefreshFeed));
            }
            var dock = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);
            DockPanel.SetDock(controls, Dock.Bottom);
            dock.Children.Add(controls);
            var foot = Card(Text(model.News ? "来源 · 当前项目模型公告" : "来源 · 当前项目快照与验证记录", 11, "muted"), 0);
            foot.BorderThickness = new Thickness(0, 1, 0, 0);
            foot.Padding = new Thickness(0, 8, 0, 4);
            DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(foot);
            dock.Children.Add(Scroll(list));
            host.Content = dock;
        }
        rotate.Tick += (_, _) => { if (!host.IsKeyboardFocusWithin && !host.IsMouseOver) model.SwitchFeed(); };
        refresh.Tick += (_, _) => model.RefreshFeed();
        host.Loaded += (_, _) => { if (model.Multiple) { rotate.IsEnabled = playing; refresh.Start(); } };
        host.Unloaded += (_, _) => { rotate.Stop(); refresh.Stop(); };
        double touchX = 0;
        host.PreviewTouchDown += (_, e) => touchX = e.GetTouchPoint(host).Position.X;
        host.PreviewTouchUp += (_, e) => { if (Math.Abs(e.GetTouchPoint(host).Position.X - touchX) > 42) model.SwitchFeed(); };
        model.PropertyChanged += (_, e) => { if (e.PropertyName == "Feed") Render(); };
        Render();
        return host;
    }
    private FrameworkElement CatalogPage()
    {
        var cards = Stack();
        var search = Input("搜索工具");
        void Refresh()
        {
            cards.Children.Clear();
            foreach (var n in Menu.Select(x => x.Name).Concat(More).Where(n => n != "工具目录" && SearchMatch(n, search.Text)))
            {
                var open = Link(n + "   ›", () => Navigate(n));
                open.HorizontalAlignment = HorizontalAlignment.Left;
                cards.Children.Add(open);
            }
        }
        search.TextChanged += (_, _) => Refresh();
        Refresh();
        return Section("工具目录", search, Scroll(cards));
    }
    private FrameworkElement Settings()
    {
        var details = Stack(Text(project.Name, 20, "text", true), Facts(("项目数据源", vm.SourceLabel), ("当前账号", identity!.Name)));
        if (vm.PersonalClient == null) details.Children.Add(Button("编辑项目配置", Configure));
        var content = Stack(Section("工作区设置", details));
        if (vm.PersonalClient is { } files)
            content.Children.Add(Section("本机工作区备份", Text("备份包含当前 Windows 账号的所有本机项目、工作记录、心得和快照。"),
                Bar(Button("备份工作区", async () => await Guard(async () =>
                {
                    var save = new Microsoft.Win32.SaveFileDialog { Filter = "SQLite 备份 (*.sqlite)|*.sqlite", FileName = $"EvalLedger-{DateTime.Now:yyyyMMdd-HHmm}.sqlite" };
                    if (save.ShowDialog(this) != true) return;
                    await files.BackupAsync(save.FileName);
                    Info("备份完成", save.FileName);
                })), Button("从备份恢复", async () => await Guard(async () =>
                {
                    var open = new Microsoft.Win32.OpenFileDialog { Filter = "SQLite 备份 (*.sqlite)|*.sqlite" };
                    if (open.ShowDialog(this) != true || MessageBox.Show(this, "将用所选备份替换当前账号所有本机项目的数据。继续恢复？",
                        "恢复工作区", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    await files.RestoreAsync(open.FileName);
                    await LeaveWorkspace();
                    Info("恢复完成", "请重新进入本机工作区查看恢复的项目。");
                })))));
        content.Children.Add(Section("外观", Bar(Button("浅色", () => SetTheme(false)), Button("深色", () => SetTheme(true)))));
        return Scroll(content);
    }
    private FrameworkElement Workbench() => Scroll(Stack(Section("个人工作台", Image("assets/workbench-hero.png", 280, 150), Text(identity!.Name + " · " + project.Name)),
        Section("工作入口", Bar(Link("我负责的工作", () => Navigate("我负责的工作")), Link("项目知识库", () => Navigate("项目知识库")), Link("工具目录", () => Navigate("工具目录"))))));
    private FrameworkElement ModelCheck()
    {
        if (vm.PersonalClient != null)
            return Section("模型验证", Text("本机工作区尚未配置模型验证服务。"));
        var panel = Stack();
        void Render()
        {
            panel.Children.Clear();
            var action = Button(data.Validation == null ? "运行验证" : "重新验证", async () => await Guard(async () => { await vm.ValidateModelAsync(); Render(); }), true);
            panel.Children.Add(Section("模型验证 · " + vm.SourceLabel, Text(vm.LoginHint != null ? "Astra · 默认配置 · 示例端点回复" : "项目模型端点"), action));
            if (data.Validation is { } result)
                panel.Children.Add(Section("验证结果 · " + vm.SourceLabel, Facts(("请求模型", result.Requested), ("返回标识", result.Returned), ("推理强度", result.Effort), ("执行 Agent", result.Agent), ("耗时", result.Milliseconds + " ms"), ("验证时间", Time(result.At)))));
        }
        Render();
        return Scroll(panel);
    }
}
