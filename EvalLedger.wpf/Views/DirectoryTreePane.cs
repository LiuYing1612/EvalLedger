using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf.Views;

// Keep the native item containers alive while navigating. WPF owns keyboard focus and scrolling.
internal sealed class DirectoryTreePane : TreeView
{
    private readonly ComparisonViewModel model;
    private readonly int side;
    private readonly Action<string> report;
    private readonly Dictionary<TreeViewItem, Task> loading = [];
    private DocumentSource? source;
    private CancellationToken lifetime;
    private int revision;
    private DirectoryComparisonIndex? visibleIndex;
    private bool filtered;
    public event Func<int, DocumentNode, bool, Task>? Activated;

    public DirectoryTreePane(ComparisonViewModel model, int side, Action<string> report)
    {
        this.model = model;
        this.side = side;
        this.report = report;
        Named(this, side == 0 ? "左侧目录树" : "右侧目录树");
        SetResourceReference(StyleProperty, typeof(TreeView));
        Padding = new Thickness(3, 7, 0, 0);
        PreviewMouseLeftButtonUp += async (_, e) =>
        {
            if (Ancestor<ToggleButton>(e.OriginalSource as DependencyObject) != null)
                return;
            if (Ancestor<TreeViewItem>(e.OriginalSource as DependencyObject) is { } item)
            {
                e.Handled = true;
                await Activate(item);
            }
        };
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && SelectedItem is TreeViewItem item)
            {
                e.Handled = true;
                await Activate(item);
            }
        };
    }
    private Task Activate(TreeViewItem item) => item.Tag is DocumentNode node && Activated != null
        ? Activated(side, node, !item.IsExpanded) : Task.CompletedTask;

    private TreeViewItem Item(DocumentNode node)
    {
        var label = node.Relative.Length == 0 ? Path.GetFileName(source!.Path.TrimEnd('\\', '/')) : node.Name;
        var fileLabel = Text(label, 12);
        fileLabel.FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft YaHei UI, Microsoft YaHei");
        fileLabel.Margin = new Thickness(5, 0, 0, 0);
        fileLabel.TextWrapping = TextWrapping.NoWrap;
        fileLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        var head = new DockPanel();
        head.Children.Add(Icon(node.Directory ? "folder" : "file-text", 14, "muted"));
        var state = node.Directory ? "" : model.FileIndex?.State(node.Relative);
        if (state is { Length: > 0 } && state != "相同")
        {
            var tag = Text(state, 10, state == "已修改" ? "orange" : "muted");
            var badge = Card(tag, 2);
            badge.BorderThickness = new Thickness(0);
            badge.Margin = new Thickness(2, 0, 1, 0);
            Paint(badge, Border.BackgroundProperty, state == "已修改" ? "orange-tint" : "page-soft");
            DockPanel.SetDock(badge, Dock.Right);
            head.Children.Add(badge);
        }
        head.Children.Add(fileLabel);
        var item = Named(new TreeViewItem { Header = head, Tag = node, ToolTip = node.Relative }, label);
        item.SetResourceReference(StyleProperty, "FileNode");
        if (!node.Directory)
            return item;
        item.Items.Add("…");
        item.Expanded += async (_, e) =>
        {
            if (e.OriginalSource != item)
                return;
            model.Expanded[side].Add(node.Relative);
            await Children(item, node.Relative);
        };
        item.Collapsed += (_, e) => { if (e.OriginalSource == item) model.Expanded[side].Remove(node.Relative); };
        return item;
    }
    private Task Children(TreeViewItem item, string parent)
    {
        if (loading.TryGetValue(item, out var task))
            return task;
        if (item.Items.Count != 1 || item.Items[0] is not string)
            return Task.CompletedTask;
        var request = Populate();
        loading[item] = request;
        return request;
        async Task Populate()
        {
            var current = source;
            var token = lifetime;
            try
            {
                var rows = await model.ChildrenAsync(side, parent, token);
                if (token.IsCancellationRequested || source != current)
                    return;
                item.Items.Clear();
                foreach (var row in rows)
                    if (!model.ChangedFilesOnly || model.FileIndex?.Includes(row) == true)
                        item.Items.Add(Item(row));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report(e.Message); }
            finally { loading.Remove(item); }
        }
    }
    public async Task SynchronizeAsync(CancellationToken token)
    {
        lifetime = token;
        int request = ++revision;
        if (source != model.Sources[side] || Items.Count == 0 || visibleIndex != model.FileIndex || filtered != model.ChangedFilesOnly)
        {
            visibleIndex = model.FileIndex;
            filtered = model.ChangedFilesOnly;
            source = model.Sources[side];
            loading.Clear();
            Items.Clear();
            if (source?.IsDirectory == true)
                Items.Add(Item(new DocumentNode("", true)));
        }
        if (Items.Count == 0)
            return;
        if (SelectedItem is TreeViewItem previous && (previous.Tag as DocumentNode)?.Relative != model.Nodes[side]?.Relative)
            previous.IsSelected = false;
        await Sync((TreeViewItem)Items[0]);
        async Task Sync(TreeViewItem item)
        {
            if (token.IsCancellationRequested || request != revision)
                return;
            var node = (DocumentNode)item.Tag;
            bool expand = node.Directory && model.Expanded[side].Contains(node.Relative);
            item.IsExpanded = expand;
            if (node.Relative == model.Nodes[side]?.Relative)
            {
                item.IsSelected = true;
                item.BringIntoView();
            }
            if (!expand)
                return;
            await Children(item, node.Relative);
            if (token.IsCancellationRequested || request != revision)
                return;
            foreach (var child in item.Items.OfType<TreeViewItem>().ToArray())
                await Sync(child);
        }
    }
}
