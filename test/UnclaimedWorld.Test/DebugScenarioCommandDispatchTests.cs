using System.Reflection;
using System.Runtime.CompilerServices;
using UWGame;
using UWGame.ClientSide.Screens;
using UWGame.Control;
using UWGame.Control.Commands;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.Scenarios;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class DebugScenarioCommandDispatchTests
{
    private sealed class TestCommand : Command
    {
        public int Executions;
        public bool Feedback;

        public override void Execute(bool giveClientFeedback = true)
        {
            Executions++;
            Feedback = giveClientFeedback;
        }
    }

    private static readonly MethodInfo QueueDebugScenarioCommand = typeof(PlaceGameEntities).GetMethod("QueueDebugScenarioCommand",
        BindingFlags.Static | BindingFlags.NonPublic, null, new[] { typeof(double), typeof(Command) }, null)!;

    private static Sim DebugSim() => new Sim
    {
        startGameMode = Sim.StartGameMode.DebugNewGame,
        StartGameParams = new StartGameParams
        {
            StartDebugScenarioParams = new StartDebugScenarioParams { ScenarioKey = PlaceGameEntities.DebugScenarios.EmptyMap }
        }
    };

    private static Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>> Scenarios() =>
        (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    [TestMethod]
    public void ControllerDispatchesAfterLoadingAndDoesNotDuplicateRecordedReplayCommands()
    {
        var previousSim = The.Sim;
        var previousLoadScreen = The.LoadScreen;
        var scenarios = Scenarios();
        var originalScenario = scenarios[PlaceGameEntities.DebugScenarios.EmptyMap];
        var controller = TestObjects.BlankController();
        GC.SuppressFinalize(controller);
        var replayer = new Replayer(null!, controller, null!);
        typeof(Controller).GetField("replayer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, replayer);
        typeof(Controller).GetField("recorder", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, new Recorder(controller));
        typeof(Controller).GetField("CommandInvoker", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, new CommandInvoker());
        MethodInfo dispatch = typeof(Controller).GetMethod("DispatchDebugScenarioCommands", BindingFlags.Instance | BindingFlags.NonPublic)!;
        try
        {
            The.Sim = DebugSim();
            The.LoadScreen = (LoadingScreen)RuntimeHelpers.GetUninitializedObject(typeof(LoadingScreen));
            var command = new TestCommand();
            var later = new TestCommand();
            scenarios[PlaceGameEntities.DebugScenarios.EmptyMap] = Tuple.Create(originalScenario.Item1,
                new PlaceGameEntities.LoadDebugScenario(() =>
                {
                    QueueDebugScenarioCommand.Invoke(null, new object[] { 2.0, command });
                    QueueDebugScenarioCommand.Invoke(null, new object[] { 3.0, later });
                }));
            PlaceGameEntities.BeginRun(PlaceGameEntities.DebugScenarios.EmptyMap);

            typeof(Sim).GetProperty("TotalUnPausedGameTime")!.SetValue(The.Sim, TimeSpan.FromSeconds(2));
            dispatch.Invoke(controller, null);
            Assert.AreEqual(0, command.Executions, "commands must wait until loading finishes");

            The.LoadScreen.IsLoadFinished = true;
            The.Sim.startGameMode = Sim.StartGameMode.ScenarioNewGame;
            dispatch.Invoke(controller, null);
            Assert.AreEqual(0, command.Executions, "normal games cannot dispatch queued test commands");
            The.Sim.startGameMode = Sim.StartGameMode.DebugNewGame;
            replayer.IsPlaying = true;
            replayer.Mode = Replayer.ReplayingMode.CommandMode;
            dispatch.Invoke(controller, null);
            replayer.Mode = Replayer.ReplayingMode.HybridMode;
            dispatch.Invoke(controller, null);
            Assert.AreEqual(0, command.Executions, "recorded commands are responsible for command and hybrid playback");

            replayer.Mode = Replayer.ReplayingMode.InterfaceMode;
            dispatch.Invoke(controller, null);
            dispatch.Invoke(controller, null);
            Assert.AreEqual(1, command.Executions);
            Assert.IsTrue(command.Feedback, "scenario commands use the ordinary controller execution path");

            replayer.IsPlaying = false;
            dispatch.Invoke(controller, null);
            Assert.AreEqual(0, later.Executions);
            typeof(Sim).GetProperty("TotalUnPausedGameTime")!.SetValue(The.Sim, TimeSpan.FromSeconds(3));
            dispatch.Invoke(controller, null);
            Assert.AreEqual(1, later.Executions);
        }
        finally
        {
            scenarios[PlaceGameEntities.DebugScenarios.EmptyMap] = originalScenario;
            The.Sim = previousSim;
            The.LoadScreen = previousLoadScreen;
        }
    }

    [TestMethod]
    public void OnlyTheSelectedDebugScenarioCanQueueDuringSetup()
    {
        var previousSim = The.Sim;
        var scenarios = Scenarios();
        var originalScenario = scenarios[PlaceGameEntities.DebugScenarios.EmptyMap];
        var command = new TestCommand();
        try
        {
            foreach (var mode in new[] { Sim.StartGameMode.ScenarioNewGame, Sim.StartGameMode.Edit, Sim.StartGameMode.DebugLoadSaved })
            {
                The.Sim = DebugSim();
                The.Sim.startGameMode = mode;
                var rejected = Assert.ThrowsExactly<TargetInvocationException>(() => QueueDebugScenarioCommand.Invoke(null, new object[] { 0.0, command }));
                Assert.IsInstanceOfType<InvalidOperationException>(rejected.InnerException);
                Assert.ThrowsExactly<InvalidOperationException>(() => PlaceGameEntities.BeginRun(PlaceGameEntities.DebugScenarios.EmptyMap));
            }

            The.Sim = DebugSim();
            Assert.ThrowsExactly<InvalidOperationException>(() => PlaceGameEntities.BeginRun(PlaceGameEntities.DebugScenarios.BushDragon));
            var outsideSetup = Assert.ThrowsExactly<TargetInvocationException>(() => QueueDebugScenarioCommand.Invoke(null, new object[] { 0.0, command }));
            Assert.IsInstanceOfType<InvalidOperationException>(outsideSetup.InnerException);

            bool queued = false;
            scenarios[PlaceGameEntities.DebugScenarios.EmptyMap] = Tuple.Create(originalScenario.Item1,
                new PlaceGameEntities.LoadDebugScenario(() =>
                {
                    var invalid = Assert.ThrowsExactly<TargetInvocationException>(() => QueueDebugScenarioCommand.Invoke(null, new object[] { -1.0, command }));
                    Assert.IsInstanceOfType<ArgumentOutOfRangeException>(invalid.InnerException);
                    QueueDebugScenarioCommand.Invoke(null, new object[] { 0.0, command });
                    queued = true;
                }));
            PlaceGameEntities.BeginRun(PlaceGameEntities.DebugScenarios.EmptyMap);
            Assert.IsTrue(queued);
            var afterSetup = Assert.ThrowsExactly<TargetInvocationException>(() => QueueDebugScenarioCommand.Invoke(null, new object[] { 0.0, command }));
            Assert.IsInstanceOfType<InvalidOperationException>(afterSetup.InnerException);
            Assert.IsNull(typeof(Sim).GetField("DebugScenarioCommands", BindingFlags.Instance | BindingFlags.Public));
        }
        finally
        {
            scenarios[PlaceGameEntities.DebugScenarios.EmptyMap] = originalScenario;
            The.Sim = previousSim;
        }
    }
}
