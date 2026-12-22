using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EvalLedger.wpf.Client;
using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;
using Microsoft.Win32;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf;

public partial class MainView
{
    private FrameworkElement Comparison()
    {
        var view = vm.Comparison();
        var panel = new Grid();
        var treeBand = new Grid();
        treeBand.ColumnDefinitions.Add(new());
        treeBand.ColumnDefinitions.Add(new());
        var frame = new Grid();
        for (int i = 0; i < 5; i++)
            frame.ColumnDefinitions.Add(new());
        var labels = new[] { Text("", 13, "text", true), Text("", 13, "text", true) };
        var message = new[] { Text("", 12, "danger"), Text("", 12, "danger") };
        var counts = new[] { Text("", 12, "muted"), Text("", 12, "muted") };
        var footer = Text("", 12, "muted");
        var position = Text("", 12, "muted");
        var trees = Enumerable.Range(0, 2).Select(s => new DirectoryTreePane(view, s, error => message[s].Text = error)).ToArray();
        var sourceBar = new Grid();
        sourceBar.ColumnDefinitions.Add(new());
        sourceBar.ColumnDefinitions.Add(new());
        var diff = Named(new ListBox
        {
            FontFamily = new FontFamily("Cascadia Code, Consolas, Microsoft YaHei UI"),
            FontSize = 13,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = (DataTemplate)FindResource("ComparisonLine")
        }, "文档逐行对比");
        ScrollViewer.SetHorizontalScrollBarVisibility(diff, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(diff, VirtualizationMode.Recycling);
        var lineStyle = new Style(typeof(ListBoxItem));
        lineStyle.Setters.Add(new Setter(Control.MinHeightProperty, 26.0));
        lineStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        lineStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        diff.ItemContainerStyle = lineStyle;
        var statusLine = Text("", 13, "accent", true);
        Status(statusLine);
        Bind(statusLine, TextBlock.TextProperty, view, "Status", System.Windows.Data.BindingMode.OneWay);
        Bind(diff, ItemsControl.ItemsSourceProperty, view, nameof(view.VisibleLines), System.Windows.Data.BindingMode.OneWay);
        Bind(position, TextBlock.TextProperty, view, nameof(view.Position), System.Windows.Data.BindingMode.OneWay);
        Bind(footer, TextBlock.TextProperty, view, nameof(view.DifferenceSummary), System.Windows.Data.BindingMode.OneWay);
        long selection = 0;
        CancellationTokenSource? lifetime = null;
        var filters = Button("仅看差异", () => { });
        void FilterLabel() => filters.Content = view.OnlyDifferences ? "显示全部" : "仅看差异";
        filters.Click += (_, _) => { view.OnlyDifferences = !view.OnlyDifferences; FilterLabel(); };
        FilterLabel();
        void EditText()
        {
            var left = Input("左侧临时文本", view.EditableText(true), true);
            var right = Input("右侧临时文本", view.EditableText(false), true);
            var draft = new DialogWindow(this, "编辑文本", Stack(Text("在本机编辑临时副本。", 12, "muted"), Field("左侧文本", left), Field("右侧文本", right)));
            draft.Submit("查看差异", () => view.ApplyDraftAsync(left.Text, right.Text));
            draft.ShowDialog();
        }
        var editText = Button("编辑文本", EditText);
        var changedFiles = Button("变更文件", () => { });
        var allFiles = Button("全部文件", () => { });
        var fileFilters = Bar(changedFiles, allFiles);
        var filterMessage = Text("", 12, "muted");
        Status(filterMessage);
        fileFilters.Children.Add(filterMessage);
        void UpdateFilters()
        {
            fileFilters.Visibility = view.DirectoryPair ? Visibility.Visible : Visibility.Collapsed;
            changedFiles.Content = view.FileIndex == null ? "变更文件" : $"变更文件  {view.FileIndex.Changed}";
            allFiles.Content = view.FileIndex == null ? "全部文件" : $"全部文件  {view.FileIndex.Count}";
            filterMessage.Text = view.FileIndex is { Unreadable: > 0 } index ? $"{index.Unreadable} 项无法比较" : "";
            Paint(changedFiles, Control.BackgroundProperty, view.ChangedFilesOnly ? "selected" : "field");
            Paint(allFiles, Control.BackgroundProperty, view.ChangedFilesOnly ? "field" : "selected");
        }
        async Task FilterFiles(bool changed)
        {
            if (lifetime == null)
                return;
            var token = lifetime.Token;
            filterMessage.Text = changed && view.FileIndex == null ? "正在比较目录…" : "";
            try
            {
                await view.FilterFilesAsync(changed, token);
                if (token.IsCancellationRequested)
                    return;
                filterMessage.Text = "";
                UpdateFilters();
                await RebuildTrees();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!token.IsCancellationRequested)
                    filterMessage.Text = "目录读取失败 · " + e.Message;
            }
        }
        changedFiles.Click += async (_, _) => await FilterFiles(true);
        allFiles.Click += async (_, _) => await FilterFiles(false);
        UpdateFilters();
        void ShowLines()
        {
            editText.IsEnabled = view.CanEdit;
            message[0].Text = view.Messages[0];
            message[1].Text = view.Messages[1];
            for (int i = 0; i < 2; i++)
            {
                message[i].Visibility = string.IsNullOrEmpty(view.Messages[i]) ? Visibility.Collapsed : Visibility.Visible;
                counts[i].Text = (i == 0 ? view.Lines.Count(l => l.Left != null) : view.Lines.Count(l => l.Right != null)) + " 行";
            }
        }
        void Step(int delta)
        {
            if (view.MoveToChange(delta) is { } line)
            {
                diff.SelectedItem = line;
                diff.ScrollIntoView(line);
            }
        }
        var grips = new Thumb[2];
        var boxes = new DockPanel[2];
        var actions = Toolbar(fileFilters, Bar(filters, Link("上一处", () => Step(-1)), position, Link("下一处", () => Step(1)), editText), 720);
        actions.Margin = new Thickness(13, 3, 9, 3);
        var head = Stack(sourceBar, actions);
        var narrow = false;
        void Arrange()
        {
            narrow = panel.ActualWidth <= 860;
            for (int s = 0; s < 2; s++)
            {
                var tree = trees[s];
                var grip = grips[s];
                if (grip == null)
                    continue;
                bool show = view.Sources[s]?.IsDirectory == true && view.TreeVisible[s];
                tree.Visibility = grip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                Panel destination = narrow ? boxes[s] : frame;
                bool relocate = tree.Parent != destination;
                if (relocate && tree.Parent is Panel old)
                    old.Children.Remove(tree);
                if (relocate && grip.Parent is Panel parent)
                    parent.Children.Remove(grip);
                boxes[s].Visibility = narrow && show ? Visibility.Visible : Visibility.Collapsed;
                if (narrow)
                {
                    boxes[s].Height = view.Heights[s];
                    DockPanel.SetDock(grip, Dock.Bottom);
                    grip.Width = double.NaN;
                    grip.Height = 8;
                    grip.Cursor = Cursors.SizeNS;
                    if (relocate)
                    {
                        boxes[s].Children.Add(grip);
                        boxes[s].Children.Add(tree);
                    }
                }
                else
                {
                    grip.Height = double.NaN;
                    grip.Width = 7;
                    grip.Cursor = Cursors.SizeWE;
                    Grid.SetColumn(tree, s == 0 ? 0 : 4);
                    Grid.SetColumn(grip, s == 0 ? 1 : 3);
                    if (relocate)
                    {
                        frame.Children.Add(tree);
                        frame.Children.Add(grip);
                    }
                }
                frame.ColumnDefinitions[s == 0 ? 0 : 4].Width = new GridLength(!narrow && show ? Math.Clamp(view.Widths[s], 128, Math.Max(128, Math.Min(400, panel.ActualWidth / 2 - 160))) : 0);
                frame.ColumnDefinitions[s == 0 ? 1 : 3].Width = new GridLength(!narrow && show ? 7 : 0);
                var source = view.Sources[s];
                labels[s].Text = source?.Path ?? "未选择来源";
                labels[s].ToolTip = source?.Path;
                grip.SetResourceReference(StyleProperty, narrow ? "HorizontalGrip" : "VerticalGrip");
            }
            frame.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        }
        Task RebuildTrees() => lifetime == null ? Task.CompletedTask : Task.WhenAll(trees.Select(t => t.SynchronizeAsync(lifetime.Token)));
        async Task PickNode(int side, DocumentNode node, bool expand)
        {
            long request = ++selection;
            await view.SelectAsync(side, node);
            if (request != selection || lifetime == null)
                return;
            if (node.Directory)
            for (int i = 0; i < 2; i++)
            {
                if (view.Nodes[i] is not { } matched)
                    continue;
                if (expand)
                    view.Expanded[i].Add(matched.Relative);
                else
                    view.Expanded[i].Remove(matched.Relative);
            }
            await RebuildTrees();
        }
        for (int i = 0; i < 2; i++)
        {
            int side = i;
            var tree = trees[i];
            var label = labels[i];
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            tree.Activated += PickNode;
            var grip = grips[i] = Named(new Thumb { Focusable = true }, "调整" + (i == 0 ? "左" : "右") + "侧目录树");
            void Resize(double amount)
            {
                if (narrow)
                    view.Heights[side] = Math.Clamp(view.Heights[side] + amount, 72, Math.Max(72, panel.ActualHeight * .55));
                else
                    view.Widths[side] = Math.Clamp(view.Widths[side] + amount * (side == 0 ? 1 : -1), 128, Math.Max(128, Math.Min(400, panel.ActualWidth / 2 - 160)));
                Arrange();
            }
            grip.DragDelta += (_, e) => Resize(narrow ? e.VerticalChange : e.HorizontalChange);
            grip.KeyDown += (_, e) => { var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 32 : 8; if (e.Key == (narrow ? Key.Down : Key.Right)) Resize(step); else if (e.Key == (narrow ? Key.Up : Key.Left)) Resize(-step); else return; e.Handled = true; };
            var box = boxes[i] = new DockPanel();
            Grid.SetColumn(box, i);
            treeBand.Children.Add(box);
            var toggle = Link("☷", () => { view.TreeVisible[side] = !view.TreeVisible[side]; Arrange(); });
            toggle.Content = Icon("file-rail", 16, "accent");
            Named(toggle, "收展" + (i == 0 ? "左" : "右") + "侧目录树");
            var choose = Button("选择", () => { });
            Named(choose, (i == 0 ? "左侧" : "右侧") + "选择来源");
            var menu = new ContextMenu();
            async Task Replace(DocumentSource selected)
            {
                await view.SetSourceAsync(side, selected);
                UpdateFilters();
                Arrange();
                await RebuildTrees();
            }
            foreach (bool dir in new[] { false, true })
            {
                var item = new MenuItem { Header = dir ? "选择目录…" : "选择文件…" };
                item.Click += async (_, _) =>
                {
                    if (dir)
                    {
                        var dialog = new OpenFolderDialog();
                        if (dialog.ShowDialog(this) == true)
                            await Replace(new(dialog.FolderName, true));
                    }
                    else
                    {
                        var dialog = new OpenFileDialog();
                        if (dialog.ShowDialog(this) == true)
                            await Replace(new(dialog.FileName, false));
                    }
                };
                menu.Items.Add(item);
            }
            choose.Click += (_, _) => { menu.PlacementTarget = choose; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; };
            label.Margin = new Thickness(3, 0, 8, 0);
            var sourceField = Card(Ends(label, counts[i]), 6);
            sourceField.Padding = new Thickness(9, 3, 8, 3);
            sourceField.Margin = new Thickness(4, 0, 4, 0);
            Paint(sourceField, Border.BackgroundProperty, "field");
            var sideTools = new DockPanel();
            DockPanel.SetDock(toggle, i == 0 ? Dock.Left : Dock.Right);
            sideTools.Children.Add(toggle);
            DockPanel.SetDock(choose, Dock.Right);
            sideTools.Children.Add(choose);
            sideTools.Children.Add(sourceField);
            message[i].Visibility = Visibility.Collapsed;
            var sideHead = Card(Above(sideTools, message[i]), 7);
            sideHead.CornerRadius = new CornerRadius(0);
            sideHead.BorderThickness = new Thickness(0, 0, i == 0 ? 1 : 0, 1);
            sideHead.AllowDrop = true;
            sideHead.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            sideHead.Drop += async (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths) await Replace(new(paths[0], Directory.Exists(paths[0]))); };
            Grid.SetColumn(sideHead, i);
            sourceBar.Children.Add(sideHead);
        }
        statusLine.Margin = new Thickness(12, 0, 0, 0);
        statusLine.FontSize = 11;
        var bottom = Ends(Bar(footer, statusLine), Bar(Icon("folder", 14, "muted"), Text("  仅在本机比较", 12, "muted")));
        var strip = Card(bottom, 7);
        strip.CornerRadius = new CornerRadius(0);
        strip.BorderThickness = new Thickness(0, 1, 0, 0);
        var paper = new DockPanel();
        DockPanel.SetDock(strip, Dock.Bottom);
        paper.Children.Add(strip);
        paper.Children.Add(diff);
        Grid.SetColumn(paper, 2);
        frame.Children.Add(paper);
        panel.Children.Add(Above(Stack(head, treeBand), frame));
        panel.SizeChanged += (_, _) => Arrange();
        PropertyChangedEventHandler changed = (_, e) =>
        {
            if (e.PropertyName == nameof(view.Lines))
                ShowLines();
            else if (e.PropertyName == nameof(view.Sources))
            {
                UpdateFilters();
                Arrange();
            }
        };
        panel.Loaded += async (_, _) =>
        {
            lifetime = new();
            var token = lifetime.Token;
            view.PropertyChanged += changed;
            Arrange();
            await view.RestoreAsync();
            if (token.IsCancellationRequested)
                return;
            if (view.FileIndex == null && view.DirectoryPair && view.Sources.All(s => s?.Sample != null))
                await FilterFiles(true);
            else
                await RebuildTrees();
            ShowLines();
        };
        panel.Unloaded += (_, _) => { view.PropertyChanged -= changed; selection++; view.Cancel(); lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null; };
        return Card(panel, 1);
    }
}
