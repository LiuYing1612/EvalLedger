using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using EvalLedger.wpf.ViewModels;
using static EvalLedger.wpf.Views.Ui;

namespace EvalLedger.wpf.Views;

internal sealed class BrowserTable : DockPanel
{
    private readonly DataGrid grid;
    private readonly string[] headers;
    private readonly TableViewModel model;
    private readonly TextBlock count = Text("", 12, "muted"), empty = Text("", 14, "muted");
    private readonly Button previous, next;
    private readonly TextBox jump;
    private readonly ComboBox sizes;
    private readonly WrapPanel pages = Bar();
    public DataGrid GridView => grid;
    public BrowserTable(string title, string[] headers, bool paged = true, int linkColumn = -1)
    {
        this.headers = headers;
        model = new(paged);
        DataContext = model;
        grid = Named(new DataGrid
        {
            IsReadOnly = true,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            CanUserReorderColumns = false,
            SelectionMode = DataGridSelectionMode.Single,
            SelectionUnit = DataGridSelectionUnit.FullRow
        }, title);
        for (int i = 0; i < headers.Length; i++)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, paged ? TextAlignment.Center : TextAlignment.Left));
            if (i == Math.Max(linkColumn, 0))
                style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("EvalLedger.Brush.table-ink")));
            var column = new DataGridTextColumn
            {
                Header = headers[i],
                Binding = new Binding("[" + i + "]"),
                SortMemberPath = i.ToString(),
                ElementStyle = style,
                Width = new DataGridLength(i == Math.Max(linkColumn, 0) ? 1.8 : 1, DataGridLengthUnitType.Star),
                MinWidth = i == Math.Max(linkColumn, 0) ? 122 : Math.Max(68, headers[i].Length * 14 + 22)
            };
            grid.Columns.Add(column);
        }
        grid.Sorting += (_, e) => { e.Handled = true; model.Sort(grid.Columns.IndexOf(e.Column)); };
        if (paged)
        {
            var headerStyle = new Style(typeof(DataGridColumnHeader), (Style)Application.Current.FindResource(typeof(DataGridColumnHeader)));
            headerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("EvalLedger.Brush.table-paper")));
            headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("EvalLedger.Brush.accent")));
            grid.ColumnHeaderStyle = headerStyle;
        }
        grid.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && grid.SelectedItem is TableRow row) { e.Handled = true; row.Open?.Invoke(); } else if (e.Key == Key.Space && grid.CurrentItem is TableRow current) { e.Handled = true; grid.SelectedItem = current; } };
        grid.MouseDoubleClick += (_, e) => { if (Ancestor<DataGridRow>(e.OriginalSource as DependencyObject)?.Item is TableRow row) { e.Handled = true; row.Open?.Invoke(); } };
        grid.PreviewMouseLeftButtonUp += (_, e) => { var cell = Ancestor<DataGridCell>(e.OriginalSource as DependencyObject); if (linkColumn >= 0 && cell?.Column.DisplayIndex == linkColumn && cell.DataContext is TableRow row) { grid.SelectedItem = row; cell.Focus(); row.Open?.Invoke(); e.Handled = true; } };
        var caption = Text(title, 15, "text", true);
        caption.Margin = new Thickness(0, 4, 0, 12);
        if (!string.IsNullOrEmpty(title))
        {
            SetDock(caption, Dock.Top);
            Children.Add(caption);
        }
        previous = Button("‹", () => model.GoTo(model.Page - 1));
        next = Button("›", () => model.GoTo(model.Page + 1));
        Named(previous, title + "上一页");
        Named(next, title + "下一页");
        jump = Input(title + "页码");
        jump.Width = 43;
        jump.KeyDown += (_, e) => { if (e.Key == Key.Enter) { if (int.TryParse(jump.Text, out var number)) model.GoTo(number); else Render(); e.Handled = true; } };
        sizes = Select(title + "每页条数", ["10 条/页", "20 条/页", "50 条/页"]);
        sizes.SelectionChanged += (_, _) => model.SetPageSize(new[] { 10, 20, 50 }[sizes.SelectedIndex]);
        var pager = Bar(count, sizes, previous, pages, next, Text("  前往", 12, "muted"), jump, Text("页", 12, "muted"));
        pager.Margin = new Thickness(0, 5, 0, 0);
        pager.HorizontalAlignment = HorizontalAlignment.Right;
        SetDock(pager, Dock.Bottom);
        if (paged)
            Children.Add(pager);
        var host = new Grid();
        host.Children.Add(grid);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new Thickness(8, 42, 8, 0);
        host.Children.Add(empty);
        Children.Add(host);
        model.PropertyChanged += (_, _) => Render();
    }
    public void FormatColumn(int index, double weight, double minimum, string? template = null)
    {
        var col = grid.Columns[index];
        if (template != null)
        {
            grid.Columns.RemoveAt(index);
            col = new DataGridTemplateColumn { Header = col.Header, SortMemberPath = index.ToString(), CellTemplate = (DataTemplate)Application.Current.FindResource(template) };
            grid.Columns.Insert(index, col);
        }
        col.Width = new DataGridLength(weight, DataGridLengthUnitType.Star);
        col.MinWidth = minimum;
    }
    public void SetRows(IEnumerable<TableRow> items, string emptyMessage = "暂无记录。")
    {
        empty.Text = emptyMessage;
        model.Replace(items);
    }
    private void Render()
    {
        var selected = (grid.SelectedItem as TableRow)?.Id;
        grid.ItemsSource = model.Rows;
        grid.SelectedItem = model.Rows.FirstOrDefault(r => r.Id == selected);
        for (int i = 0; i < headers.Length; i++)
            grid.Columns[i].SortDirection = model.Direction(i);
        jump.Text = model.Page.ToString();
        count.Text = $"共 {model.Count} 条  ";
        pages.Children.Clear();
        int first = Math.Max(1, Math.Min(model.Page - 2, model.Pages - 4));
        for (int n = first; n <= Math.Min(model.Pages, first + 4); n++)
        {
            int target = n;
            var item = Button(n.ToString(), () => model.GoTo(target));
            item.MinWidth = 27;
            item.MinHeight = 27;
            item.Padding = new Thickness(4, 1, 4, 1);
            item.Background = Brushes.Transparent;
            item.BorderThickness = new Thickness(n == model.Page ? 1 : 0);
            Paint(item, Control.BorderBrushProperty, "accent");
            pages.Children.Add(item);
        }
        previous.IsEnabled = model.Page > 1;
        next.IsEnabled = model.Page < model.Pages;
        empty.Visibility = model.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
