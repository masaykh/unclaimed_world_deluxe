using System.Reflection;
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
public sealed class AircraftPassengerScenarioTests
{
    [TestMethod]
    public void ScenarioIsRegisteredOnItsMap()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var registered = scenarios[PlaceGameEntities.DebugScenarios.AircraftPassengerTest];
        Assert.AreEqual("9 Milestone Build", registered.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftPassengerTest), registered.Item2.Method.Name);
    }

    [TestMethod]
    public void SharedPickupScenarioIsRegisteredOnItsMap()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var registered = scenarios[PlaceGameEntities.DebugScenarios.AircraftSharedPickupTest];
        Assert.AreEqual("9 Milestone Build", registered.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftSharedPickupTest), registered.Item2.Method.Name);
    }

    [TestMethod]
    public void FogPickupScenarioIsRegisteredOnItsMap()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var registered = scenarios[PlaceGameEntities.DebugScenarios.AircraftFogPickupTest];
        Assert.AreEqual("9 Milestone Build", registered.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftFogPickupTest), registered.Item2.Method.Name);
    }

    [TestMethod]
    public void SharedPickupOrdersAreStaggeredAndHeadToNearbyDestinations()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var key = PlaceGameEntities.DebugScenarios.AircraftSharedPickupTest;
        var original = scenarios[key];
        Sim previous = The.Sim;
        try
        {
            The.Sim = new Sim
            {
                startGameMode = Sim.StartGameMode.DebugNewGame,
                StartGameParams = new StartGameParams
                {
                    StartDebugScenarioParams = new StartDebugScenarioParams { ScenarioKey = key }
                }
            };
            var queueOrders = typeof(PlaceGameEntities).GetMethod("QueueSharedPickupOrders", BindingFlags.NonPublic | BindingFlags.Static)!;
            scenarios[key] = Tuple.Create(original.Item1, new PlaceGameEntities.LoadDebugScenario(
                () => queueOrders.Invoke(null, new object[] { (EntityGroupID)42, 256 })));
            PlaceGameEntities.BeginRun(key);
            var queue = (DebugScenarioCommandQueue)typeof(Sim).GetField("DebugScenarioCommands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(The.Sim)!;

            Assert.IsTrue(queue.TryDequeue(TimeSpan.Zero, out var first));
            AssertScout(first, new Point(5, 85));
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(4) - TimeSpan.FromTicks(1), out _));
            Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(4), out var second));
            AssertScout(second, new Point(10, 77));
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1), out _));
            Assert.IsTrue(queue.TryDequeue(TimeSpan.FromSeconds(5), out var third));
            AssertScout(third, new Point(8, 79));
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(5), out _));
        }
        finally
        {
            scenarios[key] = original;
            The.Sim = previous;
        }
    }

    private static void AssertScout(Command command, Point destination)
    {
        var scout = (Scout)command;
        Assert.AreEqual(42L, scout.EntityGroupID);
        Assert.AreEqual(destination, scout.ZoneCommand.StartDragTilePosition);
        CollectionAssert.AreEqual(new[] { new TilePos(destination.X, destination.Y) }, scout.ZoneCommand.CoveredArea);
    }

    [TestMethod]
    public void PartFailureScenarioIsRegisteredOnItsMap()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var registered = scenarios[PlaceGameEntities.DebugScenarios.AircraftPartFailureDuringLandingTest];
        Assert.AreEqual("9 Milestone Build", registered.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftPartFailureDuringLandingTest), registered.Item2.Method.Name);
    }
}
