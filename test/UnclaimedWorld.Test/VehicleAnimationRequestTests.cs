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
        vehicle.PassengerItinerary = new List<Passenger>();
        skimmer.Contains = vehicle;
        pilot = NewEntity(9502);
        typeof(Entity).GetField("containedBy", AnyInstance)!.SetValue(pilot, (EntityID?)skimmer.EntityID);
        vehicle.DrivenBy = pilot;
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
    public void LatePickupClosesPassengerCanopyAfterBoardingAndBeforeTakeoff()
    {
        var goal = StartTakeoff();
        var passenger = NewEntity(9503);
        try
        {
            var vehicle = skimmer.Vehicle;
            var destination = new Vector3(150f, 200f, 0f);
            typeof(GoalTakeoff).GetMethod("QueuePassengerPickup", AnyInstance)!
                .Invoke(goal, new object[] { passenger, destination });
            Assert.AreEqual(1, vehicle.WaitingForPassengers);
            Assert.HasCount(1, vehicle.PassengerItinerary);
            Assert.AreSame(passenger, vehicle.PassengerItinerary[0].Entity);
            Assert.AreEqual(destination, vehicle.PassengerItinerary[0].Destination);
            Assert.HasCount(3, goal.Subgoals);
            goal.ProcessSubgoals(Seconds(3));
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);

            vehicle.Passengers.Add(passenger);
            goal.ProcessSubgoals(Seconds(0));
            Assert.AreEqual(0, vehicle.WaitingForPassengers);
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
            goal.ProcessSubgoals(Seconds(0));
            var close = skimmer.Renderable.ParallelAnimationConditions.Single();
            Assert.AreEqual(AnimAction.Containing, close.Action);
            var expected = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Passenger);
            Assert.AreEqual(expected.Bits, close.Modifiers.Bits);
            Assert.AreEqual(3d, ((GoalWait)goal.Subgoals.Peek()).TimeLeftInSeconds);
            Assert.AreEqual(Status.Active, goal.ProcessSubgoals(Seconds(2)));
            Assert.HasCount(1, skimmer.Renderable.ParallelAnimationConditions);
            Assert.AreEqual(Status.Completed, goal.ProcessSubgoals(Seconds(1)));
            Assert.HasCount(0, skimmer.Renderable.ParallelAnimationConditions);
        }
        finally
        {
            goal.Terminate();
            passenger.RemoveIDEntry();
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
