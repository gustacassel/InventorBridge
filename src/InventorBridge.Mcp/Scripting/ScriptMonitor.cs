using ModelContextProtocol.Protocol;

namespace InventorBridge.Mcp.Scripting;

/// <summary>
/// Keeps track of the run_csharp script that is still running after the tool call returned.
/// </summary>
/// <remarks>
/// A COM call cannot be safely interrupted, so a long script is not killed: run_csharp returns
/// "still running" and the agent picks up the result later with script_result. Meanwhile the STA thread is
/// busy, so the other Inventor tools answer "busy" instead of waiting in the queue.
/// Only one script runs at a time, because every Inventor call goes through the one STA thread.
/// </remarks>
public sealed class ScriptMonitor
{
    private readonly object gate = new();
    private readonly SemaphoreSlim turn = new(1, 1);
    private Task<CallToolResult>? task;
    private bool detached;
    private string description = "";
    private DateTime startedUtc;
    private IntPtr inventorWindow;

    /// <summary>
    /// Inventor's main window, recorded by the script before it starts, so the windows Inventor opens while the
    /// script is blocked can be found without COM.
    /// </summary>
    public IntPtr InventorWindow
    {
        get { lock (gate) { return inventorWindow; } }
        set { lock (gate) { inventorWindow = value; } }
    }

    /// <summary>Description of the running script and how long it has run, or null when none is running.</summary>
    public string? DescribeRunning()
    {
        lock (gate)
        {
            if (task is null || task.IsCompleted)
            {
                return null;
            }

            return $"\"{description}\", running for {(DateTime.UtcNow - startedUtc).TotalSeconds:0} s";
        }
    }

    /// <summary>
    /// Waits until no other call is using Inventor, up to the timeout: calls the agent sends together wait their
    /// turn instead of answering "busy". True when the turn was taken; the caller then releases it, or hands it to
    /// <see cref="Track"/>, which releases it when the tracked work ends.
    /// </summary>
    public Task<bool> WaitTurnAsync(TimeSpan timeout)
    {
        return turn.WaitAsync(timeout);
    }

    public void ReleaseTurn()
    {
        turn.Release();
    }

    /// <summary>Tracks work started after <see cref="WaitTurnAsync"/>; the turn is released when the work ends.</summary>
    public void Track(Task<CallToolResult> scriptTask, string scriptDescription)
    {
        lock (gate)
        {
            task = scriptTask;
            description = scriptDescription;
            startedUtc = DateTime.UtcNow;
            detached = false;
        }

        scriptTask.ContinueWith(_ => turn.Release(), TaskScheduler.Default);
    }

    /// <summary>Marks the tracked work as returned "still running": its result now waits for script_result or the next call.</summary>
    public void Detach(Task<CallToolResult> runningTask)
    {
        lock (gate)
        {
            if (ReferenceEquals(task, runningTask))
            {
                detached = true;
            }
        }
    }

    /// <summary>A finished result that its own call no longer waits for, or null.</summary>
    public Task<CallToolResult>? Unreported()
    {
        lock (gate)
        {
            return task is { IsCompleted: true } && detached ? task : null;
        }
    }

    /// <summary>The tracked script's task, or null when there is no unreported script.</summary>
    public Task<CallToolResult>? Current()
    {
        lock (gate)
        {
            return task;
        }
    }

    /// <summary>Forgets the script once its result was returned to the agent.</summary>
    public void Clear(Task<CallToolResult> reportedTask)
    {
        lock (gate)
        {
            if (ReferenceEquals(task, reportedTask))
            {
                task = null;
            }
        }
    }
}
