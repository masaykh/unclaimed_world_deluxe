using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame;
using UWGame.ClientSide.Renderables;
using UWGame.Control;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AllGameData;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Entities.Locomotors;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Systems;
using UWGame.SimSide.Systems.Triggers;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class VehicleAnimationRequestTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private Entity skimmer = null!;
    private Entity pilot = null!;
    private Sim? oldSim;
    private Constants? oldConstants;
    private Dictionary<string, TriggerType>? previousTriggerTypes;

    private sealed class ScalarRenderable : Renderable
    {
        public double? Scalar;

        public ScalarRenderable() : base((Entity)null!, (RenderableType)null!) { }

        public override void UpdateMainAnimationTimeScalar(double scalar) => Scalar = scalar;
    }

    private static Entity NewEntity(long id)
    {
        var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        entity.Components = new();
        typeof(Entity).GetField("id", AnyInstance)!.SetValue(entity, (EntityID)id);
        typeof(Entity).GetField("attachedTriggers", AnyInstance)!.SetValue(entity, new List<Trigger>());
        entity.Renderable = (Renderable)RuntimeHelpers.GetUninitializedObject(typeof(Renderable));
        entity.Renderable.AnimConditions = new AnimConditions();
        LookUp<Entity, EntityID>.Add(entity.EntityID, entity);
        return entity;
    }

    [TestInitialize]
    public void Setup()
    {
        Entity.CreateLookupCollection();
        LookUpGoals.Create();
        Trigger.CreateLookupCollection();
        Trigger.CreateSleepyLookupCollection();
        oldConstants = GameData.Instance.Constants;
        GameData.Instance.Constants = new Constants();
        oldSim = The.Sim;
        The.Sim = (Sim)RuntimeHelpers.GetUninitializedObject(typeof(Sim));
        typeof(Sim).GetField("gameplayRandomGenerator", AnyInstance)!.SetValue(The.Sim, new RandomGenerator(1, RandomGenerator.GeneratorType.Sim));
        var controller = TestObjects.BlankController();
        typeof(Controller).GetField("recorder", AnyInstance)!.SetValue(controller, new Recorder(controller));
        typeof(Controller).GetField("replayer", AnyInstance)!.SetValue(controller, new Replayer(null!, controller, null!));
        typeof(GameScreen).GetProperty("Controller")!.SetValue(The.Sim, controller);
        The.Sim.TriggerSystem = new TriggerSystem();

        previousTriggerTypes = new Dictionary<string, TriggerType>(GameData.Instance.AllTriggerTypes);
        var previousMode = Sim.CurrentSerializeMode;
        var previousScenario = Locale.CurrentScenario;
        try
        {
            Sim.CurrentSerializeMode = Sim.SerializeMode.NoSerialize;
            var loader = new BaseDataLoader();
            loader.QueueInitGameData(null!);
            // Run the game's trigger-table stage without loading unrelated game data.
            typeof(DataLoader).GetField("queueState", AnyInstance)!.SetValue(loader, DataLoaderQueueState.TriggerTypes);
            loader.QueueInitGameData(null!);
        }
        finally
        {
            Sim.CurrentSerializeMode = previousMode;
            Locale.CurrentScenario = previousScenario;
        }

        skimmer = NewEntity(9501);
        typeof(Entity).GetProperty("EntityType")!.SetValue(skimmer,
            new EntityType("entity:skimmer")
            {
                LocomotorType = new LocomotorType { VTOLLocomotorType = new VTOLLocomotorType { CruiseAltitude = 120f } },
                ContainerType = new VehicleContainerType { Aircraft = new AircraftType() }
            });
        skimmer.Components[typeof(Locomotor)] = (Locomotor)RuntimeHelpers.GetUninitializedObject(typeof(Locomotor));
        typeof(GameObject).GetField("location", AnyInstance)!.SetValue(skimmer, (Vector3?)new Vector3(100f, 100f, 0f));
        var vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        vehicle.Aircraft = new Aircraft();
        vehicle.Passengers = new List<Entity>();
        vehicle.Parent = skimmer;
        skimmer.Contains = vehicle;
        pilot = NewEntity(9502);
        typeof(Entity).GetField("containedBy", AnyInstance)!.SetValue(pilot, (EntityID?)skimmer.EntityID);
        vehicle.DrivenBy = pilot;
        PassengerPickupTestHelpers.SetUpKnowledge(pilot, skimmer);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (pilot != null)
        {
            var triggers = (List<Trigger>)typeof(Entity).GetField("attachedTriggers", AnyInstance)!.GetValue(pilot)!;
            foreach (var trigger in triggers.ToArray())
                trigger.Destroy();
            pilot.RemoveIDEntry();
        }
        skimmer?.RemoveIDEntry();
        if (The.Sim?.TriggerSystem != null)
        {
            var updaters = (SortedList<TriggerPriority, SleepyUpdater<Trigger>>)typeof(TriggerSystem)
                .GetField("allTriggers", AnyInstance)!.GetValue(The.Sim.TriggerSystem)!;
            foreach (var updater in updaters.Values)
                updater.RemoveIDEntry();
        }
        The.Sim = oldSim!;
        GameData.Instance.Constants = oldConstants!;
        if (previousTriggerTypes != null)
        {
            GameData.Instance.AllTriggerTypes.Clear();
            foreach (var entry in previousTriggerTypes)
                GameData.Instance.AllTriggerTypes.Add(entry.Key, entry.Value);
        }
    }

    private static GameTime Seconds(double seconds) => new(TimeSpan.Zero, TimeSpan.FromSeconds(seconds));

    private GoalTakeoff StartTakeoff()
    {
        var goal = new GoalTakeoff(pilot);
        goal.EnterIfNew();
        goal.Process(Seconds(0));
        return goal;
    }

    [TestMethod]
    public void TakeoffRequestsAnimationsOnVehicleAndWaitsOnPilot()
    {
        var goal = StartTakeoff();
        var triggers = (List<Trigger>)typeof(Entity).GetField("attachedTriggers", AnyInstance)!.GetValue(pilot)!;
        Assert.AreEqual(1, triggers.Count);
        Assert.AreSame(GameData.Instance.AllTriggerTypes["drivenVehicle"], triggers[0].TriggerType);
        Assert.IsTrue(triggers[0].TriggerType.IsDrivenVehicle);
        Assert.AreEqual(320f, (float)typeof(Trigger).GetField("range", AnyInstance)!.GetValue(triggers[0])!, 0.001f);
        Assert.AreSame(triggers[0], LookUp<Trigger, TriggerID>.FindByID(triggers[0].ID));
        var updater = LookUpSleepyUpdater<Trigger>.FindByID(triggers[0].SleepyUpdater);
        Assert.IsNotNull(updater);
        Assert.AreSame(triggers[0], updater.GetItem(trigger => trigger == triggers[0]));
        Assert.AreEqual(5, skimmer.Renderable.ParallelAnimationConditions.Count);
        Assert.AreEqual(0, pilot.Renderable.ParallelAnimationConditions.Count);
        var wait = (GoalWait)goal.Subgoals.Peek();
        Assert.AreSame(pilot, wait.entity);
        Assert.AreEqual(3d, wait.MaxTimeToWait);
        goal.Process(Seconds(2));
        Assert.AreEqual(5, skimmer.Renderable.ParallelAnimationConditions.Count);
        Assert.AreEqual(1d, wait.TimeLeftInSeconds);
        goal.Terminate();
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
    }

    [TestMethod]
    public void PreBoardingAnnouncementAttachesLongerAircraftTrigger()
    {
        var goal = (GoalMoveToPosition)RuntimeHelpers.GetUninitializedObject(typeof(GoalMoveToPosition));
        goal.entity = pilot;
        typeof(GoalMoveToPosition).GetMethod("AnnouncePickup", AnyInstance)!.Invoke(goal, new object[] { skimmer });

        var triggers = (List<Trigger>)typeof(Entity).GetField("attachedTriggers", AnyInstance)!.GetValue(pilot)!;
        Assert.HasCount(1, triggers);
        Assert.AreEqual(320f, (float)typeof(Trigger).GetField("range", AnyInstance)!.GetValue(triggers[0])!, 0.001f);
        Assert.AreEqual(Tuple.Create(skimmer.EntityID, pilot.EntityID), triggers[0].messageInfo);
        // Owned by the pilot, but centred where he knows the aircraft to be.
        Assert.AreSame(pilot, triggers[0].Parent);
        Assert.AreEqual(new Vector3(100f, 100f, 0f),
            (Vector3?)typeof(Trigger).GetProperty("DebugLocation", AnyInstance)!.GetValue(triggers[0]));
    }

    [TestMethod]
    public void AircraftPickupRangeScalesConfiguredVehicleRangeWithoutChangingGroundRange()
    {
        var type = GameData.Instance.AllTriggerTypes["drivenVehicle"];
        type.Range = 250f;
        var info = Tuple.Create(skimmer.EntityID, pilot.EntityID);
        var factory = typeof(Trigger).GetMethod("CreateAircraftPickup", BindingFlags.NonPublic | BindingFlags.Static)!;
        var early = (Trigger)factory.Invoke(null, new object?[] { pilot, info, null })!;
        var boarding = (Trigger)factory.Invoke(null, new object?[] { pilot, null, null })!;
        var ground = new Trigger(pilot, null, type);
        try
        {
            var range = typeof(Trigger).GetField("range", AnyInstance)!;
            Assert.AreEqual(400f, (float)range.GetValue(early)!, 0.001f);
            Assert.AreEqual(400f, (float)range.GetValue(boarding)!, 0.001f);
            Assert.AreEqual(250f, (float)range.GetValue(ground)!, 0.001f);
            Assert.AreEqual(250f, type.Range);
            Assert.AreSame(info, early.messageInfo);
        }
        finally
        {
            early.RemoveIDEntry();
            boarding.RemoveIDEntry();
            ground.RemoveIDEntry();
        }
    }

    [TestMethod]
    public void ReservedPassengerIsQueuedBeforeTakeoffAnimation()
    {
        var passenger = NewEntity(9503);
        PassengerPickupTestHelpers.SetUpPassenger(passenger);
        var goal = new GoalTakeoff(pilot, new Point(10, 10));
        try
        {
            var vehicle = skimmer.Vehicle;
            var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, skimmer);
            PassengerPickupTestHelpers.Itinerary(activity).Add(new Passenger(null, 0, new Vector3(150f, 200f, 0f), passenger));
            activity.AddMember(passenger);
            Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));

            goal.EnterIfNew();
            goal.Process(Seconds(0));
            Assert.HasCount(2, goal.Subgoals);
            Assert.AreEqual("GoalWaitForPassenger", goal.Subgoals.Peek().GetType().Name);
            Assert.AreSame(activity, PassengerPickupTestHelpers.GetActivity(pilot));
            vehicle.Passengers.Add(passenger);
            goal.HandleMessage(new Message(passenger, Message.MessageTypes.OKImOn, null));
            goal.ProcessSubgoals(Seconds(0));
            Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
            Assert.HasCount(1, PassengerPickupTestHelpers.Itinerary(activity));
        }
        finally
        {
            goal.Terminate();
            passenger.RemoveIDEntry();
        }
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WaitForOnePassengerDoesNotConsumeAnotherReservation(bool boarded)
    {
        var first = NewEntity(9503);
        var second = NewEntity(9504);
        PassengerPickupTestHelpers.SetUpPassenger(first);
        PassengerPickupTestHelpers.SetUpPassenger(second);
        try
        {
            var vehicle = skimmer.Vehicle;
            var activity = PassengerPickupTestHelpers.CreateAircraft(pilot, skimmer);
            var itinerary = PassengerPickupTestHelpers.Itinerary(activity);
            itinerary.Add(new Passenger(null, 0, Vector3.Zero, first));
            itinerary.Add(new Passenger(null, 0, Vector3.Zero, second));
            activity.AddMember(first);
            activity.AddMember(second);
            if (boarded)
                vehicle.Passengers.Add(first);
            else
                PassengerPickupTestHelpers.Call(activity, "RemovePassenger", first);

            Type waitType = typeof(Goal).Assembly.GetType("UWGame.SimSide.AI.Goals.GoalWaitForPassenger")!;
            var firstWait = (Goal)Activator.CreateInstance(waitType, pilot, (double?)12d, first)!;
            Assert.AreEqual(Status.Completed, firstWait.Process(Seconds(0)));
            Assert.AreEqual(1, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
            Assert.IsTrue(activity.Members.Contains(second));

            var secondWait = (Goal)Activator.CreateInstance(waitType, pilot, (double?)12d, second)!;
            Assert.AreEqual(Status.Active, secondWait.Process(Seconds(0)));
            Assert.AreEqual(Status.Completed, secondWait.Process(Seconds(13)));
            Assert.AreEqual(0, PassengerPickupTestHelpers.WaitingForPassengers(activity, vehicle));
            Assert.IsFalse(activity.Members.Contains(second));
        }
        finally
        {
            first.RemoveIDEntry();
            second.RemoveIDEntry();
        }
    }

    [TestMethod]
    public void CargoOpeningRequestClearsOnCompletionOrInterruption()
    {
        var wait = GoalTakeoff.CreateCargoDoorOpenWait(pilot, skimmer.EntityID);
        wait.EnterIfNew();
        Assert.AreEqual(GoalTakeoff.CargoDoorCondition(false).Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
        wait.Process(Seconds(3));
        Assert.AreEqual(Status.Completed, wait.Status);
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);

        var interrupted = GoalTakeoff.CreateCargoDoorOpenWait(pilot, skimmer.EntityID);
        interrupted.EnterIfNew();
        interrupted.Process(Seconds(1));
        interrupted.Terminate();
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
    }

    [TestMethod]
    public void CargoClosingRequestClearsWhenTakeoffWaitCompletes()
    {
        var goal = StartTakeoff();
        var wait = (GoalWait)goal.Subgoals.Peek();
        Assert.IsTrue(skimmer.Renderable.ParallelAnimationConditions.Any(c => c.Action == AnimAction.Containing && c.Modifiers.Bits == GoalTakeoff.CargoDoorCondition(true).Modifiers.Bits));
        wait.Process(Seconds(3));
        Assert.AreEqual(Status.Completed, wait.Status);
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
        goal.Terminate();
    }

    [TestMethod]
    public void FailedWaitClearsOnlyTakeoffsRequests()
    {
        var existing = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Open) };
        skimmer.Renderable.AddParallelAnimationCondition(existing);
        var goal = StartTakeoff();
        Assert.AreEqual(6, skimmer.Renderable.ParallelAnimationConditions.Count);
        goal.Subgoals.Peek().Status = Status.Failed;
        goal.Process(Seconds(0));
        Assert.AreEqual(Status.Failed, goal.Status);
        Assert.HasCount(1, skimmer.Renderable.ParallelAnimationConditions);
        Assert.IsTrue(skimmer.Renderable.ParallelAnimationConditions.Any(c => c.Modifiers.Bits == existing.Modifiers.Bits));
    }

    [TestMethod]
    public void ActiveTakeoffSnapshotRetainsOwnershipWithoutDuplicatingRequests()
    {
        var goal = StartTakeoff();
        goal.Process(Seconds(1));
        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        goal.DoVersion(writer);
        goal.DoSnapshot(writer);
        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        var loaded = new GoalTakeoff();
        loaded.DoVersion(reader);
        loaded.DoSnapshot(reader);
        loaded.LoadPostProcess(reader);
        Assert.AreEqual(stream.Length, stream.Position);
        Assert.AreEqual(5, skimmer.Renderable.ParallelAnimationConditions.Count);
        Assert.AreEqual(2d, ((GoalWait)loaded.Subgoals.Peek()).TimeLeftInSeconds);
        loaded.Terminate();
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
    }

    [TestMethod]
    public void TakeoffAfterSnapshotClearsAirborneCondition()
    {
        var goal = StartTakeoff();
        var condition = GoalFlyToPosition.AirborneAnimationCondition();
        skimmer.Renderable.AddParallelAnimationCondition(condition);
        skimmer.Renderable.AddParallelAnimationCondition(condition);
        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        goal.DoVersion(writer);
        goal.DoSnapshot(writer);
        writer.DoISnapshot(new Renderable.SnapshotRenderable(skimmer.Renderable), verifyField: false);
        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        var loaded = new GoalTakeoff();
        var wasSnapshotting = Snapshotter.IsSnapshotting;
        try
        {
            Snapshotter.IsSnapshotting = true;
            loaded.DoVersion(reader);
            loaded.DoSnapshot(reader);
            var snapshot = (Renderable.SnapshotRenderable)reader.DoISnapshot<Renderable.SnapshotRenderable>(null!, verifyField: false);
            var restored = (Renderable)RuntimeHelpers.GetUninitializedObject(typeof(Renderable));
            snapshot.LoadRenderableWithSnapshotData(restored);
            skimmer.Renderable = restored;
        }
        finally
        {
            Snapshotter.IsSnapshotting = wasSnapshotting;
        }
        loaded.LoadPostProcess(reader);
        Assert.AreEqual(stream.Length, stream.Position);
        Assert.HasCount(6, skimmer.Renderable.ParallelAnimationConditions);
        skimmer.Renderable.AddParallelAnimationCondition(condition);
        Assert.HasCount(6, skimmer.Renderable.ParallelAnimationConditions);
        loaded.Terminate();
        Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
    }

    [TestMethod]
    public void PassengerBoardingOpensCanopyAfterApproachAndTurn()
    {
        var goal = StartPassengerBoarding(ExitDoor.Door2);
        try
        {
            Assert.AreEqual(Status.Active, goal.Status);
            Assert.HasCount(3, goal.Subgoals);
            var steps = goal.Subgoals.ToArray();
            Assert.IsInstanceOfType<GoalMoveToPosition>(steps[0]);
            Assert.IsInstanceOfType<GoalTurnToFace>(steps[1]);
            var wait = (GoalWait)steps[2];
            Assert.AreEqual(3d, wait.MaxTimeToWait);
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);

            steps[0].Status = Status.Completed;
            goal.ProcessSubgoals(Seconds(0));
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
            steps[1].Status = Status.Completed;
            goal.ProcessSubgoals(Seconds(0));
            var condition = skimmer.Renderable.ParallelAnimationConditions.Single();
            Assert.AreEqual(AnimAction.Containing, condition.Action);
            var expected = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Passenger);
            Assert.AreEqual(expected.Bits, condition.Modifiers.Bits);
            Assert.HasCount(0, pilot.Renderable.ParallelAnimationConditions);
            wait.Process(Seconds(2));
            Assert.AreEqual(Status.Active, wait.Status);
            wait.Process(Seconds(1));
            Assert.AreEqual(Status.Completed, wait.Status);
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
        }
        finally
        {
            goal.Terminate();
            skimmer.Vehicle.Slots[0].Destroy();
        }
    }

    [TestMethod]
    public void PassengerBoardingAtRearDoesNotOpenPassengerCanopy()
    {
        var goal = StartPassengerBoarding(ExitDoor.Door3);
        try
        {
            Assert.HasCount(2, goal.Subgoals);
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
        }
        finally
        {
            goal.Terminate();
            skimmer.Vehicle.Slots[0].Destroy();
        }
    }

    private CompositeGoal StartPassengerBoarding(ExitDoor door)
    {
        PassengerOrCargoSlot.CreateLookupCollection();
        typeof(Entity).GetProperty("EntityType")!.SetValue(pilot, new EntityType { LocomotorType = new LocomotorType() });
        var type = (VehicleContainerType)skimmer.EntityType.ContainerType;
        var seatType = new PassengerOrCargoSlotType
        {
            Entrance = new Entrance { ExitDoor = door },
            PassengerSlotType = new PassengerSlotType { Comfort = 1f }
        };
        type.PassengerOrCargoSlotTypes = new[] { seatType };
        type.Initialize();
        var vehicle = skimmer.Vehicle;
        vehicle.Parent = skimmer;
        vehicle.Slots = new List<PassengerOrCargoSlot>
        {
            new PassengerOrCargoSlot(vehicle) { PassengerOrCargoSlotType = seatType, PassengerSlot = new PassengerSlot() }
        };
        var goalType = typeof(Goal).Assembly.GetType("UWGame.SimSide.AI.Goals.GoalEnterVehicleAsPassenger", throwOnError: true)!;
        var goal = (CompositeGoal)Activator.CreateInstance(goalType, pilot, skimmer, null, null, null)!;
        goal.ActivateIfInactive();
        return goal;
    }

    [TestMethod]
    public void CargoDoorWaitStartsAfterArrivalAndClearsItsRequest()
    {
        var close = GoalTakeoff.CargoDoorCondition(true);
        skimmer.Renderable.AddParallelAnimationCondition(close);
        var parent = new GoalTakeoff(pilot);
        var approach = new GoalWait(pilot, 1d);
        var turn = new GoalWait(pilot, 1d);
        var wait = GoalTakeoff.CreateCargoDoorOpenWait(pilot, skimmer.EntityID);
        parent.AddSubgoal(approach);
        parent.AddSubgoal(turn);
        parent.AddSubgoal(wait);
        Assert.AreEqual(close.Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
        approach.Status = Status.Completed;
        parent.ProcessSubgoals(Seconds(0));
        Assert.AreEqual(close.Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
        turn.Status = Status.Completed;
        parent.ProcessSubgoals(Seconds(0));
        Assert.HasCount(2, skimmer.Renderable.ParallelAnimationConditions);
        Assert.IsTrue(skimmer.Renderable.ParallelAnimationConditions.Any(c => c.Modifiers.Bits == GoalTakeoff.CargoDoorCondition(false).Modifiers.Bits));
        Assert.IsTrue(skimmer.Renderable.ParallelAnimationConditions.Any(c => c.Modifiers.Bits == close.Modifiers.Bits));
        Assert.AreEqual(3d, wait.MaxTimeToWait);
        wait.Process(Seconds(2));
        Assert.AreEqual(Status.Active, wait.Status);
        wait.Process(Seconds(1));
        Assert.AreEqual(Status.Completed, wait.Status);
        Assert.AreEqual(close.Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
        parent.Terminate();
    }

    [TestMethod]
    public void CancelBeforeArrivalDoesNotOpenCargoDoor()
    {
        var close = GoalTakeoff.CargoDoorCondition(true);
        skimmer.Renderable.AddParallelAnimationCondition(close);
        var parent = new GoalTakeoff(pilot);
        parent.AddSubgoal(new GoalWait(pilot, 1d));
        parent.AddSubgoal(GoalTakeoff.CreateCargoDoorOpenWait(pilot, skimmer.EntityID));
        parent.Terminate();
        Assert.AreEqual(close.Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
    }

    [TestMethod]
    public void QueuedCargoDoorWaitRestoresOpenConditionFromSnapshot()
    {
        var wait = GoalTakeoff.CreateCargoDoorOpenWait(pilot, skimmer.EntityID);
        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        wait.DoVersion(writer);
        wait.DoSnapshot(writer);
        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        var loaded = new GoalWait();
        loaded.DoVersion(reader);
        loaded.DoSnapshot(reader);
        loaded.LoadPostProcess(reader);
        Assert.AreEqual(stream.Length, stream.Position);
        Assert.AreEqual(GoalTakeoff.CargoDoorCondition(false).Modifiers.Bits, loaded.ParallelConditionsToSet.Single().Modifiers.Bits);
        loaded.EnterIfNew();
        Assert.AreEqual(GoalTakeoff.CargoDoorCondition(false).Modifiers.Bits, skimmer.Renderable.ParallelAnimationConditions.Single().Modifiers.Bits);
        loaded.Terminate();
        wait.Terminate();
    }

    [TestMethod]
    public void TargetedWaitBeginsAfterPreviousSubgoal()
    {
        var parent = new GoalTakeoff(pilot);
        var previous = new GoalWait(pilot, 1d);
        var condition = new AnimConditions { Action = AnimAction.Containing, Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Crew) };
        var wait = new GoalWait(pilot, new List<AnimConditions> { condition }, 3d, animationTargetEntity: skimmer.EntityID);
        parent.AddSubgoal(previous);
        parent.AddSubgoal(wait);
        Assert.AreEqual(0, skimmer.Renderable.ParallelAnimationConditions.Count);
        previous.Status = Status.Completed;
        parent.ProcessSubgoals(Seconds(0));
        Assert.AreEqual(1, skimmer.Renderable.ParallelAnimationConditions.Count);
        parent.Terminate();
        Assert.AreEqual(0, skimmer.Renderable.ParallelAnimationConditions.Count);
    }

    [TestMethod]
    public void AnimationFlagsAndScalingUseTheSpecifiedTarget()
    {
        var renderable = (ScalarRenderable)RuntimeHelpers.GetUninitializedObject(typeof(ScalarRenderable));
        renderable.AnimConditions = new AnimConditions();
        skimmer.Renderable = renderable;
        var wait = new GoalWait(pilot, 4d, AnimAction.Containing, AnimModifier.Crew,
            scaleAnimationToFillWaitPeriod: true, animationTargetEntity: skimmer);
        wait.EnterIfNew();
        Assert.AreEqual(AnimAction.Containing, renderable.AnimConditions.Action);
        Assert.IsTrue(renderable.AnimConditions.Modifiers.Test(AnimModifier.Crew));
        Assert.IsNull(pilot.Renderable.AnimConditions.Action);
        Assert.IsFalse(pilot.Renderable.AnimConditions.Modifiers.Test(AnimModifier.Crew));
        wait.Process(Seconds(2));
        Assert.AreEqual(0.5d, renderable.Scalar);
        wait.Process(Seconds(2));
        Assert.AreEqual(Status.Completed, wait.Status);
        Assert.IsNull(renderable.AnimConditions.Action);
        Assert.IsFalse(renderable.AnimConditions.Modifiers.Test(AnimModifier.Crew));
    }

    [TestMethod]
    public void OmittedTargetKeepsOwnerAnimationBehavior()
    {
        var wait = new GoalWait(pilot, 3d, AnimAction.Eating, AnimModifier.Left);
        wait.EnterIfNew();
        Assert.AreEqual(AnimAction.Eating, pilot.Renderable.AnimConditions.Action);
        Assert.IsTrue(pilot.Renderable.AnimConditions.Modifiers.Test(AnimModifier.Left));
        wait.Terminate();
        Assert.IsNull(pilot.Renderable.AnimConditions.Action);
        Assert.IsFalse(pilot.Renderable.AnimConditions.Modifiers.Test(AnimModifier.Left));
    }

    [TestMethod]
    public void MissingTargetFailsWithoutPublishingOrClearingOtherRequests()
    {
        var condition = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Left) };
        skimmer.Renderable.AddParallelAnimationCondition(condition);
        var wait = new GoalWait(pilot, new List<AnimConditions> { condition }, 3d, animationTargetEntity: skimmer.EntityID);
        skimmer.RemoveIDEntry();
        try
        {
            wait.EnterIfNew();
            Assert.AreEqual(Status.Failed, wait.Status);
            Assert.AreEqual(Status.Failed, wait.Process(Seconds(1)));
            Assert.AreEqual(0, pilot.Renderable.ParallelAnimationConditions.Count);
        }
        finally
        {
            LookUp<Entity, EntityID>.Add(skimmer.EntityID, skimmer);
        }
        wait.Terminate();
        Assert.AreEqual(1, skimmer.Renderable.ParallelAnimationConditions.Count);
    }

    [TestMethod]
    public void TargetRemovedDuringWaitFailsWithoutFallingBackToOwner()
    {
        var condition = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Right) };
        var wait = new GoalWait(pilot, new List<AnimConditions> { condition }, 3d, animationTargetEntity: skimmer);
        wait.EnterIfNew();
        wait.Process(Seconds(1));
        skimmer.RemoveIDEntry();
        try
        {
            Assert.AreEqual(Status.Failed, wait.Process(Seconds(1)));
            Assert.AreEqual(0, pilot.Renderable.ParallelAnimationConditions.Count);
        }
        finally
        {
            LookUp<Entity, EntityID>.Add(skimmer.EntityID, skimmer);
        }
    }

    [TestMethod]
    public void TargetedWaitSnapshotRestoresTargetAndCleansUpAfterLoad()
    {
        var condition = new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Left) };
        var wait = new GoalWait(pilot, new List<AnimConditions> { condition }, 3d, animationTargetEntity: skimmer);
        wait.EnterIfNew();
        wait.Process(Seconds(1));

        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        wait.DoVersion(writer);
        wait.DoSnapshot(writer);
        writer.DoISnapshot(new Renderable.SnapshotRenderable(skimmer.Renderable), verifyField: false);

        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        var restoredWait = new GoalWait();
        var wasSnapshotting = Snapshotter.IsSnapshotting;
        try
        {
            Snapshotter.IsSnapshotting = true;
            restoredWait.DoVersion(reader);
            restoredWait.DoSnapshot(reader);
            var snapshot = (Renderable.SnapshotRenderable)reader.DoISnapshot<Renderable.SnapshotRenderable>(null!, verifyField: false);
            var restoredRenderable = (Renderable)RuntimeHelpers.GetUninitializedObject(typeof(Renderable));
            snapshot.LoadRenderableWithSnapshotData(restoredRenderable);
            skimmer.Renderable = restoredRenderable;
        }
        finally
        {
            Snapshotter.IsSnapshotting = wasSnapshotting;
        }
        restoredWait.LoadPostProcess(reader);
        Assert.AreEqual(stream.Length, stream.Position);
        Assert.AreEqual(1, skimmer.Renderable.ParallelAnimationConditions.Count);
        Assert.AreEqual(2d, restoredWait.TimeLeftInSeconds);
        restoredWait.Process(Seconds(2));
        Assert.AreEqual(Status.Completed, restoredWait.Status);
        Assert.AreEqual(0, skimmer.Renderable.ParallelAnimationConditions.Count);
    }
}
