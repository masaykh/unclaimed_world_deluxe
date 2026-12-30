using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame.SimSide;
using UWGame.SimSide.AI;
using UWGame.SimSide.AI.Activities;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class PassengerPickupActivityTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private Entity driver = null!, vehicleEntity = null!, boarded = null!, waiting = null!;
    private VehicleContainer vehicle = null!;
    private bool previousSnapshotting;

    private static Entity NewEntity(long id)
    {
        var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        entity.Components = new();
        typeof(Entity).GetField("id", Fields)!.SetValue(entity, (EntityID)id);
        LookUp<Entity, EntityID>.Add(entity.EntityID, entity);
        return entity;
    }

    [TestInitialize]
    public void Setup()
    {
        previousSnapshotting = Snapshotter.IsSnapshotting;
        Snapshotter.IsSnapshotting = true;
        Entity.CreateLookupCollection();
        PassengerPickupTestHelpers.ClearActivityLookup();
        driver = NewEntity(8801);
        vehicleEntity = NewEntity(8802);
        boarded = NewEntity(8803);
        waiting = NewEntity(8804);
        PassengerPickupTestHelpers.SetUpPassenger(boarded);
        PassengerPickupTestHelpers.SetUpPassenger(waiting);
        vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        vehicle.Parent = vehicleEntity;
        vehicle.Passengers = new();
        vehicle.Slots = new();
        vehicle.DrivenBy = driver;
        driver.DrivingVehicle = vehicleEntity.EntityID;
        vehicleEntity.Contains = vehicle;
    }

    [TestCleanup]
    public void Cleanup()
    {
        driver.RemoveIDEntry();
        vehicleEntity.RemoveIDEntry();
        boarded.RemoveIDEntry();
        waiting.RemoveIDEntry();
        PassengerPickupTestHelpers.ClearActivityLookup();
        Snapshotter.IsSnapshotting = previousSnapshotting;
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CancellationKeepsBoardedRiderAndLastRemovalEndsActivity(bool ground)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        itinerary.Add(new Passenger(ground ? 10 : null, 20, new Vector3(30, 40, 0), boarded));
        itinerary.Add(new Passenger(ground ? 11 : null, 21, new Vector3(50, 60, 0), waiting));
        activity.AddMember(boarded);
        activity.AddMember(waiting);
        vehicle.Passengers.Add(boarded);
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(boarded));
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(waiting));
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));

        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", boarded);
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(boarded));
        PassengerPickupTestHelpers.Call(activity, "CancelPendingPickups");

        Assert.HasCount(1, itinerary);
        Assert.AreSame(boarded, itinerary[0].Entity);
        Assert.IsFalse(activity.Members.Contains(waiting));
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(waiting));
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetPassengerActivity(boarded));
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetActivity(driver));
        Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        PassengerPickupTestHelpers.Call(activity, "RemovePassenger", boarded);
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(boarded));
        Assert.IsTrue(activity.HasEnded);
        Assert.IsNull(PassengerPickupTestHelpers.GetActivity(driver));
    }

    [TestMethod]
    public void GroundReservationRejectsDuplicatesAndRollsBackDeclinedPickup()
    {
        Activity activity = PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity);
        var trip = new Passenger(10, 20, new Vector3(30, 40, 0), waiting);
        Assert.IsTrue(PassengerPickupTestHelpers.ScheduleGround(activity, trip));
        Assert.IsFalse(PassengerPickupTestHelpers.ScheduleGround(activity, new Passenger(11, 21, Vector3.Zero, waiting)));
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        Assert.HasCount(1, PassengerPickupTestHelpers.Itinerary(activity));
        Assert.IsTrue(activity.Members.Contains(waiting));

        PassengerPickupTestHelpers.RejectGround(activity, trip);
        Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(waiting));
        Assert.IsTrue(activity.HasEnded);
        Assert.IsNull(PassengerPickupTestHelpers.GetActivity(driver));
    }

    [TestMethod]
    public void GroundWaypointsSelectPendingPickupAndBoardedDropoff()
    {
        Activity activity = PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity);
        var trip = new Passenger(10, 20, Vector3.Zero, waiting);
        Assert.IsTrue(PassengerPickupTestHelpers.ScheduleGround(activity, trip));
        var goal = (GoalFollowPath)RuntimeHelpers.GetUninitializedObject(typeof(GoalFollowPath));
        goal.entity = driver;
        var rendezvous = typeof(GoalFollowPath).GetMethod("IsAtRendezvous", Fields)!;
        var dropoff = typeof(GoalFollowPath).GetMethod("IsAtDropoff", Fields)!;
        object?[] rendezvousArgs = { vehicle, 10, null, 0 };
        Assert.IsTrue((bool)rendezvous.Invoke(goal, rendezvousArgs)!);
        Assert.AreSame(trip, rendezvousArgs[2]);
        Assert.AreEqual(1, rendezvousArgs[3]);
        Assert.IsFalse((bool)dropoff.Invoke(goal, new object?[] { vehicle, 20, null })!);

        vehicle.Passengers.Add(waiting);
        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", waiting);
        Assert.IsFalse((bool)rendezvous.Invoke(goal, new object?[] { vehicle, 10, null, 0 })!);
        object?[] dropoffArgs = { vehicle, 20, null };
        Assert.IsTrue((bool)dropoff.Invoke(goal, dropoffArgs)!);
        Assert.AreSame(trip, dropoffArgs[2]);
    }

    [TestMethod]
    public void ActivityCounterSurvivesWhenItsLastActivityHasEnded()
    {
        var activity = new Activity(new List<Activity>());
        ActivityID previousID = activity.ID;
        activity.Remove();
        var snapshotCounter = typeof(Activity).GetMethod("SnapshotIDCounter", BindingFlags.Static | BindingFlags.NonPublic)!;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var save = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", Fields)!.SetValue(save, writer);
        snapshotCounter.Invoke(null, new object[] { save });
        writer.Flush();
        PassengerPickupTestHelpers.ClearActivityLookup();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var load = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", Fields)!.SetValue(load, reader);
        snapshotCounter.Invoke(null, new object[] { load });

        var next = new Activity(new List<Activity>());
        Assert.IsTrue(next.ID > previousID);
        Assert.AreEqual(stream.Length, stream.Position);
        next.Remove();
    }

    [TestMethod]
    public void GroupActivitiesRoundTripAndUnregisterFromTheirOwner()
    {
        var owner = new List<Activity>();
        var first = new GroupMoveActivity(owner, Vector3.One);
        var second = new LeisureWalkActivity(owner, Vector3.Zero);
        ActivityID firstID = first.ID, secondID = second.ID;
        Assert.AreNotEqual(firstID, secondID);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var save = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", Fields)!.SetValue(save, writer);
        save.DoPolymorphicList(owner);
        writer.Flush();
        PassengerPickupTestHelpers.ClearActivityLookup();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var load = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", Fields)!.SetValue(load, reader);
        List<Activity> restored = load.DoPolymorphicList<Activity>(null!);
        foreach (Activity activity in restored)
        {
            typeof(Activity).GetMethod("RestoreOwner", Fields)!.Invoke(activity, new object[] { restored });
            activity.LoadPostProcess(load);
        }

        Assert.IsInstanceOfType<GroupMoveActivity>(restored[0]);
        Assert.IsInstanceOfType<LeisureWalkActivity>(restored[1]);
        Assert.AreSame(restored[0], LookUp<Activity, ActivityID>.FindByID(firstID));
        Assert.AreSame(restored[1], LookUp<Activity, ActivityID>.FindByID(secondID));
        restored[0].Remove();
        Assert.IsNull(LookUp<Activity, ActivityID>.FindByID(firstID));
        Assert.HasCount(1, restored);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ActivityAndItineraryRoundTripPolymorphically(bool ground)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var destination = new Vector3(123, 456, 0);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(ground ? 17 : null, 29, destination, waiting));
        activity.AddMember(waiting);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var save = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", Fields)!.SetValue(save, writer);
        save.DoISnapshot((ISnapshot)activity, typeof(ISnapshot), false);
        writer.Flush();
        ActivityID savedID = activity.ID;
        PassengerPickupTestHelpers.ClearActivityLookup();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var load = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", Fields)!.SetValue(load, reader);
        var restored = (Activity)load.DoISnapshot(null, typeof(ISnapshot), false);
        restored.LoadPostProcess(load);

        Assert.AreEqual(activity.GetType(), restored.GetType());
        Assert.AreEqual(savedID, restored.ID);
        Assert.AreSame(restored, LookUp<Activity, ActivityID>.FindByID(savedID));
        var next = new Activity(new List<Activity>());
        Assert.IsTrue(next.ID > restored.ID);
        next.Remove();
        CollectionAssert.AreEquivalent(new[] { driver, waiting }, restored.Members);
        var trip = PassengerPickupTestHelpers.Itinerary(restored).Single();
        Assert.AreSame(waiting, trip.Entity);
        Assert.AreEqual(destination, trip.Destination);
        Assert.AreEqual(ground ? 17 : (int?)null, trip.RendezvousWaypointNumber);
        Assert.AreEqual(29, trip.DropoffWaypointNumber);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(restored, vehicle));
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void RememberedDestroyedVehicleDoesNotEndActivityUntilKnowledgeReportsDestruction()
    {
        Activity activity = PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var trip = new Passenger(null, 0, Vector3.Zero, waiting);
        PassengerPickupTestHelpers.Itinerary(activity).Add(trip);
        activity.AddMember(waiting);
        EntityID vehicleID = vehicleEntity.EntityID;
        var knowledge = driver.Intelligence.Allegiance.SharedKnowledge;
        knowledge.MemoryFacts[vehicleID] = new MemoryFact();
        vehicleEntity.RemoveIDEntry();

        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.IsFalse(activity.HasEnded);
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetActivity(driver));
        Assert.HasCount(1, PassengerPickupTestHelpers.Itinerary(activity));
        typeof(MemoryFact).GetField("isDeprecated", Fields)!.SetValue(knowledge.MemoryFacts[vehicleID], true);
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.IsFalse(activity.HasEnded, "unknown is not the same as known destroyed");
        knowledge.MemoryFacts.Remove(vehicleID);
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.IsTrue(activity.HasEnded);
        Assert.IsNull(PassengerPickupTestHelpers.GetActivity(driver));
        Assert.IsEmpty(activity.Members);
    }

    [TestMethod]
    public void DriverCanReleasePassengerAfterLeavingTheSeat()
    {
        Activity activity = PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(null, 0, Vector3.Zero, boarded));
        vehicle.Passengers.Add(boarded);
        vehicle.DrivenBy = null;

        PassengerPickupTestHelpers.TellPassengerToGetOff(driver, vehicleEntity.EntityID, boarded);

        Assert.IsTrue(activity.HasEnded);
        Assert.IsNull(PassengerPickupTestHelpers.GetActivity(driver));
    }

    [TestMethod]
    public void DriverLookupRequiresTheMatchingVehicle()
    {
        Activity activity = PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        Assert.AreSame(activity, PassengerPickupTestHelpers.ForDriver(driver, vehicleEntity.EntityID));
        Assert.IsNull(PassengerPickupTestHelpers.ForDriver(driver, boarded.EntityID));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DriverReconcilesDepartedRidersOnlyWhenVehicleIsVisible(bool ground)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        itinerary.Add(new Passenger(ground ? 10 : null, 20, Vector3.Zero, boarded));
        itinerary.Add(new Passenger(ground ? 11 : null, 21, Vector3.Zero, waiting));
        activity.AddMember(boarded);
        activity.AddMember(waiting);
        vehicle.Passengers.Add(boarded);
        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", boarded);
        vehicle.Passengers.Remove(boarded);

        var knowledge = driver.Intelligence.Allegiance.SharedKnowledge;
        knowledge.MemoryFacts[vehicleEntity.EntityID] = new MemoryFact();
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.HasCount(2, itinerary);
        knowledge.MemoryFacts.Remove(vehicleEntity.EntityID);
        PassengerPickupTestHelpers.Call(activity, "CheckVehicleKnowledge");
        Assert.HasCount(1, itinerary);
        Assert.AreSame(waiting, itinerary[0].Entity);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        Assert.AreSame(activity, PassengerPickupTestHelpers.GetActivity(driver));
    }

    [TestMethod]
    public void WaitingCountTracksBoardingAndCompletionWithoutVehicleState()
    {
        Activity activity = PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        itinerary.Add(new Passenger(null, 0, Vector3.Zero, boarded));
        itinerary.Add(new Passenger(null, 0, Vector3.Zero, waiting));
        activity.AddMember(boarded);
        activity.AddMember(waiting);
        Assert.AreEqual(2, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        vehicle.Passengers.Add(boarded);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", boarded);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", waiting);
        Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
    }

    [DataTestMethod]
    [DataRow(false, false, false)]
    [DataRow(false, true, true)]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    public void PassengerSnapshotResolvesTheDriversSharedActivity(bool ground, bool passengerFirst, bool isBoarded)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(ground ? 7 : null, 9, Vector3.Zero, waiting));
        activity.AddMember(waiting);
        if (isBoarded)
        {
            vehicle.Passengers.Add(waiting);
            PassengerPickupTestHelpers.Call(activity, "PassengerFinished", waiting);
        }
        waiting.Intelligence.Allegiance = driver.Intelligence.Allegiance;

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var save = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", Fields)!.SetValue(save, writer);
        save.DoISnapshot(passengerFirst ? waiting.Intelligence : driver.Intelligence, typeof(Intelligence), false);
        save.DoISnapshot(passengerFirst ? driver.Intelligence : waiting.Intelligence, typeof(Intelligence), false);
        writer.Flush();
        ActivityID savedID = activity.ID;
        PassengerPickupTestHelpers.ClearActivityLookup();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var load = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", Fields)!.SetValue(load, reader);
        var first = (Intelligence)load.DoISnapshot(null, typeof(Intelligence), false);
        var second = (Intelligence)load.DoISnapshot(null, typeof(Intelligence), false);
        var loadedDriver = passengerFirst ? second : first;
        var loadedPassenger = passengerFirst ? first : second;
        driver.Components[typeof(Intelligence)] = loadedDriver;
        waiting.Components[typeof(Intelligence)] = loadedPassenger;
        var restored = PassengerPickupTestHelpers.GetActivity(driver);
        Assert.IsNotNull(restored);
        Assert.AreEqual(savedID, restored.ID);
        Assert.AreSame(restored, LookUp<Activity, ActivityID>.FindByID(savedID));
        typeof(Intelligence).GetMethod("RestorePassengerActivity", Fields)!.Invoke(loadedPassenger, null);
        Assert.AreSame(restored, PassengerPickupTestHelpers.GetPassengerActivity(waiting));
        restored.LoadPostProcess(load);
        Assert.AreSame(restored, PassengerPickupTestHelpers.GetPassengerActivity(waiting));
        Assert.AreEqual(isBoarded ? 0 : 1, PassengerPickupTestHelpers.WaitingForPassengers(restored, vehicle));
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DestroyingDriverClearsPendingAndBoardedPassengerReferences(bool ground)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
        itinerary.Add(new Passenger(ground ? 1 : null, 2, Vector3.Zero, boarded));
        itinerary.Add(new Passenger(ground ? 3 : null, 4, Vector3.Zero, waiting));
        activity.AddMember(boarded);
        activity.AddMember(waiting);
        vehicle.Passengers.Add(boarded);
        PassengerPickupTestHelpers.Call(activity, "PassengerFinished", boarded);
        driver.Intelligence.Allegiance = null;

        ActivityID id = activity.ID;
        driver.Intelligence.Destroy();

        Assert.IsTrue(activity.HasEnded);
        Assert.IsNull(LookUp<Activity, ActivityID>.FindByID(id));
        Assert.IsNull(PassengerPickupTestHelpers.GetActivity(driver));
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(boarded));
        Assert.IsNull(PassengerPickupTestHelpers.GetPassengerActivity(waiting));
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PassengerSnapshotRejectsMissingOrWrongActivity(bool wrongType)
    {
        var unrelated = new Activity(new List<Activity>());
        ActivityID id = wrongType ? unrelated.ID : (ActivityID)9999;
        typeof(Intelligence).GetField("snapshotPassengerActivity", Fields)!.SetValue(waiting.Intelligence, id);

        var error = Assert.ThrowsExactly<TargetInvocationException>(() =>
            typeof(Intelligence).GetMethod("RestorePassengerActivity", Fields)!.Invoke(waiting.Intelligence, null));

        Assert.IsInstanceOfType<InvalidOperationException>(error.InnerException);
        Assert.AreEqual("Passenger pickup activity is missing or has the wrong type.", error.InnerException!.Message);
        unrelated.Remove();
    }

    [TestMethod]
    public void PassengerCannotJoinTwoActivities()
    {
        Activity first = PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity);
        var trip = new Passenger(1, 2, Vector3.Zero, waiting);
        Assert.IsTrue(PassengerPickupTestHelpers.ScheduleGround(first, trip));
        var otherDriver = NewEntity(8805);
        try
        {
            Activity second = PassengerPickupTestHelpers.CreateGround(otherDriver, vehicleEntity);
            Assert.IsFalse(PassengerPickupTestHelpers.ScheduleGround(second, new Passenger(3, 4, Vector3.Zero, waiting)));
            Assert.AreSame(first, PassengerPickupTestHelpers.GetPassengerActivity(waiting));
            Assert.IsEmpty(PassengerPickupTestHelpers.Itinerary(second));
        }
        finally
        {
            otherDriver.RemoveIDEntry();
        }
    }

    [DataTestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DriverSnapshotRestoresItsPickupActivity(bool ground, bool vehicleGone)
    {
        Activity activity = ground ? PassengerPickupTestHelpers.CreateGround(driver, vehicleEntity)
            : PassengerPickupTestHelpers.CreateAircraft(driver, vehicleEntity);
        PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(ground ? 7 : null, 9, new Vector3(10, 20, 0), waiting));
        activity.AddMember(waiting);
        if (vehicleGone)
        {
            driver.Intelligence.Allegiance.SharedKnowledge.MemoryFacts[vehicleEntity.EntityID] = new MemoryFact();
            vehicleEntity.RemoveIDEntry();
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var save = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", Fields)!.SetValue(save, writer);
        save.DoISnapshot(driver.Intelligence, typeof(Intelligence), false);
        writer.Flush();
        PassengerPickupTestHelpers.ClearActivityLookup();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var load = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", Fields)!.SetValue(load, reader);
        var restoredIntelligence = (Intelligence)load.DoISnapshot(null, typeof(Intelligence), false);
        var field = typeof(Intelligence).GetField("PickupActivity", Fields)!;
        var restored = (Activity)field.GetValue(restoredIntelligence)!;
        Assert.IsNotNull(restored);
        restored.LoadPostProcess(load);
        Assert.AreEqual(activity.GetType(), restored.GetType());
        Assert.AreSame(waiting, PassengerPickupTestHelpers.Itinerary(restored).Single().Entity);
        Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(restored, vehicle));
        Assert.AreEqual(stream.Length, stream.Position);
    }
}
