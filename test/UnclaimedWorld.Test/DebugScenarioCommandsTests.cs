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
    [TestMethod]
    public void VehicleCommandsQueueTheStockpileAtStartAndKillTheColonistAtTenSeconds()
    {
        Sim previous = The.Sim;
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var original = scenarios[PlaceGameEntities.DebugScenarios.VehicleTest];
        var setup = typeof(PlaceGameEntities).GetMethod("QueueVehicleTestCommands", BindingFlags.NonPublic | BindingFlags.Static)!;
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
                new PlaceGameEntities.LoadDebugScenario(() => setup.Invoke(null, new object[] { (EntityGroupID)42, (EntityID)12345, 256 })));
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
    public void VehicleStockpileCommandCoversThreeByThreeTilesAtOneThirdOfMapHeight()
    {
        var factory = typeof(PlaceGameEntities).GetMethod("CreateVehicleTestStockpile", BindingFlags.NonPublic | BindingFlags.Static)!;
        var command = (CreateStockpile)factory.Invoke(null, new object[] { (EntityGroupID)42, 256 })!;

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
        var factory = typeof(PlaceGameEntities).GetMethod("CreateVehicleTestStockpile", BindingFlags.NonPublic | BindingFlags.Static)!;
        var stockpile = (CreateStockpile)factory.Invoke(null, new object[] { (EntityGroupID)42, 256 })!;
        stockpile.frameCalled = 1;
        var kill = new Kill((EntityID)12345) { frameCalled = 20 };
        var serializer = new XmlSerializer(typeof(List<Command>));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, new List<Command> { stockpile, kill });
        using var reader = new StringReader(buffer.ToString());
        var restored = (List<Command>)serializer.Deserialize(reader)!;

        Assert.HasCount(2, restored);
        var loadedStockpile = (CreateStockpile)restored[0];
        Assert.AreEqual(1, loadedStockpile.frameCalled);
        Assert.AreEqual(42L, loadedStockpile.EntityGroupID);
        CollectionAssert.AreEqual(stockpile.ZoneCommand.CoveredArea, loadedStockpile.ZoneCommand.CoveredArea);
        var loadedKill = (Kill)restored[1];
        Assert.IsInstanceOfType<DebugScenarioCommand>(loadedKill);
        Assert.AreEqual(20, loadedKill.frameCalled);
        Assert.AreEqual(12345L, loadedKill.EntityID);
    }

    [TestMethod]
    public void KillRejectsNonDebugGamesAndMissingTargets()
    {
        Sim previous = The.Sim;
        try
        {
            var kill = new Kill(EntityID.Invalid);
            The.Sim = null!;
            Assert.ThrowsExactly<InvalidOperationException>(() => kill.Execute(false));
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
        }
        finally
        {
            The.Sim = previous;
        }
    }
}
