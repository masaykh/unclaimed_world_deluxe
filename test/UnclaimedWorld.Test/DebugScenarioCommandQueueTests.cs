using UWGame.Control.Commands;

namespace UnclaimedWorld.Test;

[TestClass]
public sealed class DebugScenarioCommandQueueTests
{
    private sealed class TestCommand : Command
    {
        public override void Execute(bool giveClientFeedback = true) { }
    }

    [TestMethod]
    public void CommandsAreDueAtTheirTimeAndOnlyDequeuedOnce()
    {
        var queue = new DebugScenarioCommandQueue();
        var first = new TestCommand();
        var second = new TestCommand();
        var third = new TestCommand();
        queue.Enqueue(TimeSpan.FromSeconds(10), third);
        queue.Enqueue(TimeSpan.FromSeconds(5), first);
        queue.Enqueue(TimeSpan.FromSeconds(5), second);

        Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1), out _));
        Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(5), out var due));
        Assert.AreSame(first, due);
        Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(5), out due));
        Assert.AreSame(second, due);
        Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(5), out _));
        Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(12), out due));
        Assert.AreSame(third, due);
        Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(12), out _));
    }

    [TestMethod]
    public void ZeroTimeIsDueAtStartAndQueuesAreIndependent()
    {
        var queue = new DebugScenarioCommandQueue();
        var otherRun = new DebugScenarioCommandQueue();
        var command = new TestCommand();
        queue.Enqueue(TimeSpan.Zero, command);

        Assert.IsFalse(otherRun.TryDequeue(TimeSpan.Zero, out _));
        Assert.IsTrue(queue.TryDequeue(TimeSpan.Zero, out var due));
        Assert.AreSame(command, due);
        Assert.IsFalse(queue.TryDequeue(TimeSpan.Zero, out _));
    }

    [TestMethod]
    public void InvalidCommandsAndTimesAreRejected()
    {
        var queue = new DebugScenarioCommandQueue();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => queue.Enqueue(TimeSpan.FromTicks(-1), new TestCommand()));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Enqueue(TimeSpan.Zero, null!));
        Assert.IsFalse(queue.TryDequeue(TimeSpan.Zero, out _));
    }
}
