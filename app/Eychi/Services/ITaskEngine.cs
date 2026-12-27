using Eychi.Models;

namespace Eychi.Services;

/// <summary>The seam between the pill and the "doing". AgentEngine is the real implementation.</summary>
public interface ITaskEngine
{
    IAsyncEnumerable<TaskProgress> RunAsync(string request, CancellationToken ct);
    void Reset();
    bool HasContext { get; }
}
