using System.Windows.Forms;
using DesktopRecording.Contracts;
using DesktopRecording.Windows;
using NAudio.CoreAudioApi;

namespace DesktopRecording.Windows7;

public sealed class Windows7RecordingEngine : IRecordingEngine
{
    private readonly string drafts, prefix;
    private readonly Func<IntPtr> pickerOwner;

    public Windows7RecordingEngine(string draftsDirectory, Func<IntPtr> pickerOwner, string filePrefix = "Recording")
    {
        drafts = new DirectoryInfo(draftsDirectory).FullName;
        this.pickerOwner = pickerOwner ?? throw new ArgumentNullException(nameof(pickerOwner));
        if (string.IsNullOrWhiteSpace(filePrefix) || filePrefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("录制文件名前缀无效。", nameof(filePrefix));
        prefix = filePrefix;
    }

    public Task<RecordingCapabilities> GetCapabilitiesAsync() => Task.Run(() =>
    {
        string? picture;
        try { picture = Environment.UserInteractive && PictureTarget.List(true, IntPtr.Zero).Count > 0 ? null : "当前会话没有可用的交互式显示器。"; }
        catch (Exception ex) { picture = "当前会话无法列出画面：" + ex.Message; }
        var mic = Devices(DataFlow.Capture, out var micError);
        var playback = Devices(DataFlow.Render, out var playbackError);
        return new RecordingCapabilities(picture, MovieWriter.Probe(true), MovieWriter.Probe(false),
            micError, playbackError, "Windows 7 兼容引擎支持按所选播放设备录音。", mic, playback);
    });

    private static IReadOnlyList<RecordingSource> Devices(DataFlow direction, out string? error)
    {
        string label = direction == DataFlow.Capture ? "麦克风" : "播放设备";
        try
        {
            var devices = AudioEndpoint.List(direction);
            error = devices.Count == 0 ? "没有可用的" + label + "。" : null;
            return devices;
        }
        catch (Exception ex) { error = label + "不可用：" + ex.Message; return Array.Empty<RecordingSource>(); }
    }

    public Task<RecordingSource?> PickPictureAsync()
    {
        var owner = pickerOwner();
        using var form = new Form
        {
            Text = "选择录制画面", MinimumSize = new System.Drawing.Size(480, 340),
            Size = new System.Drawing.Size(580, 420), StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Font
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var mode = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var windows = new RadioButton { Text = "应用窗口", Checked = true, AutoSize = true };
        var monitors = new RadioButton { Text = "整个显示器", AutoSize = true };
        mode.Controls.Add(windows); mode.Controls.Add(monitors);
        var list = new ListBox { AccessibleName = "可选录制目标", Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var ok = new Button { Text = "选择", DialogResult = DialogResult.OK, Enabled = false };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
        var refresh = new Button { Text = "刷新" };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel); buttons.Controls.Add(refresh);
        var hint = new Label { AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(mode, 0, 0); layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(hint, 0, 2); layout.Controls.Add(buttons, 0, 3);
        form.Controls.Add(layout);
        form.AcceptButton = ok; form.CancelButton = cancel;
        void Reload()
        {
            list.Items.Clear();
            hint.Text = monitors.Checked ? "将录制选定显示器上的可见内容。" : "只录制选定窗口；部分 GPU 或受保护的窗口可能返回黑屏。";
            foreach (var target in PictureTarget.List(monitors.Checked, form.Handle))
                list.Items.Add(target);
            ok.Enabled = false;
        }
        form.Load += (_, _) => Reload();
        monitors.CheckedChanged += (_, _) => Reload();
        refresh.Click += (_, _) => Reload();
        list.SelectedIndexChanged += (_, _) => ok.Enabled = list.SelectedItem != null;
        list.DoubleClick += (_, _) => { if (ok.Enabled) form.DialogResult = DialogResult.OK; };
        var decision = owner == IntPtr.Zero ? form.ShowDialog() : form.ShowDialog(new Owner(owner));
        return Task.FromResult(decision == DialogResult.OK ? list.SelectedItem as RecordingSource : null);
    }

    private sealed class Owner(IntPtr handle) : IWin32Window { public IntPtr Handle { get; } = handle; }

    public float GetAudioLevel(RecordingSource source) => source is AudioEndpoint audio ? audio.Peak() :
        throw new ArgumentException("请选择一个音频设备。", nameof(source));
    public IRecordingSession CreateSession() => new RecordingSession(drafts, prefix);
    public bool HasRecoverableRecording() => Draft.Recoverable(drafts).Any();

    public Task<string> RecoverAsync(string destination) => Task.Run(() =>
    {
        var folder = Draft.Recoverable(drafts).FirstOrDefault() ?? throw new IOException("没有待恢复的已完成分段。");
        string result;
        using (Draft.Lock(folder))
        {
            if (File.Exists(Path.Combine(folder, "saved"))) throw new IOException("该录制已保存。");
            result = Timeline.Export(folder, destination, prefix);
            Draft.Saved(folder);
        }
        Draft.Clean(drafts, folder);
        return result;
    });
}
