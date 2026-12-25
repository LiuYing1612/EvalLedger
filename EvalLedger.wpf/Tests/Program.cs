using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
#if !NETFRAMEWORK
using DesktopRecording.Tests;
#endif
using DesktopTesting;
using Display = System.Windows.Forms.Screen;

namespace EvalLedger.wpf.Tests;

internal static partial class Program
{
    private static int checks;
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "EvalLedger-WpfSmoke-" + Guid.NewGuid().ToString("N"));
    private static string[] arguments = [];
    [STAThread]
    private static int Main(string[] args) => BackgroundDesktop.Run(args, RunApplication);

    private static int RunApplication(string[] args)
    {
        arguments = args;
        Directory.CreateDirectory(Folder);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int windows = 0, ownedWindows = 0;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, e) =>
        {
            if (sender is not Window window || !ReferenceEquals(window, e.OriginalSource)) return;
            BackgroundDesktop.VerifyWindow(new WindowInteropHelper(window).Handle);
            windows++;
            if (window.Owner != null) ownedWindows++;
        }));
        app.Resources = new ResourceDictionary { Source = new Uri($"/{typeof(MainView).Assembly.GetName().Name};component/UI/Resources.xaml", UriKind.Relative) };
        app.DispatcherUnhandledException += (_, e) => { Console.Error.WriteLine(e.Exception); e.Handled = true; app.Shutdown(1); };
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Run();
                if (!arguments.Contains("--recording"))
                    Check(windows > 0 && ownedWindows > 0, $"verified private desktop for {windows} WPF windows including {ownedWindows} owned windows");
                Console.WriteLine($"PASS {checks} assertions");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        });
        return app.Run();
    }
    private static void Check(bool value, string name)
    {
        if (!value)
            throw new InvalidOperationException(name);
        checks++;
        Console.WriteLine("  OK " + name);
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T match)
            yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(node, i)))
                yield return child;
    }
    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        if (root is FrameworkElement view) view.UpdateLayout();
        return Visuals<T>(root).First(v => AutomationProperties.GetName(v) == name && v.IsVisible);
    }
    private static bool HasButton(Window window, string name) =>
        Visuals<Button>(window).Any(b => b.IsVisible && AutomationProperties.GetName(b) == name);
    private static bool TextShown(DependencyObject root, string text) => Visuals<TextBlock>(root).Any(v => v.IsVisible && v.Text.IndexOf(text, StringComparison.Ordinal) >= 0);
    private static void Click(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
    }
    private static void Press(UIElement control, Key key, RoutedEvent routed)
    {
        control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(control), Environment.TickCount, key) { RoutedEvent = routed });
    }
    private static async Task Wait(Func<bool> condition, string name)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < 6000)
            await Task.Delay(30);
        Check(condition(), name);
    }
    private static void Screen(Window window, string name)
    {
        if (arguments.Length == 0)
            return;
        Directory.CreateDirectory(arguments[0]);
        window.UpdateLayout();
        var surface = (FrameworkElement)window.Content;
        var bmp = new RenderTargetBitmap((int)surface.ActualWidth, (int)surface.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bounds = new Rect(surface.RenderSize);
        var sourceBounds = bounds;
        sourceBounds.Offset(VisualTreeHelper.GetOffset(surface));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
            drawing.DrawRectangle(new VisualBrush(surface) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = sourceBounds }, null, bounds);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(Path.Combine(arguments[0], name + ".png"));
        enc.Save(file);
    }
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hwnd, int msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    private static async Task PlaceLogin(Window window, Display display)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (Display.FromHandle(hwnd).DeviceName == display.DeviceName) return;
        var area = display.WorkingArea;
        const uint keepSizeOrderAndFocus = 0x0001 | 0x0004 | 0x0010;
        if (!SetWindowPos(hwnd, 0, area.Left + area.Width / 10, area.Top + area.Height / 10, 0, 0, keepSizeOrderAndFocus))
            throw new System.ComponentModel.Win32Exception();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(Display.FromHandle(hwnd).DeviceName == display.DeviceName, "login moved to the target monitor");
    }

    private static Rect ScreenBounds(FrameworkElement element) =>
        new(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));

    private static async Task CheckMaximizedWorkspace(Window window, Display loginDisplay)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var area = loginDisplay.WorkingArea;
        var bounds = ScreenBounds((FrameworkElement)window.Content);
        Check(window.WindowState == WindowState.Maximized && Display.FromHandle(new WindowInteropHelper(window).Handle).DeviceName == loginDisplay.DeviceName &&
            Math.Abs(bounds.Left - area.Left) <= 1 && Math.Abs(bounds.Top - area.Top) <= 1 &&
            Math.Abs(bounds.Right - area.Right) <= 1 && Math.Abs(bounds.Bottom - area.Bottom) <= 1,
            $"home opens maximized within the login monitor work area {area.Width}x{area.Height}, content {bounds}");
    }

    private static nint HitTest(Window window, Point screenPoint)
    {
        int x = (int)Math.Round(screenPoint.X), y = (int)Math.Round(screenPoint.Y);
        return SendMessage(new WindowInteropHelper(window).Handle, 0x0084, 0, (y << 16) | (x & 0xffff));
    }
    private static async Task CaptureDeliveryPages(MainView window)
    {
        var vm = (WorkspaceViewModel)window.DataContext;
        async Task Capture(string name)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            await Task.Delay(120);
            var surface = (FrameworkElement)window.Content;
            bool narrow = name == "02-login-narrow";
            Check(surface.ActualWidth == (narrow ? 390 : 1440) && surface.ActualHeight == (narrow ? 844 : 900), name + " matches delivery viewport");
            Screen(window, name);
        }
        async Task Open(string module)
        {
            Click(Named<Button>(window, module));
            await Wait(() => vm.Module == module, module);
        }
        // The delivery screenshots use fixed viewports, independent of the launch monitor.
        var display = Display.AllScreens.OrderByDescending(screen => (long)screen.WorkingArea.Width * screen.WorkingArea.Height).First();
        await PlaceLogin(window, display);
        window.Width = 1440;
        window.Height = 900;
        await Capture("01-login");
        window.Width = 390;
        window.Height = 844;
        await Capture("02-login-narrow");
        var formTitle = Visuals<TextBlock>(window).Single(x => x.Text == "登录工作区" && x.IsVisible);
        Check(formTitle.TranslatePoint(new Point(), window).Y is >= 154 and <= 200, "narrow login starts below the compact cover");
        window.Width = 1440;
        window.Height = 900;
        Named<TextBox>(window, "账号").Text = "demo";
        Named<PasswordBox>(window, "密码").Password = "EvalDemo123";
        Click(Named<Button>(window, "登录"));
        await Wait(() => vm.User != null && TextShown(window, "评测趋势"), "home loaded");
        await CheckMaximizedWorkspace(window, display);
        window.WindowState = WindowState.Normal;
        window.Width = 1440;
        window.Height = 900;
        await Capture("03-home");
        var trend = Visuals<TextBlock>(window).First(x => x.Text == "评测趋势" && x.IsVisible);
        Check(trend.TranslatePoint(new Point(), window).Y is >= 58 and <= 90, "dashboard aligns to top of workspace");
        await Open("我负责的工作");
        await Capture("04-work-items");
        var workTable = Visuals<DataGrid>(window).Single();
        Check(workTable.Columns[2].ActualWidth > 3 * workTable.Columns[0].ActualWidth && workTable.RowHeight >= 58, "work row allocates space to title and progress");
        Check(TextShown(window, vm.Data.Work.First().Progress.Note), "work progress visible in list");
        await Open("项目知识库");
        await Capture("05-knowledge");
        await Open("评测记录");
        await Capture("06-records");
        var records = Visuals<DataGrid>(window).Single();
        records.SelectedIndex = 0;
        Press(records, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => TextShown(window, "模型评分"), "record detail");
        await Capture("07-record-detail");
        await Open("数据集");
        await Capture("08-datasets");
        var catalog = Visuals<DataGrid>(window).First();
        Check(catalog.Columns.Sum(col => col.ActualWidth) > catalog.ActualWidth * .94, "catalog columns fill available width");
        Click(Named<Button>(window, "切换浅深色"));
        await Capture("09-datasets-dark");
        Click(Named<Button>(window, "切换浅深色"));
        Named<ComboBox>(window, "当前项目").SelectedValue = "swe";
        await Wait(() => vm.Current.Id == "swe", "DeepSWE selected");
        await Open("文档对比");
        await Wait(() => vm.Comparison().Lines.Any(l => l.Changed), "sample diff ready");
        var comparison = vm.Comparison();
        var leftFiles = comparison.Sources[0]!.Sample!;
        var rightFiles = comparison.Sources[1]!.Sample!;
        var fileNames = leftFiles.Keys.Union(rightFiles.Keys).ToArray();
        var changedFiles = fileNames.Count(k => !leftFiles.TryGetValue(k, out var a) || !rightFiles.TryGetValue(k, out var b) || a != b);
        await Wait(() => Equals(Named<Button>(window, "变更文件").Content, $"变更文件  {changedFiles}")
            && Equals(Named<Button>(window, "全部文件").Content, $"全部文件  {fileNames.Length}"), "directory filter counts actual files");
        await Capture("10-compare");
        Click(Named<Button>(window, "下一处"));
        await Wait(() => vm.Comparison().Position == "1 / 2", "first diff hunk");
        Click(Named<Button>(window, "下一处"));
        await Wait(() => vm.Comparison().Position == "2 / 2", "next change advances by hunk");
        Click(Named<Button>(window, "仅看差异"));
        await Wait(() => vm.Comparison().VisibleLines.Count == 4, "changed line filter");
        var tree = Named<TreeView>(window, "左侧目录树");
        bool ShowsReadme() => Visuals<TreeViewItem>(tree).Any(t => t.IsVisible && (t.Tag as DocumentNode)?.Relative == "README.md");
        Click(Named<Button>(window, "全部文件"));
        await Wait(ShowsReadme, "all files reveals unchanged README");
        Click(Named<Button>(window, "变更文件"));
        await Wait(() => !ShowsReadme(), "changed files hides unchanged README");
        Click(Named<Button>(window, "编辑文本"));
        await Wait(() => Application.Current.Windows.OfType<Window>().Any(w => w.Title == "编辑文本"), "open temporary text editor");
        var draft = Application.Current.Windows.OfType<Window>().Single(w => w.Title == "编辑文本");
        Named<TextBox>(draft, "左侧临时文本").Text = "左侧草稿";
        Named<TextBox>(draft, "右侧临时文本").Text = "右侧草稿";
        Click(Named<Button>(draft, "查看差异"));
        await Wait(() => comparison.Lines.Count == 1 && comparison.Lines[0] is { Left: "左侧草稿", Right: "右侧草稿" }, "temporary edit compares both buffers");
        await comparison.RestoreAsync();
        Check(comparison.Lines.Count > 1 && !comparison.Lines.Any(l => l.Left == "左侧草稿"), "reopen reads original source");
        var localLeft = Directory.CreateDirectory(Path.Combine(Folder, "old")).FullName;
        var localRight = Directory.CreateDirectory(Path.Combine(Folder, "new")).FullName;
        foreach (var dir in new[] { localLeft, localRight })
        {
            File.WriteAllText(Path.Combine(dir, "same.txt"), "相同");
            File.WriteAllBytes(Path.Combine(dir, "binary.bin"), [0, 1, 2]);
        }
        File.WriteAllText(Path.Combine(localLeft, "change.txt"), "旧版");
        File.WriteAllText(Path.Combine(localRight, "change.txt"), "新版");
        File.WriteAllText(Path.Combine(localRight, "new.txt"), "新增");
        await comparison.SetSourceAsync(0, new(localLeft, true));
        await comparison.SetSourceAsync(1, new(localRight, true));
        Click(Named<Button>(window, "变更文件"));
        await Wait(() => Equals(Named<Button>(window, "变更文件").Content, "变更文件  2") && TextShown(window, "1 项无法比较"), "filesystem index distinguishes changed and unreadable files");
        Check(Equals(Named<Button>(window, "全部文件").Content, "全部文件  4"), "actual directories count union of relative paths");
    }
    private static async Task<Window> Modal(string title)
    {
        await Wait(() => Application.Current.Windows.OfType<Window>().Any(w => w.Title == title && w.IsLoaded && w.IsVisible), "open " + title);
        return Application.Current.Windows.OfType<Window>().Single(w => w.Title == title);
    }
    private static void CheckRailIconCenters(Thumb grip, string state)
    {
        var grid = (Grid)grip.Parent;
        var rail = grid.Children.OfType<DockPanel>().Single(panel => Grid.GetColumn(panel) == 0);
        grid.UpdateLayout();
        var icons = Visuals<Viewbox>(rail).Where(v => v.IsVisible && v.Width != 12).Cast<FrameworkElement>()
            .Concat(Visuals<Image>(rail).Where(v => v.IsVisible));
        var centers = icons.Select(icon => icon.TranslatePoint(new Point(icon.ActualWidth / 2, 0), rail).X).ToArray();
        Check(centers.Length == 12 && centers.All(x => Math.Abs(x - 28) <= 1),
            $"{state} rail icon centers, including workspace and account: {string.Join(", ", centers.Select(x => x.ToString("0.##")))}");
    }

    private static void CheckRailGripVisual(Thumb grip)
    {
        Check(Visuals<Border>(grip).All(border => border.ActualHeight <= 24),
            "released sidebar divider has no full-height stroke");
        var focus = new Control { Style = grip.FocusVisualStyle };
        focus.ApplyTemplate();
        focus.Measure(grip.RenderSize);
        focus.Arrange(new Rect(grip.RenderSize));
        var mark = Visuals<Border>(focus).Single();
        var center = mark.TranslatePoint(new Point(0, mark.ActualHeight / 2), focus);
        Check(grip.Focusable && mark.ActualHeight is > 0 and <= 24 && Math.Abs(center.Y - grip.ActualHeight / 2) <= 1,
            "keyboard focus is indicated only at the middle of the sidebar divider");
    }

    private static void CheckRailDrag(Window window, Thumb grip)
    {
        var grid = (Grid)grip.Parent;
        double Position() => grip.TranslatePoint(new Point(), grid).X;
        void Start() => grip.RaiseEvent(new DragStartedEventArgs(2, 10) { RoutedEvent = Thumb.DragStartedEvent });
        double Move(double target)
        {
            grip.RaiseEvent(new DragDeltaEventArgs(target - Position(), 0) { RoutedEvent = Thumb.DragDeltaEvent });
            window.UpdateLayout();
            return Position();
        }
        void Release(bool cancel = false)
        {
            grip.RaiseEvent(new DragCompletedEventArgs(0, 0, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
        }
        var card = Visuals<Views.TrendView>(window).Single();
        var frame = Visuals<Canvas>(window).SelectMany(c => c.Children.OfType<Border>()).First(b => b.IsAncestorOf(card));
        var settingsPath = Path.Combine(Folder, "appearance.json");
        var saved = File.ReadAllText(settingsPath);
        Start();
        Check(new[] { 158, 142, 124, 118, 112, 103, 104, 106 }.All(x => Math.Abs(Move(x) - x) <= 1),
            "divider follows the pointer through the old oscillation range");
        var foldedButton = Named<Button>(window, "首页");
        Check(!TextShown(foldedButton, "首页") && new[] { 119, 120, 121, 122, 119, 135 }.All(x =>
            Math.Abs(Move(x) - x) <= 1 && ReferenceEquals(foldedButton, Named<Button>(window, "首页"))),
            "small reversals near the fold threshold keep the same navigation controls");
        Check(Math.Abs(Move(220) - 220) <= 1 && TextShown(Named<Button>(window, "首页"), "首页") &&
            frame.IsAncestorOf(card), "dragging back expands the labels and preserves the live dashboard cards");
        Check(saved == File.ReadAllText(settingsPath), "drag preview leaves saved preferences untouched");
        Release();
        CheckRailIconCenters(grip, "expanded");
        using var expanded = JsonDocument.Parse(File.ReadAllText(settingsPath));
        Check(expanded.RootElement.GetProperty("RailWidth").GetDouble() == 220, "release persists the final expanded width");
        Start();
        Move(90);
        Release(cancel: true);
        Check(Math.Abs(Position() - 220) <= 1 && TextShown(Named<Button>(window, "首页"), "首页"),
            "canceled drag restores width and labels");
        Start();
        Move(90);
        CheckRailIconCenters(grip, "mid-drag");
        Release();
        using var folded = JsonDocument.Parse(File.ReadAllText(settingsPath));
        Check(Math.Abs(Position() - 56) <= 1 && folded.RootElement.GetProperty("Collapsed").GetBoolean(), "release snaps a narrow rail to icons");
        CheckRailIconCenters(grip, "collapsed");
        CheckRailGripVisual(grip);
        Start();
        Move(57);
        Move(58);
        Move(57);
        Release();
        Check(Math.Abs(Position() - 220) <= 1, "a click with minor pointer motion restores the last expanded width");
    }
    private static async Task PersonalWindowFlows()
    {
        var personal = new LocalWorkspaceClient(Path.Combine(Folder,"ui-personal"));
        var personalVm = new WorkspaceViewModel(personal,new LocalDocumentReader());
        var personalWindow = new MainView(personalVm,Path.Combine(Folder,"ui-personal")) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        personalWindow.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var display = Display.AllScreens.OrderBy(screen => (long)screen.WorkingArea.Width * screen.WorkingArea.Height).First();
        await PlaceLogin(personalWindow, display);
        var loginSize = personalWindow.RenderSize;
        Check(personalWindow.WindowStyle == WindowStyle.None && WindowChrome.GetWindowChrome(personalWindow) != null &&
            loginSize.Width <= 1297 && loginSize.Height <= 811, "personal login opens at the reduced borderless size");
        var loginView = Visuals<Views.LoginView>(personalWindow).Single();
        var cover = (Border)loginView.FindName("Cover");
        var corners = WindowChrome.GetWindowChrome(personalWindow).CornerRadius;
        Check(corners.TopLeft > 0 && corners == new CornerRadius(corners.TopLeft) && cover.CornerRadius == default,
            "only the four exterior login corners are rounded");
        Check(loginView.RenderSize == loginSize && cover.TranslatePoint(new Point(), personalWindow) == new Point(),
            "login content fills the entire window and the cover starts at its top-left edge");
        Check(Named<TextBox>(personalWindow,"账号").IsReadOnly && !Visuals<PasswordBox>(personalWindow).Any(v => v.IsVisible),
            "default personal login shows the OS identity without a password field");
        Click(Named<Button>(personalWindow,"登录"));
        await Wait(() => personalVm.User != null && TextShown(personalWindow,"本机工作区"),"personal WPF shell opens an empty SQLite project");
        Check(WindowChrome.GetWindowChrome(personalWindow).CaptionHeight == 43 && HasButton(personalWindow, "登记快照"),
            "workspace combines the title bar and project tools above the empty project");
        await CheckMaximizedWorkspace(personalWindow, display);
        var sidebarGrip = Named<Thumb>(personalWindow, "收展或调整导航栏");
        CheckRailIconCenters(sidebarGrip, "personal");
        Press(sidebarGrip, Key.Enter, Keyboard.KeyDownEvent);
        CheckRailIconCenters(sidebarGrip, "personal toggled");
        Screen(personalWindow, "home-sidebar-toggled");
        Press(sidebarGrip, Key.Enter, Keyboard.KeyDownEvent);
        await Wait(() => HasButton(personalWindow, "还原"), "maximized workspace exposes the restore button");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var picker = Named<ComboBox>(personalWindow, "当前项目");
        var pickerCenter = picker.PointToScreen(new Point(picker.ActualWidth / 2, picker.ActualHeight / 2));
        var toolSearch = Named<Button>(personalWindow, "查找工具");
        var gap = (picker.PointToScreen(new Point(picker.ActualWidth, 0)).X + toolSearch.PointToScreen(new Point()).X) / 2;
        Check(HitTest(personalWindow, pickerCenter) == 1 && HitTest(personalWindow, new Point(gap, pickerCenter.Y)) == 2,
            "project picker is interactive and unused header space behaves as a native title bar");
        Screen(personalWindow, "home-empty-maximized");
        Click(Named<Button>(personalWindow, "还原"));
        await Wait(() => personalWindow.WindowState == WindowState.Normal, "restore workspace from the integrated header");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var area = display.WorkingArea;
        var work = new Rect(area.Left - 1, area.Top - 1, area.Width + 2, area.Height + 2);
        Check(work.Contains(ScreenBounds(personalWindow)), "restored workspace fits inside the login monitor");
        Click(Named<Button>(personalWindow, "最大化"));
        await Wait(() => personalWindow.WindowState == WindowState.Maximized, "maximize workspace from the integrated header");
        Click(Named<Button>(personalWindow, "还原"));
        await Wait(() => personalWindow.WindowState == WindowState.Normal, "restore again before minimizing");
        Click(Named<Button>(personalWindow, "最小化"));
        await Wait(() => personalWindow.WindowState == WindowState.Minimized, "minimize workspace from the integrated header");
        SystemCommands.RestoreWindow(personalWindow);
        await Wait(() => personalWindow.WindowState == WindowState.Normal, "return from minimized workspace");
        personalWindow.Width = 1366;
        personalWindow.Height = 720;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Screen(personalWindow, "home-empty-laptop");
        Click(Named<Button>(personalWindow, "录制"));
        var recording = await Modal("桌面录制");
        Check(!Named<Button>(recording, "开始录制").IsEnabled &&
            !Named<CheckBox>(recording, "麦克风").IsChecked.GetValueOrDefault() &&
            !Named<CheckBox>(recording, "电脑声音").IsChecked.GetValueOrDefault() &&
            !Named<CheckBox>(recording, "画面").IsChecked.GetValueOrDefault(), "recorder requires explicit source selection before capture");
        recording.Close();
        await Wait(() => !recording.IsVisible, "dismiss recorder and return to the project");
        await TestPictureSelection(personalWindow);
        Click(Named<Button>(personalWindow, "切换浅深色"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Screen(personalWindow, "home-empty-dark");
        Click(Named<Button>(personalWindow, "切换浅深色"));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Click(Named<Button>(personalWindow, "打开评测记录"));
        await Wait(() => TextShown(personalWindow, "当前项目暂无评测记录") &&
            HasButton(personalWindow, "导入快照"), "personal records page exposes offline import");
        Click(Named<Button>(personalWindow, "首页"));
        await Wait(() => HasButton(personalWindow, "登记快照"), "empty project offers first snapshot registration");
        var editLayout = (MenuItem)Named<Button>(personalWindow, "首页").ContextMenu!.Items[0];
        editLayout.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Wait(() => HasButton(personalWindow, "保存布局"), "empty project still allows dashboard editing");
        Click(Named<Button>(personalWindow, "撤销"));
        await Wait(() => HasButton(personalWindow, "登记快照"), "cancel layout edits restores the first-snapshot page");
        for (var capture = 0; capture < 2; capture++)
        {
            Click(Named<Button>(personalWindow, capture == 0 ? "登记快照" : "＋ 登记快照"));
            var register = await Modal("登记快照");
            Named<TextBox>(register, "Batch Job ID").Text = "local-job-17";
            Named<TextBox>(register, "任务总数").Text = "10";
            Named<TextBox>(register, "已结束任务数").Text = capture == 0 ? "4" : "10";
            if (capture == 1)
            {
                Named<TextBox>(register, "有效评分数").Text = "8";
                Named<TextBox>(register, "通过数").Text = "6";
            }
            Click(Named<Button>(register, "保存"));
            await Wait(() => !register.IsVisible && TextShown(personalWindow, "手工登记"), "manual snapshot opens persisted detail");
            if (capture == 0)
            {
                Check(TextShown(personalWindow, "模型评分未记录"), "missing scores remain unknown");
                Click(Named<Button>(personalWindow, "返回首页"));
                await Wait(() => TextShown(personalWindow, "评测趋势") && !HasButton(personalWindow, "登记快照"),
                    "returning after the first registration shows the populated dashboard");
                Click(Named<Button>(personalWindow, "评测记录"));
                await Wait(() => TextShown(personalWindow, "1 条"), "first snapshot listed");
            }
        }
        Click(Named<Button>(personalWindow, "与上一份比较"));
        var compare = await Modal("与上一份比较");
        Check(TextShown(compare, "未记录  →  75.0%") && TextShown(compare, "40.0%  →  100.0%"), "compare two saved observations of the same job");
        Click(Named<Button>(compare, "关闭"));
        await Wait(() => !compare.IsVisible, "return from offline comparison");
        Click(Named<Button>(personalWindow, "我负责的工作"));
        await Wait(() => HasButton(personalWindow, "＋ 新建工作项"), "open offline work list");
        Click(Named<Button>(personalWindow, "＋ 新建工作项"));
        var edit = await Modal("新建工作项");
        Named<TextBox>(edit, "标题").Text = "复查离线快照";
        Click(Named<Button>(edit, "保存"));
        await Wait(() => !edit.IsVisible && personalVm.Data.Work.Count == 1, "offline work created from WPF");
        var grid = Visuals<DataGrid>(personalWindow).Single();
        grid.SelectedIndex = 0;
        Press(grid, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => TextShown(personalWindow, "工作描述"), "open offline work detail");
        Click(Named<Button>(personalWindow, "＋ 记录进展"));
        var progress = await Modal("记录进展");
        Named<ComboBox>(progress, "状态").SelectedItem = "已完成";
        Named<TextBox>(progress, "进展说明").Text = "已核对两份快照";
        Click(Named<Button>(progress, "保存"));
        await Wait(() => !progress.IsVisible && TextShown(personalWindow, "已核对两份快照"), "offline progress saved");
        Click(Named<Button>(personalWindow, "项目知识库"));
        await Wait(() => HasButton(personalWindow, "＋ 写心得"), "open offline knowledge");
        Click(Named<Button>(personalWindow, "＋ 写心得"));
        var note = await Modal("写心得");
        Named<TextBox>(note, "标题").Text = "快照复核";
        Named<TextBox>(note, "正文").Text = "检查评分分母并保留两个时点。";
        Named<ComboBox>(note, "关联证据").SelectedValue = "snap:" + personalVm.Data.Snapshots[0].Id;
        Click(Named<Button>(note, "保存"));
        await Wait(() => !note.IsVisible && TextShown(personalWindow, "检查评分分母"), "offline note created with evidence");
        var search = Named<TextBox>(personalWindow, "搜索标题或正文");
        search.Text = "不存在的词";
        await Wait(() => TextShown(personalWindow, "没有找到"), "offline knowledge no-match state");
        search.Text = "评分分母";
        await Wait(() => TextShown(personalWindow, "快照复核"), "find offline note by its body");
        Click(Named<Button>(personalWindow, "我的账号"));
        var account = await Modal("我的账号");
        Click(Named<Button>(account, "工作区设置"));
        await Wait(() => HasButton(personalWindow, "从备份恢复") && HasButton(personalWindow, "备份工作区"),
            "offline backup and restore available from account settings");
        Click(Named<Button>(personalWindow, "关闭窗口"));
        await Wait(() => !personalWindow.IsVisible, "close workspace from the integrated header");
    }
    private static async Task Run()
    {
#if !NETFRAMEWORK
        await RecordingTests.Run(Folder, Check);
#endif
        if (arguments.Contains("--recording"))
        {
            if (arguments.Length == 2 && arguments[0] == "--recording")
                await PackagedAppTest.OpenPackagedAppAsync(arguments[1], Check);
            return;
        }
        await LocalWorkspaceTests.Run(Folder, Check);
        await PersonalWindowFlows();
        var adapter = new DemoWorkspaceClient(Folder);
        var files = new LocalDocumentReader();
        var window = new MainView(new WorkspaceViewModel(adapter, files), Folder) { Width = 1440, Height = 900, ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        if (arguments.Length > 1 && arguments[1] == "--visual")
        {
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Show();
            await CaptureDeliveryPages(window);
            window.Close();
            return;
        }
        window.Show();
        await Task.Delay(160);
        window.UpdateLayout();
        var vm = (WorkspaceViewModel)window.DataContext;
        var account = Named<TextBox>(window, "账号");
        var secret = Named<PasswordBox>(window, "密码");
        var submit = Named<Button>(window, "登录");
        Check(submit.IsDefault, "login Enter default button");
        Check(Named<Image>(window, "评测工作区封面").Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 }, "login cover resolves from the WPF assembly");
        Screen(window, "01-login");
        Click(submit);
        await Wait(() => TextShown(window, "请输入账号。"), "empty account validation");
        account.Text = "demo";
        Click(submit);
        await Wait(() => TextShown(window, "请输入密码。"), "empty password validation");
        secret.Password = "wrong";
        Click(submit);
        await Wait(() => TextShown(window, "账号或密码不匹配。"), "wrong demo credential rejected");
        Click(Named<Button>(window, "显示密码"));
        await Wait(() => Visuals<TextBox>(window).Any(b => b.IsVisible && b.Text == "wrong"), "password reveal");
        Named<TextBox>(window, "可见密码").Text = "EvalDemo123";
        Click(Named<Button>(window, "隐藏密码"));
        await Wait(() => secret.IsVisible && secret.Password == "EvalDemo123", "password conceal preserves edit");
        window.Width = 390;
        window.Height = 844;
        await Task.Delay(90);
        Screen(window, "02-narrow");
        Check(submit.IsVisible && submit.TranslatePoint(new Point(), window).Y < window.ActualHeight, "narrow submit reachable");
        window.Width = 1440;
        window.Height = 900;
        Click(submit);
        await Wait(() => vm.User != null && TextShown(window, "评测趋势"), "native login and home");
        var workspaceImages = Visuals<Image>(window).Where(image => image.IsVisible).ToArray();
        Check(workspaceImages.Length > 0 && workspaceImages.All(image => image.Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 }), "workspace images resolve from the WPF assembly");
        Check(vm.Data.Snapshots[0].Evaluation.Models.Count(m => m.CleanRate == 0) == 2, "zero clean rates retained");
        Screen(window, "03-home");
        async Task Go(string module)
        {
            Click(Named<Button>(window, module));
            await Wait(() => vm.Module == module, "navigation " + module);
            await Task.Delay(50);
            window.UpdateLayout();
        }
        await Go("模型");
        var grids = Visuals<DataGrid>(window).ToArray();
        Check(grids.Length == 2, "independent catalog and snapshot grids");
        var lower = grids[1];
        lower.SelectedIndex = 0;
        Press(lower, Key.Space, Keyboard.PreviewKeyDownEvent);
        Press(lower, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => TextShown(window, "模型评分"), "Enter opens snapshot from model list");
        Check(vm.Module == "模型" && AutomationProperties.GetItemStatus(Named<Button>(window, "模型")) == "当前页面", "source module remains highlighted");
        Check(!Named<Button>(window, "与上一份比较").IsEnabled, "first snapshot comparison disabled");
        Click(Named<Button>(window, "关联产物"));
        await Wait(() => TextShown(window, "manifest") == true || TextShown(window, "复制路径"), "snapshot artifact tab");
        Click(Named<Button>(window, "返回模型"));
        await Wait(() => Visuals<DataGrid>(window).Contains(lower), "return restores original model table");
        Check(lower.SelectedIndex == 0, "return preserves selected row");
        await Go("数据集");
        Screen(window, "08-datasets");
        var upper = Visuals<DataGrid>(window).First();
        object first = upper.Items[0];
        Click(Named<Button>(window, "数据集版本下一页"));
        await Wait(() => !Equals(upper.Items[0], first), "dataset paging");
        var grip = Named<Thumb>(window, "调整数据集上下表格高度");
        double h = upper.ActualHeight;
        Press(grip, Key.Up, Keyboard.KeyDownEvent);
        await Task.Delay(50);
        Check(upper.ActualHeight < h, "keyboard splitter");
        Click(Named<Button>(window, "切换浅深色"));
        await Task.Delay(50);
        Check(((SolidColorBrush)window.FindResource("EvalLedger.Brush.bg")).Color == Color.FromRgb(22, 26, 33), "dark resources switched");
        Screen(window, "09-dark");
        await Go("我负责的工作");
        Named<TextBox>(window, "搜索 ID、标题或进展").Text = "1042";
        await Wait(() => Visuals<DataGrid>(window).Single().Items.Count == 1, "work item filter");
        var workTable = Visuals<DataGrid>(window).Single();
        workTable.SelectedIndex = 0;
        Press(workTable, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => TextShown(window, "最近进展"), "work detail");
        Click(Named<Button>(window, "历史记录   2"));
        await Wait(() => TextShown(window, "已登记判分分歧"), "work history");
        Click(Named<Button>(window, "返回我负责的工作"));
        await Wait(() => Visuals<DataGrid>(window).Contains(workTable), "work return");
        Check(Named<TextBox>(window, "搜索 ID、标题或进展").Text == "1042", "work filter retained");
        await Go("项目知识库");
        Named<TextBox>(window, "搜索标题或正文").Text = "状态码";
        await Wait(() => TextShown(window, "空结果的评分排查"), "knowledge full text search");
        var picker = Named<ComboBox>(window, "当前项目");
        picker.SelectedValue = "swe";
        await Wait(() => vm.Current.Id == "swe" && TextShown(window, "分开核对执行进度"), "switch project in knowledge");
        await Go("文档对比");
        var compare = vm.Comparison();
        await Wait(() => compare.Lines.Count > 0 && compare.Lines.Any(l => l.Changed), "sample directory diff");
        var leftTree = Named<TreeView>(window, "左侧目录树");
        TreeViewItem? Node(string relative) => Visuals<TreeViewItem>(leftTree).FirstOrDefault(t => t.IsVisible && (t.Tag as DocumentNode)?.Relative == relative);
        await Wait(() => Node("tasks/task-017/notes.txt") != null, "tree opens matching ancestors and exposes sibling file");
        var sources = compare.Sources.Select(x => x!.Path).ToArray();
        Node("tasks/task-017/notes.txt")!.IsSelected = true;
        Press(leftTree, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => compare.Status.Contains("仅左侧"), "Enter selects file in real tree");
        Check(compare.Status.Contains("仅左侧") && compare.Lines.All(l => l.Right == null), "one-sided file clears opposite body");
        await Wait(() => Node("tasks") != null, "directory still accessible");
        Node("tasks")!.IsSelected = true;
        Press(leftTree, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => compare.Lines.Count == 0 && compare.Nodes.All(n => n?.Directory == true), "directory selection clears both bodies");
        Check(sources.SequenceEqual(compare.Sources.Select(s => s!.Path)), "tree selection preserves source paths");
        await Go("首页");
        await compare.SelectAsync(0, new("tasks/task-017/prompt.md", false));
        await Go("文档对比");
        await Wait(() => Visuals<TreeViewItem>(window).Count(t => t.IsVisible && t.IsSelected && (t.Tag as DocumentNode)?.Name == "prompt.md") == 2, "both matched file nodes highlighted on return");
        Screen(window, "10-compare");
        await Go("评测记录");
        var records = Visuals<DataGrid>(window).Single();
        Check(records.Items.Count == 6, "SWE project record count");
        var start = Named<DatePicker>(window, "开始日期");
        var end = Named<DatePicker>(window, "结束日期");
        start.SelectedDate = new DateTime(2026, 12, 15);
        end.SelectedDate = new DateTime(2026, 12, 14);
        await Wait(() => TextShown(window, "结束日期需晚于或等于开始日期。"), "invalid date range");
        await Go("我负责的工作");
        Click(Named<Button>(window, "＋ 新建工作项"));
        var edit = await Modal("新建工作项");
        Click(Named<Button>(edit, "保存"));
        await Wait(() => TextShown(edit, "请填写标题。"), "work editor field validation");
        Named<TextBox>(edit, "标题").Text = "核对最新评分";
        Named<TextBox>(edit, "工作描述").Text = "逐题检查";
        Click(Named<Button>(edit, "保存"));
        await Wait(() => !edit.IsVisible && vm.Data.Work.Any(w => w.Title == "核对最新评分"), "create work item through bound editor");
        var work = Visuals<DataGrid>(window).Single();
        work.SelectedIndex = 0;
        Press(work, Key.Enter, Keyboard.PreviewKeyDownEvent);
        await Wait(() => TextShown(window, "工作描述"), "open newly created work");
        Click(Named<Button>(window, "＋ 记录进展"));
        var progress = await Modal("记录进展");
        Named<ComboBox>(progress, "状态").SelectedItem = "进行中";
        Named<TextBox>(progress, "进展说明").Text = "已核对两题";
        Click(Named<Button>(progress, "保存"));
        await Wait(() => !progress.IsVisible && TextShown(window, "已核对两题"), "work progress through modal");
        picker.SelectedValue = "api";
        await Wait(() => vm.Current.Id == "api" && Visuals<DataGrid>(window).Any(), "project switch returns from work detail to list");
        await Go("项目知识库");
        Click(Named<Button>(window, "＋ 写心得"));
        var noteDialog = await Modal("写心得");
        Named<TextBox>(noteDialog, "标题").Text = "新增心得";
        Named<TextBox>(noteDialog, "正文").Text = "第一段\n\n第二段";
        Named<ComboBox>(noteDialog, "关联证据").SelectedValue = "snap:sample-hurl";
        Click(Named<Button>(noteDialog, "保存"));
        await Wait(() => !noteDialog.IsVisible && TextShown(window, "第二段"), "write and select knowledge note");
        await Go("评测记录");
        Click(Named<Button>(window, "＋ 采集快照"));
        var captureDialog = await Modal("采集快照");
        Named<TextBox>(captureDialog, "Batch Job ID").Text = "demo-hurl-rest13-adf";
        Click(Named<Button>(captureDialog, "采集"));
        await Wait(() => !captureDialog.IsVisible && TextShown(window, "模型评分"), "capture opens new snapshot");
        Check(Named<Button>(window, "与上一份比较").IsEnabled, "previous snapshot available for repeated job");
        Click(Named<Button>(window, "共享状态"));
        await Wait(() => Visuals<Button>(window).Any(b => AutomationProperties.GetName(b) == "登记共享"), "share state tab");
        Click(Named<Button>(window, "登记共享"));
        await Wait(() => TextShown(window, "已登记演示共享"), "demo share via client command");
        var searchKey = window.InputBindings.OfType<KeyBinding>().Single(k => k.Key == Key.K && k.Modifiers == ModifierKeys.Control);
        _ = window.Dispatcher.BeginInvoke(() => searchKey.Command.Execute(null));
        var find = await Modal("查找工具");
        Named<TextBox>(find, "查找工具").Text = "文件";
        Check(Named<ListBox>(find, "工具搜索结果").Items.Contains("文档对比"), "Ctrl+K search by tool purpose");
        Click(Named<Button>(find, "关闭"));
        await Wait(() => !find.IsVisible, "dismiss search");
        await Go("首页");
        var rail = Named<Thumb>(window, "收展或调整导航栏");
        CheckRailDrag(window, rail);
        Press(rail, Key.Enter, Keyboard.KeyDownEvent);
        await Task.Delay(50);
        Check(Named<Button>(window, "首页").ActualWidth <= 56, "keyboard collapses sidebar");
        Press(rail, Key.Enter, Keyboard.KeyDownEvent);
        await Go("首页");
        var homeMenu = Named<Button>(window, "首页").ContextMenu!;
        var customize = (MenuItem)homeMenu.Items[0];
        customize.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Wait(() => TextShown(window, "编辑首页布局"), "home context opens layout editing");
        window.UpdateLayout();
        var resize = Named<Thumb>(window, "缩放trend");
        var tile = Visuals<Canvas>(window).SelectMany(c => c.Children.OfType<Border>()).First(b => Canvas.GetLeft(b) == 0 && Canvas.GetTop(b) == 0);
        double before = tile.Height;
        Press(resize, Key.Down, Keyboard.KeyDownEvent);
        Check(tile.Height == before + 1, "keyboard resizes card");
        Click(Named<Button>(window, "撤销"));
        await Wait(() => !TextShown(window, "编辑首页布局"), "cancel layout edit");
        window.WindowState = WindowState.Normal;
        window.Width = 1040;
        window.Height = 680;
        var workspaceBounds = window.RestoreBounds;
        window.WindowState = WindowState.Maximized;
        Click(Named<Button>(window, "我的账号"));
        var profile = await Modal("我的账号");
        Click(Named<Button>(profile, "退出登录"));
        await Wait(() => vm.User == null && TextShown(window, "登录工作区"), "sign out clears session");
        Check(window.WindowState == WindowState.Normal && window.WindowStyle == WindowStyle.None &&
            WindowChrome.GetWindowChrome(window) != null, "sign out reopens the borderless login window");
        Named<TextBox>(window, "账号").Text = "demo";
        Named<PasswordBox>(window, "密码").Password = "EvalDemo123";
        Click(Named<Button>(window, "登录"));
        await Wait(() => vm.User != null && TextShown(window, "评测趋势"), "sign in again reuses shell safely");
        Check(window.WindowState == WindowState.Maximized && window.RestoreBounds == workspaceBounds,
            "signing in again restores the maximized workspace and its previous normal bounds");
        await DataTests(adapter, files);
        window.Close();
    }
    private static async Task DataTests(DemoWorkspaceClient adapter, LocalDocumentReader files)
    {
        var project = await adapter.SaveProjectAsync(null, "空项目");
        var empty = await adapter.LoadAsync(project.Id);
        Check(empty.Work.Count + empty.Notes.Count + empty.Snapshots.Count + empty.Catalog.Runs.Count == 0, "new project genuinely empty");
        var capture = await adapter.CaptureAsync(project.Id, "demo-hurl-rest13-adf");
        var work = new WorkItem("w", 0, "bug", 2, "问题", "描述", "周宁", "周宁", "snap:" + capture.Id, []);
        var saved = await adapter.SaveWorkAsync(project.Id, work, new(DateTimeOffset.Now, 0, "登记", "周宁"));
        await adapter.SaveWorkAsync(project.Id, saved, new(DateTimeOffset.Now, 1, "核对中", "周宁"));
        var note = new Note("n", "复核心得", "第一段\n\n第二段", "周宁", DateTimeOffset.Now, "snap:" + capture.Id);
        await adapter.SaveNoteAsync(project.Id, note);
        await adapter.ShareAsync(project.Id, capture.Id);
        await adapter.SaveProjectAsync(project.Id, "重命名项目");
        var loaded = await new DemoWorkspaceClient(Folder).LoadAsync(project.Id);
        Check(loaded.Work.Single().Updates.Count == 2 && loaded.Work.Single().Ref == "snap:" + capture.Id && loaded.Notes.Single() == note, "rename and restart preserve history, paragraphs and evidence");
        Check(loaded.Snapshots.Single().Share == "已登记演示共享", "explicit local sharing state");
        await adapter.ConfigureAsync(project.Id, new() { { "网络状态", "离线" } });
        try
        {
            await adapter.CaptureAsync(project.Id, "demo-hurl-rest13-adf");
            throw new Exception("offline capture succeeded");
        }
        catch (InvalidOperationException e) { Check(e.Message.Contains("离线"), "offline capture state"); }
        await adapter.ShareAsync(project.Id, capture.Id);
        Check((await adapter.LoadAsync(project.Id)).Snapshots.Single().Share == "待同步", "interrupted share queued");
        await adapter.ConfigureAsync(project.Id, new() { { "网络状态", "在线" }, { "演示场景", "结果集原路径失效" }, { "存储账号", "teststorage" } });
        await adapter.ShareAsync(project.Id, capture.Id);
        var justShared = (await adapter.LoadAsync(project.Id)).Snapshots.Single();
        Check(justShared.Share == "已登记演示共享" && justShared.Assets.Single(a => a.Key == "result").Status == "原路径已失效", "share retry keeps one record and reports unavailable artifact");
        var configured = await adapter.CaptureAsync(project.Id, "demo-hurl-rest13-adf");
        Check(configured.Assets.All(a => a.Path.Contains("teststorage")) && !capture.Assets.Any(a => a.Path.Contains("teststorage")), "capture freezes project configuration");
        await adapter.ValidateModelAsync(project.Id);
        Check((await adapter.LoadAsync(project.Id)).Validation?.Returned == "gpt-6.3-astra", "demo response presented by adapter");
        var path = Path.Combine(Folder, "text.txt");
        File.WriteAllText(path, "实际文件\n第二行");
        Check(await files.ReadAsync(new(path, false), "", default) == "实际文件\n第二行", "real UTF-8 file preview");
        foreach (var encoding in new[] { System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode })
        {
            File.WriteAllText(path, "评测记录", encoding);
            Check(await files.ReadAsync(new(path, false), "", default) == "评测记录", "BOM " + encoding.WebName);
        }
        foreach (var (bytes, message) in new[] { (new byte[] { 0xFF, 0xFF }, "UTF-8"), (new byte[] { 0, 1, 2 }, "二进制"), (new byte[1024 * 1024 + 1], "1 MiB") })
        {
            File.WriteAllBytes(path, bytes);
            try
            {
                await files.ReadAsync(new(path, false), "", default);
                throw new Exception("missing read error");
            }
            catch (InvalidDataException e) { Check(e.Message.Contains(message), message + " preview state"); }
        }
        var pending = new DelayedReader();
        var comparison = new ComparisonViewModel(pending, new("A", true), new("B", true));
        var old = comparison.SelectAsync(0, new("old.txt", false));
        await pending.Started.Task;
        await comparison.SelectAsync(0, new("new.txt", false));
        pending.Complete.TrySetResult("stale response");
        await old;
        Check(comparison.Nodes.All(n => n?.Relative == "new.txt") && comparison.Lines.All(l => l.Left == "new.txt" && l.Right == "new.txt"), "late asynchronous read cannot replace current selection");
        var changed = ComparisonViewModel.Diff("first\n" + string.Join("\n", Enumerable.Range(1, 100)) + "\nlast", "first\nlast");
        Check(changed.Count(l => l.Right == null) == 100 && changed[changed.Count - 1].Changed == false, "long deletion keeps common tail aligned");
    }
    private sealed class DelayedReader : IDocumentReader
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<DocumentNode>> ChildrenAsync(DocumentSource source, string relative, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<DocumentNode>>([new("old.txt", false), new("new.txt", false)]);
        public Task<string> ReadAsync(DocumentSource source, string relative, CancellationToken token)
        {
            if (relative != "old.txt")
                return Task.FromResult(relative);
            Started.TrySetResult(true);
            return Complete.Task;
        }
    }
}
