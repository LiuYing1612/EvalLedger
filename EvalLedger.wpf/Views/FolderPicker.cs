using System.Windows;

namespace EvalLedger.wpf.Views;

internal static class FolderPicker
{
    public static string? Choose(Window owner, string title)
    {
#if NETFRAMEWORK
        using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = title };
        var handle = new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();
        return dialog.ShowDialog(new DialogOwner(handle)) == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
#else
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
#endif
    }

#if NETFRAMEWORK
    private sealed class DialogOwner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
#endif
}
