using EvalLedger.wpf.Client;

namespace EvalLedger.wpf.ViewModels;

public sealed class WorkListViewModel(WorkspaceViewModel workspace) : Observable
{
    public static readonly string[] Stages = ["待开始", "进行中", "已完成"];
    public static readonly string[] Priorities = ["未设置", "P1 紧急", "P2 高", "P3 中", "P4 低"];
    private string term = "", type = "全部类型", stage = "全部";
    public string Term
    {
        get => term; set
        {
            if (Set(ref term, value))
                Changed(nameof(Rows));
        }
    }
    public string Type
    {
        get => type; set
        {
            if (Set(ref type, value))
                Changed(nameof(Rows));
        }
    }
    public string Stage
    {
        get => stage; set
        {
            if (Set(ref stage, value))
                Changed(nameof(Rows));
        }
    }
    public IEnumerable<WorkItem> Matches => workspace.Data.Work.Where(x => x.Owner == workspace.User!.Name &&
        (Type == "全部类型" || Type == TypeName(x)) && ($"#{x.Number}\n{x.Title}\n{x.Progress.Note}").Contains(Term.Trim(), StringComparison.OrdinalIgnoreCase));
    public IEnumerable<WorkItem> Rows => Matches.Where(x => Stage == "全部" || Stage == Stages[x.Latest.Status]).OrderByDescending(x => x.Latest.At);
    public bool Filtered => Term != "" || Type != "全部类型" || Stage != "全部";
    public static string TypeName(WorkItem x) => x.Type == "bug" ? "缺陷" : "任务";
    public void Reset()
    {
        Term = "";
        Type = "全部类型";
        Stage = "全部";
    }
}
public sealed class KnowledgeViewModel(WorkspaceViewModel workspace) : Observable
{
    private string term = "", selected = "";
    public string Term
    {
        get => term; set
        {
            if (Set(ref term, value))
                Refresh();
        }
    }
    public IEnumerable<Note> Rows => workspace.Data.Notes.Where(x => (x.Title + "\n" + x.Body).Contains(Term.Trim(), StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.UpdatedAt ?? x.At);
    public Note? Selected
    {
        get => Rows.FirstOrDefault(x => x.Id == selected) ?? Rows.FirstOrDefault(); set
        {
            selected = value?.Id ?? "";
            Changed();
        }
    }
    public void Refresh()
    {
        Changed(nameof(Rows));
        Changed(nameof(Selected));
    }
}
public sealed class RecordsViewModel(WorkspaceViewModel workspace) : Observable
{
    private string term = "", basis = "采集时间";
    private DateTime? from, to;
    public string Term
    {
        get => term; set
        {
            if (Set(ref term, value))
                Refresh();
        }
    }
    public string Basis
    {
        get => basis; set
        {
            if (Set(ref basis, value))
                Refresh();
        }
    }
    public DateTime? From
    {
        get => from; set
        {
            if (Set(ref from, value))
                Refresh();
        }
    }
    public DateTime? To
    {
        get => to; set
        {
            if (Set(ref to, value))
                Refresh();
        }
    }
    public bool Invalid => From > To;
    public IEnumerable<Snapshot> Rows => workspace.Data.Snapshots.Where(s =>
    {
        IEnumerable<DateTimeOffset?> dates = Basis switch
        {
            "评测时间" => [s.Evaluation.EvaluatedAt],
            "Blob 最后修改时间" => s.Assets.Select(a => a.At),
            _ => [s.At]
        };
        var matches = From == null && To == null || dates.Any(d => d.HasValue && (From == null || d.Value.Date >= From) && (To == null || d.Value.Date <= To));
        return matches && !Invalid && string.Join(" ", s.Id, s.Title, s.JobId, s.Evaluation.Dataset, s.Evaluation.Evaluator, s.Collector,
            string.Join(" ", s.Evaluation.Models.Select(m => m.Model))).Contains(Term.Trim(), StringComparison.OrdinalIgnoreCase);
    }).OrderByDescending(s => s.At);
    public void Reset()
    {
        Term = "";
        Basis = "采集时间";
        From = null;
        To = null;
    }
    public void Refresh() => Changed(nameof(Rows));
}
public sealed class DeskEditorViewModel : Observable
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string Type { get; set; } = "任务";
    public string Priority { get; set; } = "未设置";
    public string Stage { get; set; } = "待开始";
    public string Progress { get; set; } = "";
    private static void Required(string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("请填写" + label + "。");
    }
    public async Task<WorkItem> SaveWork(WorkspaceViewModel vm, WorkItem? current, bool progress)
    {
        if (progress)
            Required(Progress, "进展说明");
        else
            Required(Title, "标题");
        var who = vm.User!.Name;
        var item = current ?? new WorkItem(Guid.NewGuid().ToString("N"), 0, "task", 0, "", "", who, who, "", []);
        if (!progress)
            item = item with
            {
                Title = Title.Trim(),
                Body = Body.Trim(),
                Ref = Evidence,
                Type = Type == "缺陷" ? "bug" : "task",
                Priority = Array.IndexOf(WorkListViewModel.Priorities, Priority)
            };
        var changes = new List<string>();
        if (current != null && !progress)
        {
            void Change(string field, string oldValue, string newValue)
            {
                if (oldValue != newValue)
                    changes.Add($"{field}：{oldValue} → {newValue}");
            }
            Change("标题", current.Title, item.Title);
            Change("工作描述", current.Body, item.Body);
            Change("关联证据", current.Ref, item.Ref);
            Change("类型", WorkListViewModel.TypeName(current), WorkListViewModel.TypeName(item));
            Change("优先级", WorkListViewModel.Priorities[current.Priority], WorkListViewModel.Priorities[item.Priority]);
        }
        var description = progress ? Progress.Trim() : current == null ? "登记工作项" : changes.Count > 0 ? string.Join("\n", changes) : "保存工作项";
        var update = new Update(DateTimeOffset.Now, progress ? Array.IndexOf(WorkListViewModel.Stages, Stage) : current?.Latest.Status ?? 0, description, who, progress || current == null ? "progress" : "edit");
        return await vm.SaveWorkAsync(item, update);
    }
    public async Task<Note> SaveNote(WorkspaceViewModel vm, Note? current)
    {
        Required(Title, "标题");
        Required(Body, "正文");
        var now = DateTimeOffset.Now;
        var who = vm.User!.Name;
        var item = current ?? new Note(Guid.NewGuid().ToString("N"), "", "", who, now, "");
        return await vm.SaveNoteAsync(item with
        {
            Title = Title.Trim(),
            Body = Body.Trim(),
            Ref = Evidence,
            UpdatedAt = current == null ? null : now,
            UpdatedBy = current == null ? null : who
        });
    }
}
