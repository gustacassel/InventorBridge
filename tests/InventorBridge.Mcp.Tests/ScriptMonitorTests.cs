using InventorBridge.Mcp.Scripting;
using ModelContextProtocol.Protocol;
using Xunit;

namespace InventorBridge.Mcp.Tests;

/// <summary>
/// Calls the agent sends together wait their turn for Inventor, and a result goes to the next call only when its
/// own call has returned "still running".
/// </summary>
public sealed class ScriptMonitorTests
{
    [Fact]
    public async Task ASecondCallWaitsForTheFirstInsteadOfAnsweringBusy()
    {
        var monitor = new ScriptMonitor();
        var work = new TaskCompletionSource<CallToolResult>();

        Assert.True(await monitor.WaitTurnAsync(TimeSpan.Zero));
        monitor.Track(work.Task, "first");

        var second = monitor.WaitTurnAsync(TimeSpan.FromSeconds(5));
        Assert.False(second.IsCompleted);

        work.SetResult(new CallToolResult());
        Assert.True(await second);
        monitor.ReleaseTurn();
    }

    [Fact]
    public async Task ACallGivesUpAfterItsWait()
    {
        var monitor = new ScriptMonitor();
        Assert.True(await monitor.WaitTurnAsync(TimeSpan.Zero));
        monitor.Track(new TaskCompletionSource<CallToolResult>().Task, "never ends");

        Assert.False(await monitor.WaitTurnAsync(TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public async Task OnlyADetachedResultIsHandedToTheNextCall()
    {
        var monitor = new ScriptMonitor();
        var work = new TaskCompletionSource<CallToolResult>();
        Assert.True(await monitor.WaitTurnAsync(TimeSpan.Zero));
        monitor.Track(work.Task, "script");
        work.SetResult(new CallToolResult());

        Assert.Null(monitor.Unreported());

        monitor.Detach(work.Task);
        Assert.Same(work.Task, monitor.Unreported());
    }
}
