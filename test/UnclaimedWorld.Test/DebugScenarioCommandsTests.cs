using System.Reflection;
using System.Xml.Serialization;
using Microsoft.Xna.Framework;
using UWGame;
using UWGame.Control.Commands;
using UWGame.SimSide;
using UWGame.SimSide.Commands;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Scenarios;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class DebugScenarioCommandsTests
{
    private static CreateStockpile NewStockpile() =>
        (CreateStockpile)typeof(PlaceGameEntities).GetMethod("CreateStockpile", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { (EntityGroupID)42, new Point(5, 85) })!;

    [TestMethod]
    public void CommandsQueuedByAScenarioComeOutAtTheirTimes()
    {
        Sim previous = The.Sim;
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var original = scenarios[PlaceGameEntities.DebugScenarios.VehicleTest];
        var queueCommand = typeof(PlaceGameEntities).GetMethod("QueueDebugScenarioCommand", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(double), typeof(Command) }, null)!;
        try
        {
            The.Sim = new Sim
            {
                startGameMode = Sim.StartGameMode.DebugNewGame,
                StartGameParams = new StartGameParams
                {
                    StartDebugScenarioParams = new StartDebugScenarioParams { ScenarioKey = PlaceGameEntities.DebugScenarios.VehicleTest }
                }
            };
            scenarios[PlaceGameEntities.DebugScenarios.VehicleTest] = Tuple.Create(original.Item1,
                new PlaceGameEntities.LoadDebugScenario(() =>
                {
                    queueCommand.Invoke(null, new object[] { 0d, NewStockpile() });
                    queueCommand.Invoke(null, new object[] { 10d, new Kill((EntityID)12345) });
                }));
            PlaceGameEntities.BeginRun(PlaceGameEntities.DebugScenarios.VehicleTest);
            var queue = (DebugScenarioCommandQueue)typeof(Sim).GetField("DebugScenarioCommands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(The.Sim)!;

            Assert.IsTrue(queue.TryDequeue(TimeSpan.Zero, out var first));
            Assert.AreEqual(42L, ((CreateStockpile)first).EntityGroupID);
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(10) - TimeSpan.FromTicks(1), out _));
            Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(10), out var second));
            Assert.AreEqual(12345L, ((Kill)second).EntityID);
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(10), out _));
        }
        finally
        {
            scenarios[PlaceGameEntities.DebugScenarios.VehicleTest] = original;
            The.Sim = previous;
        }
    }

    [TestMethod]
    public void StockpileCommandCoversThreeByThreeTiles()
    {
        var command = NewStockpile();

        Assert.AreEqual(42L, command.EntityGroupID);
        Assert.AreEqual(Stockpile.TypesOfStockpiles.Normal, command.TypeOfStockpile);
        Assert.IsFalse(command.GiveClientFeedback);
        Assert.AreEqual(new Point(5, 85), command.ZoneCommand.StartDragTilePosition);
        CollectionAssert.AreEquivalent(
            new[] { new TilePos(5, 85), new TilePos(5, 86), new TilePos(5, 87),
                    new TilePos(6, 85), new TilePos(6, 86), new TilePos(6, 87),
                    new TilePos(7, 85), new TilePos(7, 86), new TilePos(7, 87) },
            command.ZoneCommand.CoveredArea);
        Assert.IsNull(command.MayStockpileCategory);
        Assert.IsNull(command.MayStockpileItem);
    }

    [TestMethod]
    public void KillAndStockpileCommandsRoundTripThroughReplayXml()
    {
        var stockpile = NewStockpile();
        stockpile.frameCalled = 1;
        var kill = new Kill((EntityID)12345) { frameCalled = 20 };
        var breakPart = new BreakAircraftPart((EntityID)12346, "item:skimmerMotor") { frameCalled = 30 };
        var serializer = new XmlSerializer(typeof(List<Command>));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, new List<Command> { stockpile, kill, breakPart });
        using var reader = new StringReader(buffer.ToString());
        var restored = (List<Command>)serializer.Deserialize(reader)!;

        Assert.HasCount(3, restored);
        var loadedStockpile = (CreateStockpile)restored[0];
        Assert.AreEqual(1, loadedStockpile.frameCalled);
        Assert.AreEqual(42L, loadedStockpile.EntityGroupID);
        CollectionAssert.AreEqual(stockpile.ZoneCommand.CoveredArea, loadedStockpile.ZoneCommand.CoveredArea);
        var loadedKill = (Kill)restored[1];
        Assert.IsInstanceOfType<DebugScenarioCommand>(loadedKill);
        Assert.AreEqual(20, loadedKill.frameCalled);
        Assert.AreEqual(12345L, loadedKill.EntityID);
        var loadedBreak = (BreakAircraftPart)restored[2];
        Assert.AreEqual(30, loadedBreak.frameCalled);
        Assert.AreEqual(12346L, loadedBreak.AircraftID);
        Assert.AreEqual("item:skimmerMotor", loadedBreak.PartKey);
    }

    [TestMethod]
    public void KillRejectsNonDebugGamesAndMissingTargets()
    {
        Sim previous = The.Sim;
        try
        {
            var kill = new Kill(EntityID.Invalid);
            var breakPart = new BreakAircraftPart(EntityID.Invalid, "item:skimmerMotor");
            The.Sim = null!;
            Assert.ThrowsExactly<InvalidOperationException>(() => kill.Execute(false));
            Assert.ThrowsExactly<InvalidOperationException>(() => breakPart.Execute(false));
            foreach (var mode in new[] { Sim.StartGameMode.Edit, Sim.StartGameMode.ScenarioNewGame,
                Sim.StartGameMode.ScenarioLoadSaved, Sim.StartGameMode.DebugLoadSaved })
            {
                The.Sim = new Sim { startGameMode = mode, StartGameParams = new StartGameParams
                {
                    StartDebugScenarioParams = new StartDebugScenarioParams { ScenarioKey = PlaceGameEntities.DebugScenarios.VehicleTest }
                } };
                var error = Assert.ThrowsExactly<InvalidOperationException>(() => kill.Execute(false));
                StringAssert.Contains(error.Message, "only execute in a debug scenario");
            }
            The.Sim = new Sim { startGameMode = Sim.StartGameMode.DebugNewGame };
            Assert.ThrowsExactly<InvalidOperationException>(() => kill.Execute(false));
            The.Sim.StartGameParams = new StartGameParams
            {
                StartDebugScenarioParams = new StartDebugScenarioParams { ScenarioKey = PlaceGameEntities.DebugScenarios.VehicleTest }
            };
            var missing = Assert.ThrowsExactly<InvalidOperationException>(() => kill.Execute(false));
            StringAssert.Contains(missing.Message, "not a living entity");
            var missingAircraft = Assert.ThrowsExactly<InvalidOperationException>(() => breakPart.Execute(false));
            StringAssert.Contains(missingAircraft.Message, "not airborne with parts");
        }
        finally
        {
            The.Sim = previous;
        }
    }
}
