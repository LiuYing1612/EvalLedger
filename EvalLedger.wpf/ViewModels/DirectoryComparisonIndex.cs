using System.IO;
using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

internal sealed class DirectoryComparisonIndex
{
    private readonly Dictionary<string, string> states = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> changedParents = new(StringComparer.OrdinalIgnoreCase);
    public int Count => states.Count;
    public int Changed { get; private set; }
    public int Unreadable { get; private set; }
    public IEnumerable<string> ChangedDirectories => changedParents;
    public string State(string path) => states.GetValueOrDefault(path, "");
    public bool Includes(DocumentNode node) => node.Directory ? changedParents.Contains(node.Relative) : State(node.Relative) is "已修改" or "仅左侧" or "仅右侧";

    public static async Task<DirectoryComparisonIndex> ReadAsync(IDocumentReader reader, DocumentSource left, DocumentSource right, CancellationToken token)
    {
        async Task<Dictionary<string, string>> Walk(DocumentSource source)
        {
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>();
            pending.Enqueue("");
            while (pending.Count > 0)
            {
                var directory = pending.Dequeue();
                token.ThrowIfCancellationRequested();
                foreach (var node in await reader.ChildrenAsync(source, directory, token).ConfigureAwait(false))
                {
                    if (node.Directory)
                        pending.Enqueue(node.Relative);
                    else
                        found[node.Relative] = node.Relative;
                }
            }
            return found;
        }
        var files = await Task.WhenAll(Walk(left), Walk(right)).ConfigureAwait(false);
        var result = new DirectoryComparisonIndex();
        foreach (var path in files[0].Keys.Union(files[1].Keys, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            string state;
            if (!files[0].TryGetValue(path, out var a))
                state = "仅右侧";
            else if (!files[1].TryGetValue(path, out var b))
                state = "仅左侧";
            else
            {
                try
                {
                    var pair = await Task.WhenAll(reader.ReadAsync(left, a, token), reader.ReadAsync(right, b, token)).ConfigureAwait(false);
                    state = pair[0].ReplaceLineEndings("\n") == pair[1].ReplaceLineEndings("\n") ? "相同" : "已修改";
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    state = "无法比较";
                }
            }
            result.states[path] = state;
            if (state == "无法比较")
            {
                result.Unreadable++;
                continue;
            }
            if (state == "相同")
                continue;
            result.Changed++;
            int separator = path.LastIndexOf('/');
            while (separator >= 0)
            {
                result.changedParents.Add(path.Substring(0, separator));
                separator = separator == 0 ? -1 : path.LastIndexOf('/', separator - 1);
            }
        }
        return result;
    }
}
