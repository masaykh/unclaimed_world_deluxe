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
    public void DependentFactoryRunsAfterEarlierCommand()
    {
        var queue = new DebugScenarioCommandQueue();
        var first = new TestCommand();
        long assigned = 0;
        bool constructed = false;
        queue.Enqueue(TimeSpan.FromSeconds(1), first);
        queue.Enqueue(TimeSpan.FromSeconds(1), () =>
        {
            constructed = true;
            return new UWGame.SimSide.Commands.CreateMission { MissionTemplate = assigned };
        });

        Assert.IsFalse(queue.TryDequeue(TimeSpan.Zero, out _));
        Assert.IsFalse(constructed);
        Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(1), out var firstCommand));
        Assert.AreSame(first, firstCommand);
        assigned = 42;
        Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(1), out var secondCommand));
        Assert.IsTrue(constructed);
        Assert.AreEqual(42L, ((UWGame.SimSide.Commands.CreateMission)secondCommand).MissionTemplate);
        Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(1), out _));
    }

    [TestMethod]
    public void InvalidCommandsAndTimesAreRejected()
    {
        var queue = new DebugScenarioCommandQueue();
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => queue.Enqueue(TimeSpan.FromTicks(-1), new TestCommand()));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => queue.Enqueue(TimeSpan.FromTicks(-1), () => new TestCommand()));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Enqueue(TimeSpan.Zero, (Command)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Enqueue(TimeSpan.Zero, (Func<Command>)null!));
        Assert.IsFalse(queue.TryDequeue(TimeSpan.Zero, out _));
    }

    [TestMethod]
    public void FactoryReturningNullIsRejected()
    {
        var queue = new DebugScenarioCommandQueue();
        queue.Enqueue(TimeSpan.Zero, () => null!);
        Assert.ThrowsExactly<InvalidOperationException>(() => queue.TryDequeue(TimeSpan.Zero, out _));
    }
}
