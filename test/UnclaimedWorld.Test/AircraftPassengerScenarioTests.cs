using System.Reflection;
using UWGame.SimSide;
using UWGame.SimSide.Scenarios;

namespace UnclaimedWorld.Test;

/// <summary>
/// The scenario is offered on its map. Its orders are queued inline, after it has placed its people,
/// so checking those needs a running game; the queue itself is in DebugScenarioCommandsTests.
/// </summary>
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
    public void PartFailureScenarioIsRegisteredOnItsMap()
    {
        var scenarios = (Dictionary<PlaceGameEntities.DebugScenarios, Tuple<StartDebugScenarioParams, PlaceGameEntities.LoadDebugScenario>>)
            typeof(PlaceGameEntities).GetField("loadScenarioFunctions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var registered = scenarios[PlaceGameEntities.DebugScenarios.AircraftPartFailureDuringLandingTest];
        Assert.AreEqual("9 Milestone Build", registered.Item1.MapKey);
        Assert.AreEqual(nameof(PlaceGameEntities.AircraftPartFailureDuringLandingTest), registered.Item2.Method.Name);
    }
}
