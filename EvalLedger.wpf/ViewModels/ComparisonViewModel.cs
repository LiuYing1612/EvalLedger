using System.IO;
using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

public sealed record DiffLine(int? LeftNumber, string? Left, int? RightNumber, string? Right)
{
    public bool Changed => Left != Right;
    public string LeftMark => Left == null ? "" : (Changed ? "− " : "  ") + LeftNumber;
    public string RightMark => Right == null ? "" : (Changed ? "+ " : "  ") + RightNumber;
    public (string Before, string Marked, string After) Parts(bool left)
    {
        string value = (left ? Left : Right) ?? "", other = (left ? Right : Left) ?? "";
        if (!Changed)
            return (value, "", "");
        int common = Math.Min(value.Length, other.Length), start = 0, end = 0;
        while (start < common && value[start] == other[start])
            start++;
        while (end < common - start && value[value.Length - end - 1] == other[other.Length - end - 1])
            end++;
        return (value.Substring(0, start), value.Substring(start, value.Length - start - end), value.Substring(value.Length - end));
    }
    public string LeftBefore => Parts(true).Before;
    public string LeftChange => Parts(true).Marked;
    public string LeftAfter => Parts(true).After;
    public string RightBefore => Parts(false).Before;
    public string RightChange => Parts(false).Marked;
    public string RightAfter => Parts(false).After;
}
public sealed class ComparisonViewModel(IDocumentReader reader, DocumentSource? left, DocumentSource? right) : Observable
{
    public DocumentSource?[] Sources { get; } = [left, right];
    public DocumentNode?[] Nodes { get; } = new DocumentNode?[2];
    public HashSet<string>[] Expanded { get; } = [[], []];
    public bool[] TreeVisible { get; } = [true, true];
    public double[] Widths { get; } = [176, 176];
    public double[] Heights { get; } = [145, 145];
    public IReadOnlyList<DiffLine> Lines { get; private set; } = [];
    private DiffLine[] changeStarts = [];
    private int changeIndex = -1;
    private bool onlyDifferences;
    public IReadOnlyList<DiffLine> VisibleLines { get; private set; } = [];
    public string DifferenceSummary { get; private set; } = "";
    public string Position => changeStarts.Length == 0 ? "0 / 0" : $"{(changeIndex < 0 ? "—" : (changeIndex + 1).ToString())} / {changeStarts.Length}";
    public bool OnlyDifferences
    {
        get => onlyDifferences;
        set
        {
            if (Set(ref onlyDifferences, value))
                UpdateVisibleLines();
        }
    }
    public DiffLine? MoveToChange(int direction)
    {
        if (changeStarts.Length == 0)
            return null;
        changeIndex = changeIndex < 0 ? (direction > 0 ? 0 : changeStarts.Length - 1) : (changeIndex + direction + changeStarts.Length) % changeStarts.Length;
        Changed(nameof(Position));
        return changeStarts[changeIndex];
    }
    private void UpdateVisibleLines()
    {
        VisibleLines = OnlyDifferences ? Lines.Where(l => l.Changed).ToArray() : Lines;
        Changed(nameof(VisibleLines));
    }
    private void PublishLines()
    {
        changeIndex = -1;
        changeStarts = Lines.Where((line, i) => line.Changed && (i == 0 || !Lines[i - 1].Changed)).ToArray();
        int removed = Lines.Count(l => l.Changed && l.Left != null);
        int added = Lines.Count(l => l.Changed && l.Right != null);
        DifferenceSummary = $"{changeStarts.Length} 处差异     − {removed} 行     + {added} 行";
        Changed(nameof(DifferenceSummary));
        Changed(nameof(Position));
        UpdateVisibleLines();
        Changed(nameof(Lines));
    }
    public string[] Messages { get; } = ["", ""];
    public string Status { get; private set; } = "";
    internal DirectoryComparisonIndex? FileIndex { get; private set; }
    internal bool ChangedFilesOnly { get; private set; }
    internal bool DirectoryPair => Sources.All(s => s?.IsDirectory == true);
    private CancellationTokenSource? indexRequest;
    internal async Task FilterFilesAsync(bool changedOnly, CancellationToken lifetime)
    {
        indexRequest?.Cancel();
        if (!DirectoryPair)
            return;
        if (!changedOnly || FileIndex != null)
        {
            ChangedFilesOnly = changedOnly;
            return;
        }
        var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        indexRequest = request;
        try
        {
            var index = await DirectoryComparisonIndex.ReadAsync(reader, Sources[0]!, Sources[1]!, request.Token);
            request.Token.ThrowIfCancellationRequested();
            FileIndex = index;
            ChangedFilesOnly = true;
            if (Sources.All(s => s?.Sample != null))
                foreach (var expanded in Expanded)
                    expanded.UnionWith(index.ChangedDirectories);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (request == indexRequest)
                indexRequest = null;
            request.Dispose();
        }
    }

    internal bool CanEdit => pending == null && !Nodes.Any(n => n?.Directory == true) && Messages.All(string.IsNullOrEmpty);
    internal string EditableText(bool left) => string.Join(Environment.NewLine, Lines.Select(l => left ? l.Left : l.Right).Where(value => value != null));
    internal async Task ApplyDraftAsync(string leftText, string rightText)
    {
        Cancel();
        var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var lines = await Task.Run(() => Diff(leftText, rightText, request.Token), request.Token);
            request.Token.ThrowIfCancellationRequested();
            Lines = lines;
            Status = "临时文本 · " + (lines.Any(l => l.Changed) ? "已修改" : "相同");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (pending == request)
            {
                pending = null;
                Changed(nameof(Status));
                PublishLines();
            }
            request.Dispose();
        }
    }
    private CancellationTokenSource? pending;
    private int selectedSide;
    public void Cancel()
    {
        pending?.Cancel();
    }
    public Task<IReadOnlyList<DocumentNode>> ChildrenAsync(int side, string parent, CancellationToken token) =>
        Sources[side] is { } source ? reader.ChildrenAsync(source, parent, token) : Task.FromResult<IReadOnlyList<DocumentNode>>([]);
    public async Task SetSourceAsync(int side, DocumentSource source)
    {
        Cancel();
        indexRequest?.Cancel();
        FileIndex = null;
        ChangedFilesOnly = false;
        Sources[side] = source;
        Expanded[side].Clear();
        Nodes[side] = source.IsDirectory ? new("", true) : new("", false);
        Changed(nameof(Sources));
        if (source.IsDirectory)
            await SelectAsync(side, Nodes[side]!);
        else if (Sources[1 - side]?.IsDirectory == true && Nodes[1 - side] is { Directory: false } other)
            await SelectAsync(1 - side, other);
        else
            await SelectAsync(side, Nodes[side]!);
    }
    public async Task RestoreAsync()
    {
        if (Sources.All(s => s == null))
        {
            Status = "请选择文件或目录。";
            Changed(nameof(Status));
            return;
        }
        if (Nodes[selectedSide] != null)
        {
            await SelectAsync(selectedSide, Nodes[selectedSide]!);
            return;
        }
        if (Sources[0]?.Sample != null)
        {
            await SelectAsync(0, new("tasks/task-017/prompt.md", false));
            return;
        }
        int side = Sources[0] == null ? 1 : 0;
        await SelectAsync(side, new("", Sources[side]!.IsDirectory));
    }
    private async Task<DocumentNode?> Match(int other, DocumentNode node, CancellationToken token)
    {
        if (Sources[other] is not { } source)
            return null;
        if (!source.IsDirectory)
            return node.Directory ? null : new("", false);
        if (node.Relative.Length == 0)
            return node.Directory ? new("", true) : null;
        string parent = "";
        foreach (var part in node.Relative.Split('/'))
        {
            var nodes = await reader.ChildrenAsync(source, parent, token);
            var child = nodes.FirstOrDefault(n => n.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (child == null)
                return null;
            parent = child.Relative;
            if (string.Equals(parent, node.Relative, StringComparison.OrdinalIgnoreCase))
                return child.Directory == node.Directory ? child : null;
            if (!child.Directory)
                return null;
        }
        return null;
    }
    public async Task SelectAsync(int side, DocumentNode node)
    {
        Cancel();
        var request = new CancellationTokenSource();
        pending = request;
        var token = request.Token;
        selectedSide = side;
        Nodes[side] = node;
        Nodes[1 - side] = null;
        Lines = [];
        Messages[0] = Messages[1] = "";
        Status = node.Directory ? "目录" : "读取中…";
        PublishLines();
        Changed(nameof(Status));
        try
        {
            var match = Sources[side]!.IsDirectory ? await Match(1 - side, node, token) :
                Sources[1 - side] is { IsDirectory: false } ? new DocumentNode("", false) : null;
            if (token.IsCancellationRequested)
                return;
            Nodes[1 - side] = match;
            for (int i = 0; i < 2; i++)
            {
                if (Nodes[i] is not { } n)
                    continue;
                var parts = n.Relative.Split('/');
                string parent = "";
                foreach (var p in parts.Take(parts.Length - 1))
                {
                    parent = parent == "" ? p : parent + "/" + p;
                    Expanded[i].Add(parent);
                }
                Expanded[i].Add("");
            }
            Changed(nameof(Nodes));
            if (node.Directory)
            {
                Status = "目录 · " + (node.Relative == "" ? Sources[side]!.Path : node.Relative);
                Changed(nameof(Status));
                return;
            }
            async Task<(string? Text, string Error)> Load(int i)
            {
                if (Sources[i] == null || Nodes[i] is not { Directory: false } n)
                    return (null, "");
                try
                {
                    return (await reader.ReadAsync(Sources[i]!, n.Relative, token), "");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return (null, e.Message); }
            }
            var pair = await Task.WhenAll(Load(0), Load(1));
            token.ThrowIfCancellationRequested();
            var lines = await Task.Run(() => Diff(pair[0].Text, pair[1].Text, token), token);
            token.ThrowIfCancellationRequested();
            Lines = lines;
            Messages[0] = pair[0].Error;
            Messages[1] = pair[1].Error;
            Status = pair.Any(p => p.Error != "") ? "读取失败" : Nodes[0] == null ? "仅右侧" : Nodes[1] == null ? "仅左侧" : lines.Any(l => l.Changed) ? "已修改" : "相同";
            if (node.Relative != "")
                Status += "   " + node.Relative;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!token.IsCancellationRequested)
                Status = "读取失败 · " + e.Message;
        }
        finally { if (pending == request) { pending = null; Changed(nameof(Status)); PublishLines(); } request.Dispose(); }
    }
    // Align on the nearest common line in a bounded window so large, unrelated files stay responsive.
    public static List<DiffLine> Diff(string? left, string? right, CancellationToken token = default)
    {
        static string[] Split(string? s) => s is { Length: > 0 } ? s.ReplaceLineEndings("\n").Split('\n') : [];
        var a = Split(left);
        var b = Split(right);
        var rows = new List<DiffLine>();
        int i = 0, j = 0;
        void Add(bool useLeft, bool useRight)
        {
            rows.Add(new(useLeft ? i + 1 : null, useLeft ? a[i++] : null, useRight ? j + 1 : null, useRight ? b[j++] : null));
        }
        int aEnd = a.Length, bEnd = b.Length;
        while (aEnd > 0 && bEnd > 0 && a[aEnd - 1] == b[bEnd - 1])
        {
            aEnd--;
            bEnd--;
        }
        while (i < aEnd || j < bEnd)
        {
            token.ThrowIfCancellationRequested();
            if (i == aEnd)
            {
                Add(false, true);
                continue;
            }
            if (j == bEnd)
            {
                Add(true, false);
                continue;
            }
            if (a[i] == b[j])
            {
                Add(true, true);
                continue;
            }
            int skipA = Array.IndexOf(a, b[j], i + 1, Math.Min(32, aEnd - i - 1));
            int skipB = Array.IndexOf(b, a[i], j + 1, Math.Min(32, bEnd - j - 1));
            if (skipA >= 0 && (skipB < 0 || skipA - i <= skipB - j))
            {
                while (i < skipA)
                    Add(true, false);
            }
            else if (skipB >= 0)
            {
                while (j < skipB)
                    Add(false, true);
            }
            else
                Add(true, true);
        }
        while (i < a.Length)
        {
            token.ThrowIfCancellationRequested();
            Add(true, true);
        }
        return rows;
    }
}
