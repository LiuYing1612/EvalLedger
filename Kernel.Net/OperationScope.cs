using System.Diagnostics;

namespace Kernel.Net;

public sealed record OperationResult(string Module, string Operation, string Outcome, string TraceId, double ElapsedMilliseconds);

public sealed class OperationScope : IDisposable
{
    private readonly Activity activity;
    private readonly string module;
    private readonly Action<OperationResult>? report;
    private string outcome = "Failure";

    public OperationScope(string module, string operation, Action<OperationResult>? report)
    {
        this.module = module;
        this.report = report;
        activity = new Activity(operation).SetIdFormat(ActivityIdFormat.W3C).Start();
    }

    public void Succeed() => outcome = "Success";
    public void Dispose()
    {
        activity.Stop();
        report?.Invoke(new OperationResult(module, activity.OperationName, outcome, activity.TraceId.ToString(), activity.Duration.TotalMilliseconds));
        activity.Dispose();
    }
}
