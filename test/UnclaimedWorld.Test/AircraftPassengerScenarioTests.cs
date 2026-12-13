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
    public void ScenarioQueuesDistantAndLocalTripsAfterPilotHeadStart()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var key = PlaceGameEntities.DebugScenarios.AircraftPassengerTest;
        var original = scenarios[key];
        Assert.AreEqual("9 Milestone Build", original.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftPassengerTest), original.Item2.Method.Name);

        var previousSim = The.Sim;
        var queueOrders = typeof(PlaceGameEntities).GetMethod("QueueAircraftPassengerTestCommands", BindingFlags.NonPublic | BindingFlags.Static)!;
        var destination = new Point(5, 42);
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
            scenarios[key] = Tuple.Create(original.Item1,
                new PlaceGameEntities.LoadDebugScenario(() => queueOrders.Invoke(null, new object[] { (EntityGroupID)42, destination })));
            PlaceGameEntities.BeginRun(key);
            var queue = (DebugScenarioCommandQueue)typeof(Sim).GetField("DebugScenarioCommands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(The.Sim)!;

            double[] times = { 0, 5, 6 };
            Point[] destinations = { new Point(5, 42), new Point(5, 43), new Point(8, 9) };
            for (int i = 0; i < times.Length; i++)
            {
                var time = TimeSpan.FromSeconds(times[i]);
                if (times[i] > 0)
                {
                    Assert.IsFalse(queue.TryDequeue(time - TimeSpan.FromTicks(1), out _));
                }
                Assert.IsTrue(queue.TryDequeue(time, out var command));
                var scout = (Scout)command;
                Assert.AreEqual(42L, scout.EntityGroupID);
                Assert.AreEqual(destinations[i], scout.ZoneCommand.StartDragTilePosition);
                CollectionAssert.AreEqual(new[] { new TilePos(destinations[i].X, destinations[i].Y) }, scout.ZoneCommand.CoveredArea);
                Assert.IsNull(scout.ZoneCommand.ZoneID);
            }
            Assert.IsFalse(queue.TryDequeue(TimeSpan.FromSeconds(6), out _));
        }
        finally
        {
            scenarios[key] = original;
            The.Sim = previousSim;
        }
    }
}
