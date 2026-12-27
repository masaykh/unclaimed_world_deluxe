using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AllGameData;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Body;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Entities.Locomotors;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

/// <summary>
/// A pilot who collapsed or died in the air left his skimmer hovering where he went down, forever:
/// only his flight goals moved it, and they end with him (issue #26). Lars's design (PR #30): his
/// Brain is told Collapse (Entity.UpdateBiological, GoalThink on HitAndCollapse) or Die
/// (Entity.Kill), the flight goals hear it and call AircraftCrash.PilotDown, and the aircraft falls
/// on the BallisticLocomotor its EntityType defines.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PilotlessAircraftFallsTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private Constants? oldConstants;
    private Sim? oldSim;

    private Entity skimmer = null!;
    private Entity pilot = null!;
    private VehicleContainer vehicle = null!;
    private Locomotor locomotor = null!;
    private LocomotorType locomotorType = null!;

    private static Entity NewEntity(long id)
    {
        var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        entity.Components = new();
        typeof(Entity).GetField("id", AnyInstance)!.SetValue(entity, (EntityID)id);
        LookUp<Entity, EntityID>.Add(entity.EntityID, entity);
        return entity;
    }

    private void PutSkimmerAt(float height)
    {
        typeof(GameObject).GetField("location", AnyInstance)!.SetValue(skimmer, (Vector3?)new Vector3(100f, 100f, height));
    }

    private static Message Says(Message.MessageTypes type) => new Message(null, type, null);

    [TestInitialize]
    public void Setup()
    {
        oldConstants = GameData.Instance.Constants;
        GameData.Instance.Constants = new Constants();
        // BallisticLocomotor.Drop picks the tumble from the gameplay random stream.
        oldSim = The.Sim;
        The.Sim = (Sim)RuntimeHelpers.GetUninitializedObject(typeof(Sim));
        typeof(Sim).GetField("gameplayRandomGenerator", AnyInstance)!.SetValue(The.Sim, new RandomGenerator(1, RandomGenerator.GeneratorType.Sim));
        var controller = TestObjects.BlankController();
        typeof(UWGame.Control.Controller).GetField("recorder", AnyInstance)!.SetValue(controller, new Recorder(controller));
        typeof(UWGame.Control.Controller).GetField("replayer", AnyInstance)!.SetValue(controller, new Replayer(null!, controller, null!));
        typeof(UWGame.Control.GameScreen).GetProperty("Controller")!.SetValue(The.Sim, controller);
        Entity.CreateLookupCollection();
        skimmer = NewEntity(9601);
        locomotorType = new LocomotorType
        {
            VTOLLocomotorType = new VTOLLocomotorType(),
            BallisticLocomotorType = new BallisticLocomotorType()
        };
        typeof(Entity).GetProperty("EntityType")!.SetValue(skimmer,
            new EntityType("entity:skimmer")
            {
                ContainerType = new VehicleContainerType { Aircraft = new AircraftType() },
                LocomotorType = locomotorType
            });
        locomotor = (Locomotor)RuntimeHelpers.GetUninitializedObject(typeof(Locomotor));
        locomotor.Parent = skimmer;
        locomotor.VTOLLocomotor = new VTOLLocomotor(locomotor) { VerticalSpeed = 40f };
        locomotor.BallisticLocomotor = new BallisticLocomotor(locomotor); // as Locomotor's constructor makes it from the type
        skimmer.Components[typeof(Locomotor)] = locomotor;
        PutSkimmerAt(120f);
        typeof(Entity).GetField("mapPosition", AnyInstance)!.SetValue(skimmer, (Point?)new Point(3, 3));
        vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        vehicle.Aircraft = new Aircraft();
        skimmer.Contains = vehicle;

        pilot = NewEntity(9602);
        pilot.DrivingVehicle = skimmer.EntityID;
        vehicle.DrivenBy = pilot;
    }

    [TestCleanup]
    public void Cleanup()
    {
        skimmer.RemoveIDEntry();
        pilot.RemoveIDEntry();
        GameData.Instance.Constants = oldConstants!;
        The.Sim = oldSim!;
    }

    [TestMethod]
    public void BothAircraftTypesDefineTheirFall()
    {
        // Lars: "The BallisticLocomotorType should be defined on the skimmer's EntityType together
        // with the existing LocomotorTypes".
        var types = new List<EntityType>();
        bool addedBody = !GameData.Instance.AllBodyTypes.ContainsKey("mulevehicle");
        if (addedBody)
            GameData.Instance.AllBodyTypes["mulevehicle"] = new BodyType("mulevehicle");
        try
        {
            typeof(BaseDataLoader).GetMethod("InitMiscEntityTypes", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { types });
            foreach (string key in new[] { "entity:skimmer", "entity:harpy" })
            {
                var type = types.Single(t => t.KeyName == key);
                Assert.IsNotNull(type.LocomotorType.VTOLLocomotorType, key);
                Assert.IsNotNull(type.LocomotorType.BallisticLocomotorType, key);
                Assert.IsNotNull(type.LocomotorType.SlidingLocomotorType, key);
            }
        }
        finally
        {
            if (addedBody)
                GameData.Instance.AllBodyTypes.Remove("mulevehicle");
        }
    }

    [TestMethod]
    public void APilotInTheAirLeavesAnAircraftToFall()
    {
        Assert.AreSame(skimmer, AircraftCrash.AircraftLosingItsPilot(pilot));
    }

    [TestMethod]
    public void APilotOnTheGroundLeavesItWhereItIs()
    {
        PutSkimmerAt(0f);
        Assert.IsNull(AircraftCrash.AircraftLosingItsPilot(pilot), "a parked skimmer has nowhere to fall");
        Assert.IsFalse(AircraftCrash.PilotDown(pilot, Says(Message.MessageTypes.Die)));
    }

    [TestMethod]
    public void APassengerGoingDownDoesNotBringItDown()
    {
        pilot.DrivingVehicle = null;
        pilot.PassengerInVehicle = skimmer.EntityID;
        Assert.IsNull(AircraftCrash.AircraftLosingItsPilot(pilot));
    }

    [TestMethod]
    public void OnlyCollapseAndDieMeanThePilotIsDown()
    {
        Assert.IsTrue(AircraftCrash.IsPilotDown(Says(Message.MessageTypes.Collapse)));
        Assert.IsTrue(AircraftCrash.IsPilotDown(Says(Message.MessageTypes.Die)));
        Assert.IsFalse(AircraftCrash.IsPilotDown(Says(Message.MessageTypes.HitAndCollapse)), "GoalThink turns that into Collapse");
        Assert.IsFalse(AircraftCrash.IsPilotDown(Says(Message.MessageTypes.Hit)));
        Assert.IsFalse(AircraftCrash.PilotDown(pilot, Says(Message.MessageTypes.PickMeUp)));
        Assert.AreNotEqual(Locomotor.Mode.Ballistic, locomotor.CurrentMoveMode);
    }

    [TestMethod]
    public void TheFallStartsWhereItWasAndNoClimbIsLeftOver()
    {
        var ballistic = locomotor.BallisticLocomotor;
        Assert.IsTrue(AircraftCrash.Start(skimmer));

        Assert.AreSame(ballistic, locomotor.BallisticLocomotor, "the one the type made, not a new one");
        Assert.AreEqual(Locomotor.Mode.Ballistic, locomotor.CurrentMoveMode, "Locomotor.MoveTowardsLocation now moves it each update");
        Assert.AreEqual(new Vector3(100f, 100f, 120f), skimmer.PlaySiteLocation, "not moved, unlike Launch");
        Assert.AreEqual(0f, locomotor.VTOLLocomotor.VerticalSpeed, "the flight goals' climb speed is not the fall's");
        Assert.AreEqual(0f, locomotor.MoveSpeed);
    }

    [TestMethod]
    public void DieAfterCollapseDoesNotStartTheFallAgain()
    {
        Assert.IsTrue(AircraftCrash.PilotDown(pilot, Says(Message.MessageTypes.Collapse)));
        Assert.IsFalse(AircraftCrash.PilotDown(pilot, Says(Message.MessageTypes.Die)), "already falling");
    }

    [TestMethod]
    public void AnAircraftTypeWithoutAFallStaysWhereItIs()
    {
        locomotor.BallisticLocomotor = null;
        locomotorType.BallisticLocomotorType = null; // a mod's aircraft
        Assert.IsFalse(AircraftCrash.Start(skimmer));
        Assert.IsNull(locomotor.BallisticLocomotor);
        Assert.AreNotEqual(Locomotor.Mode.Ballistic, locomotor.CurrentMoveMode);
    }

    [TestMethod]
    public void EachFlightGoalLetsTheAircraftFallAndPassesTheMessageOn()
    {
        foreach (Type goalType in new[] { typeof(GoalFlyToPosition), typeof(GoalLand), typeof(GoalTakeoff) })
        {
            locomotor.CurrentMoveMode = Locomotor.Mode.None;
            var goal = (Goal)RuntimeHelpers.GetUninitializedObject(goalType);
            goal.entity = pilot;
            if (goal is CompositeGoal composite)
            {
                composite.Subgoals = new();
            }

            Assert.IsFalse(goal.HandleMessage(Says(Message.MessageTypes.Collapse)), $"{goalType.Name}: not consumed, GoalThink still reacts");
            Assert.AreEqual(Locomotor.Mode.Ballistic, locomotor.CurrentMoveMode, goalType.Name);
        }
    }

    [TestMethod]
    public void AHarderLandingDoesMoreDamageUpToALimit()
    {
        float referenceImpactSpeed = GameData.Instance.Constants.AircraftCrash.ReferenceImpactSpeed;
        Assert.AreEqual(0f, AircraftCrash.Severity(0f), "set down, not crashed");
        Assert.AreEqual(0.25f, AircraftCrash.Severity(0.5f * referenceImpactSpeed), 1e-6f);
        Assert.AreEqual(1f, AircraftCrash.Severity(referenceImpactSpeed), 1e-6f);
        Assert.AreEqual(2f, AircraftCrash.Severity(10f * referenceImpactSpeed), "capped");
    }

    [TestMethod]
    public void AFallingAircraftHitsNobodyOnTheWayDown()
    {
        // The arrows' collision responder hits with the missile's AttackType; a falling skimmer has
        // none, and a creature under it threw NullReferenceException.
        AircraftCrash.Start(skimmer);
        var responder = (CollisionResponder)RuntimeHelpers.GetUninitializedObject(typeof(CollisionResponder));
        responder.Parent = locomotor;
        var ballistic = new BallisticCollisionResponder(responder);
        var creature = NewEntity(9603);
        try
        {
            var under = (UWGame.SimSide.Collisions.Collidable<Entity>)RuntimeHelpers.GetUninitializedObject(typeof(UWGame.SimSide.Collisions.Collidable<Entity>));
            typeof(UWGame.SimSide.Collisions.Collidable<Entity>).GetField("parent", AnyInstance)!.SetValue(under, creature);
            ballistic.HandleSingleCollision(under);
        }
        finally
        {
            creature.RemoveIDEntry();
        }
    }
}
