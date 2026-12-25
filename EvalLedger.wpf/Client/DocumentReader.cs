using System.IO;
using System.Text;

namespace EvalLedger.wpf.Client;

public sealed record DocumentSource(string Path, bool IsDirectory, Dictionary<string, string>? Sample = null);
public sealed record DocumentNode(string Relative, bool Directory)
{
    public string Name => System.IO.Path.GetFileName(Relative);
}
public interface IDocumentReader
{
    Task<IReadOnlyList<DocumentNode>> ChildrenAsync(DocumentSource source, string relative, CancellationToken token);
    Task<string> ReadAsync(DocumentSource source, string relative, CancellationToken token);
}

public sealed class LocalDocumentReader : IDocumentReader
{
    public Task<IReadOnlyList<DocumentNode>> ChildrenAsync(DocumentSource source, string relative, CancellationToken token) =>
        Task.Run<IReadOnlyList<DocumentNode>>(() =>
        {
            var prefix = relative.Length > 0 ? relative + "/" : "";
            var nodes = new List<DocumentNode>();
            if (source.Sample is { } sample)
            {
                foreach (var key in sample.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    var rest = key.Substring(prefix.Length).Split('/');
                    nodes.Add(new(prefix + rest[0], rest.Length > 1));
                }
            }
            else
                foreach (var item in new DirectoryInfo(Path.Combine(source.Path, relative)).EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        continue;
                    nodes.Add(new(prefix + item.Name, item.Attributes.HasFlag(FileAttributes.Directory)));
                }
            return nodes.Distinct().OrderByDescending(n => n.Directory).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, token);

    public async Task<string> ReadAsync(DocumentSource source, string relative, CancellationToken token)
    {
        if (source.Sample != null)
            return source.Sample[relative];
        using var file = new FileStream(source.IsDirectory ? Path.Combine(source.Path, relative) : source.Path,
            FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.Asynchronous);
        const int limit = 1024 * 1024;
        if (file.Length > limit)
            throw new InvalidDataException("文件超过 1 MiB，无法预览。");
        var buffer = new byte[limit + 1];
        int count = 0;
        while (count < buffer.Length)
        {
            int read = await file.ReadAsync(buffer, count, buffer.Length - count, token).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
        }
        if (count > limit)
            throw new InvalidDataException("文件超过 1 MiB，无法预览。");
        Encoding encoding = new UTF8Encoding(false, true);
        int offset = 0;
        if (count >= 2 && ((buffer[0] == 0xff && buffer[1] == 0xfe) || (buffer[0] == 0xfe && buffer[1] == 0xff)))
        {
            encoding = new UnicodeEncoding(buffer[0] == 0xfe, false, true);
            offset = 2;
        }
        try
        {
            var text = encoding.GetString(buffer, offset, count - offset).TrimStart('\uFEFF');
            if (text.Any(c => c is < '\t' or '\v' or (>= '\u000e' and <= '\u001f')))
                throw new InvalidDataException("二进制文件，无法显示文本。");
            return text;
        }
        catch (DecoderFallbackException) { throw new InvalidDataException("文件不是有效的 " + encoding.WebName.ToUpperInvariant() + " 文本。"); }
    }
}
