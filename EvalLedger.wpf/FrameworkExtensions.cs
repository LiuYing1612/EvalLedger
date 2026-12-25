#if NETFRAMEWORK
using System.Text.RegularExpressions;

namespace EvalLedger.wpf;

internal static class FrameworkExtensions
{
    public static TValue? GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> values, TKey key) =>
        values.TryGetValue(key, out var value) ? value : default;

    public static TValue GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> values, TKey key, TValue fallback) =>
        values.TryGetValue(key, out var value) ? value : fallback;

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }

    public static bool Contains(this string text, string term, StringComparison comparison) =>
        text.IndexOf(term, comparison) >= 0;

    // CRLF is a single newline. Include the Unicode breaks recognized by string.ReplaceLineEndings.
    public static string ReplaceLineEndings(this string text, string newline) =>
        Regex.Replace(text, @"\r\n|[\r\n\f\u0085\u2028\u2029]", _ => newline);
}
#endif
