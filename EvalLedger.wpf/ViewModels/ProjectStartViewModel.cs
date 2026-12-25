namespace EvalLedger.wpf.ViewModels;

public sealed record ProjectDestination(string Name, string Summary, string Glyph);

public sealed class ProjectStartViewModel(WorkspaceViewModel workspace, Action register, Func<Task> import, Action<Exception> failed)
{
    public string ProjectName { get; } = workspace.Current.Name;
    public Command Register { get; } = new(_ => register());
    public AsyncCommand Import { get; } = new(import, failed);
    public Command Navigate { get; } = workspace.Navigate;
    public IReadOnlyList<ProjectDestination> Destinations { get; } =
    [
        new("评测记录", $"{workspace.Data.Snapshots.Count} 份快照", "file-clock"),
        new("我负责的工作", $"{new WorkListViewModel(workspace).Matches.Count()} 项工作", "work-task"),
        new("项目知识库", $"{workspace.Data.Notes.Count} 篇心得", "file-text")
    ];
}
