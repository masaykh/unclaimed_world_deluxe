using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.AI;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Allegiances;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Systems.Triggers;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

/// <summary>
/// A pilot offers the ride from the moment he has reserved the aircraft, not from when he is seated
/// (issue #49). His drivenVehicle trigger names the aircraft; a rider who arrives first waits beside
/// it, and walks if the pilot gives it up.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class EarlyPickupTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private Entity pilot = null!, rider = null!, aircraft = null!;
    private VehicleContainer vehicle = null!;
    private SharedKnowledge knowledge = null!;
    private Sim? oldSim;

    private static T Blank<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static Entity NewEntity(long id)
    {
        var entity = Blank<Entity>();
        entity.Components = new();
        typeof(Entity).GetField("id", AnyInstance)!.SetValue(entity, (EntityID)id);
        typeof(Entity).GetField("attachedTriggers", AnyInstance)!.SetValue(entity, new List<Trigger>());
        LookUp<Entity, EntityID>.Add(entity.EntityID, entity);
        return entity;
    }

    [TestInitialize]
    public void Setup()
    {
        Entity.CreateLookupCollection();
        LookUpGoals.Create();
        oldSim = The.Sim;
        The.Sim = Blank<Sim>();
        typeof(Sim).GetField("gameplayRandomGenerator", AnyInstance)!.SetValue(The.Sim, new RandomGenerator(1, RandomGenerator.GeneratorType.Sim));

        pilot = NewEntity(9801);
        rider = NewEntity(9802);
        aircraft = NewEntity(9803);
        knowledge = new SharedKnowledge { EntityLocks = new() };
        var allegiance = new Allegiance { SharedKnowledge = knowledge };
        foreach (Entity person in new[] { pilot, rider })
        {
            var intelligence = Blank<Intelligence>();
            intelligence.Allegiance = allegiance;
            person.Components[typeof(Intelligence)] = intelligence;
        }

        vehicle = Blank<VehicleContainer>();
        vehicle.Parent = aircraft;
        vehicle.Passengers = new List<Entity>();
        aircraft.Contains = vehicle;
    }

    [TestCleanup]
    public void Cleanup()
    {
        pilot.RemoveIDEntry();
        rider.RemoveIDEntry();
        aircraft.RemoveIDEntry();
        The.Sim = oldSim!;
    }

    private void Reserve()
    {
        knowledge.SetInUseBy(aircraft.EntityID, pilot.EntityID);
        var trigger = Blank<Trigger>();
        trigger.TriggerType = new TriggerType { IsDrivenVehicle = true };
        trigger.messageInfo = Tuple.Create(aircraft.EntityID, pilot.EntityID);
        ((List<Trigger>)typeof(Entity).GetField("attachedTriggers", AnyInstance)!.GetValue(pilot)!).Add(trigger);
    }

    [TestMethod]
    public void AReservedAircraftIsFoundOnlyWhileThePilotHoldsIt()
    {
        Assert.IsTrue(pilot.GetDrivenOrAcquiredVehicle(out Entity none));
        Assert.IsNull(none);

        Reserve();
        Assert.IsTrue(pilot.GetDrivenOrAcquiredVehicle(out Entity acquired));
        Assert.AreSame(aircraft, acquired);
        Assert.IsTrue(pilot.GetDrivenVehicle(out Entity driven));
        Assert.IsNull(driven, "he is not driving it yet");

        knowledge.SetInUseBy(aircraft.EntityID, rider.EntityID);
        pilot.GetDrivenOrAcquiredVehicle(out acquired);
        Assert.IsNull(acquired, "someone else has it now");
    }

    private (Status Status, List<string> Queued) RiderReachesTheAircraft()
    {
        var follow = Blank<GoalFollowPath>();
        follow.Subgoals = new Queue<Goal>();
        typeof(Goal).GetMethod("Init", AnyInstance)!.Invoke(follow, new object[] { rider });
        Type type = typeof(Goal).Assembly.GetType("UWGame.SimSide.AI.Goals.GoalEnterVehicleAsPassenger")!;
        var board = (Goal)Activator.CreateInstance(type)!;
        typeof(Goal).GetMethod("Init", AnyInstance)!.Invoke(board, new object[] { rider });
        type.GetField("vehicle", AnyInstance)!.SetValue(board, aircraft);
        type.GetField("vehicleComponent", AnyInstance)!.SetValue(board, vehicle);
        type.GetField("parentGoal", AnyInstance)!.SetValue(board, follow);
        aircraft.Contains = vehicle;
        type.GetMethod("Activate", AnyInstance)!.Invoke(board, null);
        return (board.Status, follow.Subgoals.Select(goal => goal.GetType().Name).ToList());
    }

    [TestMethod]
    public void ARiderWhoIsThereFirstWaitsForThePilot()
    {
        Reserve();
        var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, aircraft);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(null, 0, Vector3.Zero, rider));
        activity.AddMember(rider);
        Assert.IsNull(vehicle.DrivenBy);
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(rider));
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        knowledge.ClearInUseBy(aircraft.EntityID, pilot.EntityID);
        var (status, queued) = RiderReachesTheAircraft();
        Assert.AreEqual(Status.Completed, status);
        CollectionAssert.AreEqual(new[] { "GoalWaitForRide", "GoalEnterVehicleAsPassenger" }, queued);
        Assert.IsEmpty(vehicle.Passengers);
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(rider));
        (status, queued) = RiderReachesTheAircraft();
        Assert.AreEqual(Status.Failed, status);
        Assert.IsEmpty(queued);
    }

    [TestMethod]
    public void ARiderWhosePilotGaveUpDoesNotWait()
    {
        Reserve();
        var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, aircraft);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(null, 0, Vector3.Zero, rider));
        activity.AddMember(rider);
        PassengerPickupTestHelpers.Call(activity, "CancelPendingPickups");
        var (status, queued) = RiderReachesTheAircraft();
        Assert.AreEqual(Status.Failed, status);
        Assert.IsEmpty(queued);
    }

    [TestMethod]
    public void ARiderDoesNotBoardAnAircraftHeCannotSee()
    {
        Reserve();
        var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, aircraft);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(null, 0, Vector3.Zero, rider));
        activity.AddMember(rider);
        vehicle.DrivenBy = pilot;
        knowledge.MemoryFacts[aircraft.EntityID] = new MemoryFact();

        var (status, queued) = RiderReachesTheAircraft();
        Assert.AreEqual(Status.Completed, status);
        CollectionAssert.AreEqual(new[] { "GoalWaitForRide", "GoalEnterVehicleAsPassenger" }, queued);

        // A remembered aircraft keeps the arrangement alive.
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(rider));
    }

    [TestMethod]
    public void CancellingForgetsOnlyAircraftRidersWhoAreNotAboard()
    {
        var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, aircraft);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        var aboard = new Passenger(null, 0, Vector3.Zero, pilot);
        vehicle.Passengers.Add(pilot);
        itinerary.AddRange(new[] { aboard, new Passenger(null, 0, Vector3.Zero, rider) });
        activity.AddMember(rider);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        PassengerPickupTestHelpers.Call(activity, "CancelPendingPickups");
        CollectionAssert.AreEqual(new[] { aboard }, itinerary);
        Assert.IsFalse(activity.Members.Contains(rider));
        Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
    }

    [TestMethod]
    public void TheTriggerReservationAndVehicleSnapshotSurviveASave()
    {
        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        writer.DoObject(Tuple.Create(aircraft.EntityID, pilot.EntityID), verifyField: false);
        vehicle.DoVersion(writer);
        vehicle.DoSnapshot(writer);

        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        Assert.AreEqual(Tuple.Create(aircraft.EntityID, pilot.EntityID), reader.DoObject(null, verifyField: false), "Trigger.messageInfo");
        var loaded = Blank<VehicleContainer>();
        loaded.DoVersion(reader);
        loaded.DoSnapshot(reader);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void ObsoleteOptionalSnapshotAcceptsNullAndRejectsPayload()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write("null");
        writer.Write("OldActivity");
        writer.Flush();
        stream.Position = 0;
        using var binaryReader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, binaryReader);
        var reject = typeof(Snapshotter).GetMethod("RejectObsoleteSnapshot", AnyInstance)!;
        reject.Invoke(reader, new object[] { "unsupported pickup" });
        var error = Assert.ThrowsExactly<TargetInvocationException>(() => reject.Invoke(reader, new object[] { "unsupported pickup" }));
        Assert.IsInstanceOfType<InvalidOperationException>(error.InnerException);
        Assert.AreEqual("unsupported pickup", error.InnerException!.Message);
    }
}
