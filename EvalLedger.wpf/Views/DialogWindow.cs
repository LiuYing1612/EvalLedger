using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EvalLedger.wpf.ViewModels;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

internal sealed class DialogWindow : Window
{
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock error = Text("", 13, "danger");
    private bool saving;
    public DialogWindow(Window owner, string title, FrameworkElement content)
    {
        Owner = owner;
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(StyleProperty, typeof(Window));
        Width = Math.Max(260, Math.Min(520, owner.ActualWidth - 28));
        MaxHeight = Math.Max(220, owner.ActualHeight * .8);
        SizeToContent = SizeToContent.Height;
        var close = Button("关闭", Close);
        close.IsCancel = true;
        actions.Children.Add(close);
        Status(error);
        var footer = Stack(error, actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        var head = Text(title, 21, "text", true);
        head.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(head, Dock.Top);
        var panel = new DockPanel { Margin = new Thickness(16) };
        panel.Children.Add(head);
        panel.Children.Add(footer);
        panel.Children.Add(Scroll(content));
        Content = panel;
        Closing += (_, e) => e.Cancel = saving;
        ContentRendered += (_, _) => content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    public void Submit(string label, Func<Task> handler)
    {
        var save = Button(label, () => { }, true);
        save.Command = new AsyncCommand(async () =>
        {
            saving = true;
            try
            {
                await handler();
            }
            finally { saving = false; }
            DialogResult = true;
        }, e => error.Text = e.Message);
        save.IsDefault = true;
        actions.Children.Add(save);
    }
}
