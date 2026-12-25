using System.ComponentModel;

namespace EvalLedger.wpf.ViewModels;

internal sealed record TableRow(string Id, string[] Cells, Action? Open = null, string Detail = "", string OwnerInitial = "")
{
    public string this[int column] => column < Cells.Length ? Cells[column] : "";
}

internal sealed class TableViewModel(bool paged) : Observable
{
    private List<TableRow> source = [];
    private int page, sortColumn = -1, pageSize = 10;
    private bool descending;
    public IReadOnlyList<TableRow> Rows { get; private set; } = [];
    public int Count => source.Count;
    public int Page => page + 1;
    public int Pages => paged ? Math.Max(1, (int)Math.Ceiling(Count / (double)pageSize)) : 1;
    public string Summary => $"共 {Count} 条  ·  {Page} / {Pages}   ";

    public void Replace(IEnumerable<TableRow> rows)
    {
        source = rows.ToList();
        Update();
    }
    public void SetPageSize(int size)
    {
        pageSize = size;
        page = 0;
        Update();
    }
    public void GoTo(int number)
    {
        page = LayoutMath.Clamp(number, 1, Pages) - 1;
        Update();
    }
    public void Sort(int column)
    {
        descending = column == sortColumn && !descending;
        sortColumn = column;
        page = 0;
        Update();
    }
    public ListSortDirection? Direction(int column) => column != sortColumn ? null :
        descending ? ListSortDirection.Descending : ListSortDirection.Ascending;

    private static int Compare(string left, string right)
    {
        if (decimal.TryParse(left, out var a) && decimal.TryParse(right, out var b))
            return a.CompareTo(b);
        return StringComparer.CurrentCultureIgnoreCase.Compare(left, right);
    }
    private void Update()
    {
        page = LayoutMath.Clamp(page, 0, Pages - 1);
        IEnumerable<TableRow> ordered = source;
        if (sortColumn >= 0)
        {
            var comparer = Comparer<string>.Create(Compare);
            ordered = descending ? source.OrderByDescending(r => r[sortColumn], comparer) : source.OrderBy(r => r[sortColumn], comparer);
        }
        Rows = (paged ? ordered.Skip(page * pageSize).Take(pageSize) : ordered).ToArray();
        Changed(nameof(Rows));
    }
}
