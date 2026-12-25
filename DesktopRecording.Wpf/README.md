# 在 WPF 宿主中接入桌面录制

把压缩包中的四个 `.nupkg` 放进本地 NuGet 包源。现代 Windows WPF 宿主以 `net10.0-windows10.0.19041.0` 为目标，引用包内的 `DesktopRecording.Windows` 和 `DesktopRecording.Wpf`。Windows 7 SP1 的 .NET Framework 4.8 宿主改用 `DesktopRecording.Windows7` 和同一个 WPF 面板。NuGet 会还原共同的 `DesktopRecording.Contracts` 及引擎依赖。断网开发机需预先缓存 NAudio 等第三方依赖。发布后的终端用户解压工作台即可使用。

在主窗口已显示后，用宿主的按钮打开面板。下面的代码使用宿主自选的草稿目录，并在停止时将成品保存到用户选定的文件夹。

```csharp
using System.IO;
using System.Windows;
using System.Windows.Interop;
using DesktopRecording.Windows;
using DesktopRecording.Wpf;
using Microsoft.Win32;

// 以下字段和方法放在宿主的 Window 类中。
private RecordingPanel? panel;

private void OpenRecorder()
{
    if (panel == null)
    {
        var drafts = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "MyApp", "RecordingDrafts");
        var engine = new WindowsRecordingEngine(drafts,
            () => new WindowInteropHelper((Window?)panel ?? this).EnsureHandle());
        panel = new RecordingPanel(this, engine, owner =>
        {
            var dialog = new OpenFolderDialog { Title = "选择成品目录" };
            return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
        }, label => Title = label);
    }
    panel.Show();
    panel.Activate();
}
```

宿主退出前等待 `panel.FinishBeforeLeavingAsync()`，处理保存失败后再决定是否关闭。宿主关闭时调用 `panel.Release()` 释放窗口和系统事件订阅。EvalLedger 的完整接入可在源码 `EvalLedger.wpf/Views/DesktopRecording.cs` 中查看。

.NET Framework 4.8 宿主以相同方式构造 `DesktopRecording.Windows7.Windows7RecordingEngine`。在选择目录的委托中可使用 `System.Windows.Forms.FolderBrowserDialog`，也可直接返回宿主已确定的目录。
