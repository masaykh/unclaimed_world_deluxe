using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame.SimSide;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Maps.Regions;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class AircraftPassengerRideTests
{
    private static readonly MethodInfo Evaluate = typeof(GoalTakeoff).Assembly.GetType("UWGame.SimSide.AI.Activities.AircraftPassengerPickupActivity")!
        .GetMethod("IsRideWorthwhile", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly Vector3 Start = new(32, 32, 0);
    private static readonly Vector3 Rendezvous = new(64, 32, 0);
    private static readonly Vector3 Entry = new(80, 32, 0);
    private static readonly Vector3 Landing = new(800, 32, 0);
    private static readonly Vector3 Destination = new(960, 32, 0);

    private sealed class DistanceMap : TerrainRegionMap
    {
        public Queue<(Result Result, float Distance)> Answers = null!;
        public List<(Point From, Point To)> Calls = null!;

        public override Result GetDistance(Entity entity, Point fromSubtile, Point toSubtile, ref float distance,
            bool sendMessageToEntity = true, MethodID? notifyWhenFinished = null, bool registerIfNotReady = true)
        {
            Assert.IsFalse(sendMessageToEntity);
            Assert.IsFalse(registerIfNotReady);
            Calls.Add((fromSubtile, toSubtile));
            var answer = Answers.Dequeue();
            distance = answer.Distance;
            return answer.Result;
        }
    }

    private static DistanceMap Map(params (RegionMap.Result Result, float Distance)[] answers)
    {
        var map = (DistanceMap)RuntimeHelpers.GetUninitializedObject(typeof(DistanceMap));
        map.Answers = new Queue<(RegionMap.Result, float)>(answers);
        map.Calls = new List<(Point, Point)>();
        return map;
    }

    private static bool Worthwhile(DistanceMap map, double flightSeconds = 10, double? pilotSeconds = null)
    {
        var passenger = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        return (bool)Evaluate.Invoke(null, new object[] { map, passenger, Start, Rendezvous, Entry, Landing, Destination, 0.1, flightSeconds, pilotSeconds })!;
    }

    [TestMethod]
    public void NearbyDestinationIsAcceptedWhenTravelTimeIsSaved()
    {
        var map = Map((RegionMap.Result.OK, 1000), (RegionMap.Result.OK, 32),
            (RegionMap.Result.OK, 16), (RegionMap.Result.OK, 160));
        Assert.IsTrue(Worthwhile(map));
        CollectionAssert.AreEqual(new[]
        {
            (MapManager.WorldPosToSubtile(Start), MapManager.WorldPosToSubtile(Destination)),
            (MapManager.WorldPosToSubtile(Start), MapManager.WorldPosToSubtile(Rendezvous)),
            (MapManager.WorldPosToSubtile(Rendezvous), MapManager.WorldPosToSubtile(Entry)),
            (MapManager.WorldPosToSubtile(Landing), MapManager.WorldPosToSubtile(Destination))
        }, map.Calls);
    }

    [TestMethod]
    public void RideMustSaveMoreThanFiveSecondsIncludingTheWalkingLegs()
    {
        Assert.IsFalse(Worthwhile(Map((RegionMap.Result.OK, 100), (RegionMap.Result.OK, 60),
            (RegionMap.Result.OK, 20), (RegionMap.Result.OK, 30)), flightSeconds: 0));
        Assert.IsFalse(Worthwhile(Map((RegionMap.Result.OK, 1000), (RegionMap.Result.OK, 32),
            (RegionMap.Result.OK, 16), (RegionMap.Result.OK, 160)), flightSeconds: 75));
        Assert.IsFalse(Worthwhile(Map((RegionMap.Result.OK, 1000), (RegionMap.Result.OK, 32),
            (RegionMap.Result.OK, 16), (RegionMap.Result.OK, 160)), flightSeconds: 74.2));
        Assert.IsTrue(Worthwhile(Map((RegionMap.Result.OK, 1000), (RegionMap.Result.OK, 32),
            (RegionMap.Result.OK, 16), (RegionMap.Result.OK, 160)), flightSeconds: 74.1));
    }

    [TestMethod]
    public void BeforeThePilotIsSeatedTheRideCountsTheWaitForHim()
    {
        // Direct walk 100 s; 4.8 s to the seat, 16 s onward, 10 s in the air, 5 s margin.
        static DistanceMap Legs() => Map((RegionMap.Result.OK, 1000), (RegionMap.Result.OK, 32),
            (RegionMap.Result.OK, 16), (RegionMap.Result.OK, 160));
        Assert.IsTrue(Worthwhile(Legs(), pilotSeconds: 4));
        Assert.IsTrue(Worthwhile(Legs(), pilotSeconds: 68.9));
        Assert.IsFalse(Worthwhile(Legs(), pilotSeconds: 69.1), "waiting for the pilot takes longer than walking");
    }

    [TestMethod]
    public void ARiderTooFarBehindThePilotIsRefused()
    {
        // 30 s to the seat; the seated pilot waits 12 s.
        static DistanceMap Legs() => Map((RegionMap.Result.OK, 2000), (RegionMap.Result.OK, 280),
            (RegionMap.Result.OK, 20), (RegionMap.Result.OK, 160));
        Assert.IsFalse(Worthwhile(Legs(), pilotSeconds: 17.9));
        Assert.IsTrue(Worthwhile(Legs(), pilotSeconds: 18.1));
    }

    [DataTestMethod]
    [DataRow(0, RegionMap.Result.NoAccess)]
    [DataRow(1, RegionMap.Result.NoAccess)]
    [DataRow(2, RegionMap.Result.NoAccess)]
    [DataRow(3, RegionMap.Result.NoAccess)]
    [DataRow(0, RegionMap.Result.Wait)]
    [DataRow(1, RegionMap.Result.Wait)]
    [DataRow(2, RegionMap.Result.Wait)]
    [DataRow(3, RegionMap.Result.Wait)]
    public void UnreachableOrNotReadyWalkingLegRejectsRequest(int leg, RegionMap.Result result)
    {
        var answers = new[] { (RegionMap.Result.OK, 1000f), (RegionMap.Result.OK, 32f),
            (RegionMap.Result.OK, 16f), (RegionMap.Result.OK, 160f) };
        answers[leg] = (result, 0);
        var map = Map(answers);
        Assert.IsFalse(Worthwhile(map));
        Assert.HasCount(leg + 1, map.Calls);
    }

    [TestMethod]
    public void LandingReleasesOnlyBoardedAircraftPassengersRegardlessOfDestination()
    {
        var goal = (GoalLand)RuntimeHelpers.GetUninitializedObject(typeof(GoalLand));
        var vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        var pilot = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        var rider = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        rider.Components = new();
        var absent = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        var aircraft = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        Entity.CreateLookupCollection();
        typeof(Entity).GetField("id", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(aircraft, (EntityID)8701);
        LookUp<Entity, EntityID>.Add(aircraft.EntityID, aircraft);
        aircraft.Contains = vehicle;
        vehicle.Parent = aircraft;
        vehicle.DrivenBy = pilot;
        var aircraftTrip = new Passenger(null, 0, Destination, rider);
        var absentTrip = new Passenger(null, 0, Destination, absent);
        vehicle.Passengers = new List<Entity> { rider };
        var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, aircraft);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        itinerary.AddRange(new[] { aircraftTrip, absentTrip });
        typeof(Goal).GetField("entity")!.SetValue(goal, pilot);
        goal.Aircraft = aircraft;
        typeof(GoalLand).GetField("vehicleComponent", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(goal, vehicle);
        var destinationField = typeof(GoalLand).GetField("passengerDestination", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var release = typeof(GoalLand).GetMethod("ReleaseAircraftPassengers", BindingFlags.NonPublic | BindingFlags.Instance)!;

        release.Invoke(goal, null);
        Assert.HasCount(2, itinerary);
        destinationField.SetValue(goal, new Point(10, 10));
        release.Invoke(goal, null);
        CollectionAssert.AreEqual(new[] { absentTrip }, itinerary);
        aircraft.RemoveIDEntry();
    }
}
