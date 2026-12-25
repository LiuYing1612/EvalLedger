using System.Diagnostics;
using DesktopRecording.Contracts;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using static DesktopRecording.Wpf.PanelControls;

namespace DesktopRecording.Wpf;

public sealed class RecordingPanel : Window
{
    private readonly IRecordingEngine engine;
    private readonly Func<Window, string?> selectDestination;
    private readonly Action<string> header;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly CheckBox picture = Switch("画面"), mic = Switch("麦克风"), playback = Switch("电脑声音");
    private readonly ComboBox inputs = Named(new ComboBox(), "麦克风设备"), outputs = Named(new ComboBox(), "播放设备");
    private readonly ProgressBar inputLevel = Meter("麦克风电平"), outputLevel = Meter("电脑声音电平");
    private readonly TextBlock target = Text("尚未选择窗口或显示器", 13);
    private readonly TextBlock status = Text("准备就绪", 18, true), error = Text("", 13, true);
    private readonly TextBlock frameStatus = Text("", 12), saved = Text("", 12);
    private readonly Button main, resume, recover, open, choose;
    private readonly StackPanel controls;
    private readonly SemaphoreSlim gate = new(1);
    private RecordingSource? pictureSource;
    private IRecordingSession? take;
    private readonly TextBlock capabilityStatus = Text("", 12);
    private bool hold, updating, releasing, locked, busy;
    private bool pending;
    private string destination = "", lastFile = "";
    public bool HasSession => take != null || busy;

    public RecordingPanel(Window owner, IRecordingEngine engine, Func<Window, string?> selectDestination, Action<string> header)
    {
        this.engine = engine;
        this.selectDestination = selectDestination;
        this.header = header;
        Owner = owner;
        Title = "桌面录制";
        Width = 470;
        Height = 540;
        MinWidth = 350;
        MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(StyleProperty, typeof(Window));
        choose = Button("选择窗口或显示器", () => Run(PickAsync));
        var refresh = Link("刷新音频设备", () => Run(RefreshDevicesAsync));
        main = Button("开始录制", () => Run(ToggleAsync), true);
        resume = Button("继续", () => Run(async () =>
        {
            if (!ValidSelection()) throw new InvalidOperationException("请先开启至少一个来源。");
            hold = false;
            await ApplyAsync();
        }));
        recover = Button("恢复上次的录制", () => Run(RecoverAsync));
        open = Link("打开文件", () => Run(() =>
        {
            Process.Start(new ProcessStartInfo(lastFile) { UseShellExecute = true });
            return Task.CompletedTask;
        }));
        controls = Stack(capabilityStatus, picture, Bar(choose), target, frameStatus, mic, inputs, inputLevel, playback, outputs, outputLevel,
            Text("电脑声音包含所选播放设备上的通话和其他应用声音。", 12), refresh);
        var panel = Stack(status, controls, error, Bar(main, resume, recover), saved, open);
        panel.Margin = new Thickness(20);
        Content = Scroll(panel);
        foreach (var toggle in new[] { picture, mic, playback })
        {
            toggle.Checked += Changed;
            toggle.Unchecked += Changed;
        }
        inputs.SelectionChanged += Changed;
        outputs.SelectionChanged += Changed;
        timer.Tick += (_, _) => Update();
        IsVisibleChanged += (_, _) => { if (IsVisible || take != null) timer.Start(); else timer.Stop(); };
        Loaded += (_, _) => Run(RefreshDevicesAsync);
        pending = engine.HasRecoverableRecording();
        Closing += (_, e) => { if (!releasing) { e.Cancel = true; Hide(); } };
        SystemEvents.SessionSwitch += SessionChanged;
        Update();
    }

    private static CheckBox Switch(string name) => Named(new CheckBox { Content = name, Margin = new Thickness(0, 12, 0, 5) }, name);
    private static ProgressBar Meter(string name) => Named(new ProgressBar { Minimum = 0, Maximum = 1, Height = 5, Margin = new Thickness(0, 4, 0, 5) }, name);

    private async void Run(Func<Task> action)
    {
        if (busy || !await gate.WaitAsync(0)) return;
        busy = true;
        try
        {
            error.Text = "";
            Update();
            await action();
        }
        catch (Exception ex) { error.Text = ex.Message; }
        finally { busy = false; gate.Release(); Update(); }
    }

    private async Task RefreshDevicesAsync()
    {
        var capabilities = await engine.GetCapabilitiesAsync();
        updating = true;
        try
        {
            void Load(ComboBox box, CheckBox toggle, IReadOnlyList<RecordingSource> devices, string? error)
            {
                var old = (RecordingSource?)box.SelectedItem;
                box.ItemsSource = devices;
                box.SelectedItem = old == null ? devices.FirstOrDefault() : devices.FirstOrDefault(d => d.Id == old.Id);
                bool available = error == null && devices.Count > 0;
                box.IsEnabled = toggle.IsEnabled = available;
                if (!available || box.SelectedItem == null) toggle.IsChecked = false;
            }
            bool pictureAvailable = capabilities.PictureError == null && capabilities.Mp4Error == null;
            choose.IsEnabled = picture.IsEnabled = pictureAvailable;
            if (!pictureAvailable) picture.IsChecked = false;
            Load(inputs, mic, capabilities.Microphones, capabilities.MicrophoneError ?? capabilities.AacError);
            Load(outputs, playback, capabilities.PlaybackDevices, capabilities.PlaybackError ?? capabilities.AacError);
            capabilityStatus.Text = string.Join(Environment.NewLine, new[] { capabilities.PictureError, capabilities.Mp4Error,
                capabilities.AacError, capabilities.MicrophoneError, capabilities.PlaybackError }.Where(message => message != null));
        }
        finally { updating = false; }
        await ApplyAsync();
    }

    private async Task PickAsync()
    {
        var selected = await engine.PickPictureAsync();
        if (selected == null) return;
        pictureSource = selected;
        target.Text = selected.Name;
        updating = true;
        picture.IsChecked = true;
        updating = false;
        await ApplyAsync();
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (updating) return;
        Run(async () =>
        {
            if (picture.IsChecked == true && pictureSource == null)
            {
                updating = true;
                picture.IsChecked = false;
                updating = false;
                await PickAsync();
            }
            else await ApplyAsync();
        });
    }
    private bool ValidSelection() => picture.IsChecked == true && pictureSource != null ||
        mic.IsChecked == true && inputs.SelectedItem is RecordingSource || playback.IsChecked == true && outputs.SelectedItem is RecordingSource;

    private async Task ApplyAsync()
    {
        if (take == null || hold || locked) return;
        var session = take;
        async Task ApplyTrack(TrackKind kind, CheckBox toggle, RecordingSource? source)
        {
            if (locked) return;
            try { await session.SetSourceAsync(kind, toggle.IsChecked == true ? source : null); }
            catch (Exception ex)
            {
                await session.SetSourceAsync(kind, null);
                OnSourceFailed(kind, ex.Message);
            }
        }
        await ApplyTrack(TrackKind.Picture, picture, pictureSource);
        await ApplyTrack(TrackKind.Microphone, mic, inputs.SelectedItem as RecordingSource);
        await ApplyTrack(TrackKind.Playback, playback, outputs.SelectedItem as RecordingSource);
        hold = locked || !session.Running;
    }

    private async Task ToggleAsync()
    {
        if (take != null) { await FinishAsync(); return; }
        if (locked || !ValidSelection()) throw new InvalidOperationException("请先选择并开启至少一个录制来源。");
        var folder = selectDestination(this);
        if (folder == null || folder.Length == 0 || locked) return;
        destination = folder;
        take = engine.CreateSession();
        take.SourceFailed += OnSourceFailed;
        hold = false;
        saved.Text = lastFile = "";
        await ApplyAsync();
    }

    private void OnSourceFailed(TrackKind kind, string message)
    {
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.InvokeAsync(() => OnSourceFailed(kind, message)); return; }
        var toggle = kind switch { TrackKind.Picture => picture, TrackKind.Microphone => mic, _ => playback };
        updating = true;
        toggle.IsChecked = false;
        updating = false;
        if (take?.Running == false) hold = true;
        error.Text = toggle.Content + "已停止：" + message;
        Update();
    }
    private async Task FinishAsync()
    {
        if (take == null) return;
        var current = take;
        hold = true;
        try
        {
            lastFile = await current.StopAsync(destination);
            saved.Text = lastFile;
        }
        finally
        {
            current.SourceFailed -= OnSourceFailed;
            take = null;
            hold = false;
            if (!IsVisible) timer.Stop();
            pending = engine.HasRecoverableRecording();
        }
    }
    private async Task RecoverAsync()
    {
        var folder = selectDestination(this);
        if (folder == null || folder.Length == 0) return;
        lastFile = await engine.RecoverAsync(folder);
        saved.Text = lastFile;
        pending = engine.HasRecoverableRecording();
    }
    private void SessionChanged(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason is not (SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)) return;
        _ = Dispatcher.InvokeAsync(async () =>
        {
            locked = args.Reason == SessionSwitchReason.SessionLock;
            if (!locked || take == null) return;
            hold = true;
            try { await take.PauseAsync(); }
            catch (Exception ex) { error.Text = ex.Message; }
            Update();
        });
    }

    private void Update()
    {
        string elapsed = (take?.Elapsed ?? TimeSpan.Zero).ToString(@"hh\:mm\:ss");
        var label = take == null ? (pending ? "恢复录制" : "录制") : (hold ? "已暂停 " : "录制中 ") + elapsed;
        header(label);
        status.Text = take == null ? "桌面录制" : label;
        controls.IsEnabled = !busy;
        main.IsEnabled = !busy && (take != null || ValidSelection());
        main.Content = take == null ? "开始录制" : "停止并保存";
        Named(main, (string)main.Content);
        resume.Visibility = hold && take != null ? Visibility.Visible : Visibility.Collapsed;
        resume.IsEnabled = !busy && ValidSelection() && !locked;
        open.Visibility = lastFile.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        recover.Visibility = take == null && !busy && pending ? Visibility.Visible : Visibility.Collapsed;
        if (!IsVisible) return;
        frameStatus.Text = take?.Has(TrackKind.Picture) == true ? take.PictureWarning : "";
        double Level(CheckBox toggle, ComboBox box)
        {
            if (toggle.IsChecked != true || box.SelectedItem is not RecordingSource endpoint) return 0;
            try { return engine.GetAudioLevel(endpoint); } catch (Exception) { return 0; }
        }
        inputLevel.Value = Level(mic, inputs);
        outputLevel.Value = Level(playback, outputs);
    }
    public async Task FinishBeforeLeavingAsync()
    {
        await gate.WaitAsync();
        try { await FinishAsync(); Hide(); }
        finally { gate.Release(); Update(); }
    }
    public void Release()
    {
        releasing = true;
        SystemEvents.SessionSwitch -= SessionChanged;
        timer.Stop();
        Close();
    }
}
