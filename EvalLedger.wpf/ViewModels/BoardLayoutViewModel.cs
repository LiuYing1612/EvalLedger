namespace EvalLedger.wpf.ViewModels;

public sealed record TileBox(string Key, double X, double Y, double W, double H);

public sealed class BoardLayoutViewModel
{
    public static readonly IReadOnlyDictionary<string, string> Titles = new Dictionary<string, string>
    {
        ["trend"] = "评测趋势",
        ["distribution"] = "状态分布",
        ["recent"] = "最近快照",
        ["activity"] = "项目动态"
    };
    private static readonly TileBox[] Defaults = [new("trend",0,0,.75,432),new("distribution",.757,0,.243,432),
        new("recent",0,444,.75,284),new("activity",.757,444,.243,284)];
    private TileBox[] saved;
    private TileBox[]? draft;
    public BoardLayoutViewModel(TileBox[]? savedLayout)
    {
        IsCustom = savedLayout != null;
        saved = (savedLayout ?? Defaults).Where(t => Titles.ContainsKey(t.Key) && LayoutMath.IsFinite(t.X + t.Y + t.W + t.H))
            .GroupBy(t => t.Key).Select(group => Clamp(group.First())).ToArray();
    }
    public IReadOnlyList<TileBox> Tiles => draft ?? saved;
    public bool Editing => draft != null;
    public bool IsCustom { get; private set; }
    public void FitDefault(double viewportHeight)
    {
        if (Editing || IsCustom || viewportHeight <= 0)
            return;
        const double gap = 12;
        double usable = LayoutMath.Clamp(viewportHeight - gap, 610, 1800);
        double upper = Math.Min(900, Math.Round(usable * .6));
        saved = Defaults.Select(t => t.Y == 0 ? t with { H = upper } :
            t with { Y = upper + gap, H = usable - upper }).ToArray();
    }
    public void Begin() => draft ??= saved.ToArray();
    public TileBox[] Save()
    {
        saved = draft ?? saved;
        IsCustom = true;
        draft = null;
        return saved.ToArray();
    }
    public void Cancel() => draft = null;
    public void Remove(string key)
    {
        if (draft != null)
            draft = draft.Where(t => t.Key != key).ToArray();
    }
    public void Add(string key, double? x = null, double? y = null)
    {
        var current = draft ??= saved.ToArray();
        if (!Titles.ContainsKey(key) || current.Any(t => t.Key == key))
            return;
        var tile = Defaults.First(t => t.Key == key);
        draft = [.. current, Clamp(tile with { X = x ?? 0, Y = y ?? current.Select(t => t.Y + t.H + 6).DefaultIfEmpty().Max() })];
    }
    public void Set(int index, TileBox tile)
    {
        if (draft != null)
            draft[index] = Clamp(tile);
    }
    public void Adjust(int index, bool resize, double dx, double dy, double width, bool snap)
    {
        if (draft == null)
            return;
        var t = draft[index];
        var next = resize ? t with
        {
            W = t.W + dx / width,
            H = t.H + dy
        } : t with
        {
            X = t.X + dx / width,
            Y = t.Y + dy
        };
        if (snap && !resize)
        {
            var others = draft.Where(o => o.Key != t.Key).ToList();
            foreach (var other in others)
            {
                if (Math.Abs(next.X - other.X) * width < 4)
                    next = next with
                    {
                        X = other.X
                    };
                if (Math.Abs(next.Y - other.Y) < 4)
                    next = next with
                    {
                        Y = other.Y
                    };
            }
        }
        Set(index, next);
    }
    private static TileBox Clamp(TileBox t)
    {
        double width = LayoutMath.Clamp(t.W, .16, 1);
        return t with
        {
            X = LayoutMath.Clamp(t.X, 0, 1 - width),
            Y = Math.Max(0, t.Y),
            W = width,
            H = LayoutMath.Clamp(t.H, 160, 900)
        };
    }
}
