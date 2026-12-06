using System.Reflection;
using System.Runtime.CompilerServices;
using UWGame;
using UWGame.Control;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Body;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Items;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class AircraftCrashImpactTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private Sim? oldSim;
    private Constants? oldConstants;
    private Entity aircraft = null!;
    private Entity firstPart = null!;
    private Entity secondPart = null!;

    private static Entity NewEntity(long id)
    {
        var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        entity.Components = new();
        entity.DebugLog = new();
        typeof(Entity).GetField("id", AnyInstance)!.SetValue(entity, (EntityID)id);
        typeof(Entity).GetProperty("EntityType")!.SetValue(entity, new EntityType("crash-test") { NonLivingType = new NonLivingType() });
        return entity;
    }

    private static void AddCondition(Entity entity, float condition)
    {
        var nonLiving = (NonLivingEntity)RuntimeHelpers.GetUninitializedObject(typeof(NonLivingEntity));
        nonLiving.Parent = entity;
        nonLiving.MaxCondition = 1f;
        nonLiving.Condition = condition;
        entity.Components[typeof(NonLivingEntity)] = nonLiving;
    }

    private static void AddBody(Entity entity, Body body)
    {
        var component = (BodyComponent)RuntimeHelpers.GetUninitializedObject(typeof(BodyComponent));
        component.Parent = entity;
        component.Body = body;
        entity.Components[typeof(BodyComponent)] = component;
    }

    [TestInitialize]
    public void Setup()
    {
        oldSim = The.Sim;
        oldConstants = GameData.Instance.Constants;
        GameData.Instance.Constants = new Constants();
        The.Sim = (Sim)RuntimeHelpers.GetUninitializedObject(typeof(Sim));
        typeof(Sim).GetField("gameplayRandomGenerator", AnyInstance)!.SetValue(The.Sim, new RandomGenerator(1, RandomGenerator.GeneratorType.Sim));
        var controller = (Controller)RuntimeHelpers.GetUninitializedObject(typeof(Controller));
        typeof(Controller).GetField("recorder", AnyInstance)!.SetValue(controller, new Recorder(controller));
        typeof(Controller).GetField("replayer", AnyInstance)!.SetValue(controller, new Replayer(null!, controller, null!));
        typeof(GameScreen).GetProperty("Controller")!.SetValue(The.Sim, controller);
        Entity.CreateLookupCollection();
        aircraft = NewEntity(9701);
        firstPart = NewEntity(9702);
        secondPart = NewEntity(9703);
        AddCondition(aircraft, 1f);
        AddCondition(firstPart, 1f);
        AddCondition(secondPart, 1f);
        aircraft.Parts = new List<Entity> { firstPart, secondPart };
        firstPart.PartOf = aircraft;
        secondPart.PartOf = aircraft;
    }

    [TestCleanup]
    public void Cleanup()
    {
        The.Sim = oldSim!;
        GameData.Instance.Constants = oldConstants!;
    }

    [TestMethod]
    public void ImpactGUsesStoppingDistanceAndRealWorldGravity()
    {
        Assert.AreEqual(0f, AircraftCrash.ImpactGForce(-10f));
        Assert.AreEqual(0f, AircraftCrash.ImpactGForce(0f));
        Assert.AreEqual(7.76f, AircraftCrash.ImpactGForce(120f), 0.02f);
        Assert.AreEqual(4f * AircraftCrash.ImpactGForce(60f), AircraftCrash.ImpactGForce(120f), 0.001f);
        Assert.AreEqual(0.25f, AircraftCrash.Severity(60f), 0.001f);
        Assert.AreEqual(1f, AircraftCrash.Severity(120f), 0.001f);
        Assert.AreEqual(2f, AircraftCrash.Severity(1200f), 0.001f);
    }

    [TestMethod]
    public void ImpactIndependentlyDamagesAircraftPartsAndIntegrity()
    {
        AircraftCrash.Impact(aircraft, 60f);

        Assert.IsLessThan(1f, firstPart.NonLivingEntity.Condition);
        Assert.IsLessThan(1f, secondPart.NonLivingEntity.Condition);
        Assert.AreNotEqual(firstPart.NonLivingEntity.Condition, secondPart.NonLivingEntity.Condition);
        Assert.IsLessThan(1f, aircraft.NonLivingEntity.Integrity!.Value);
        Assert.IsLessThan(1f, aircraft.NonLivingEntity.Condition);
    }

    [TestMethod]
    public void ZeroSpeedDoesNotDamageAircraft()
    {
        AircraftCrash.Impact(aircraft, 0f);
        Assert.AreEqual(1f, firstPart.NonLivingEntity.Condition);
        Assert.AreEqual(1f, secondPart.NonLivingEntity.Condition);
        Assert.IsNull(aircraft.NonLivingEntity.Integrity);
    }

    [TestMethod]
    public void ImpactAddsSmallIndependentPitchAndRollChanges()
    {
        var vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        aircraft.Contains = vehicle;
        const float initialPitch = 0.2f;
        const float initialRoll = -0.3f;
        float maxChange = MathF.PI / 36f;
        bool pitchPositive = false, pitchNegative = false, rollPositive = false, rollNegative = false;
        bool differentChanges = false;

        for (int i = 0; i < 100; i++)
        {
            vehicle.Pitch = initialPitch;
            vehicle.Roll = initialRoll;
            firstPart.NonLivingEntity.Condition = 100f;
            secondPart.NonLivingEntity.Condition = 100f;
            AircraftCrash.Impact(aircraft, 60f);
            float pitchChange = vehicle.Pitch - initialPitch;
            float rollChange = vehicle.Roll - initialRoll;
            Assert.IsLessThanOrEqualTo(maxChange + 0.000001f, MathF.Abs(pitchChange));
            Assert.IsLessThanOrEqualTo(maxChange + 0.000001f, MathF.Abs(rollChange));
            pitchPositive |= pitchChange > 0f;
            pitchNegative |= pitchChange < 0f;
            rollPositive |= rollChange > 0f;
            rollNegative |= rollChange < 0f;
            differentChanges |= MathF.Abs(pitchChange - rollChange) > 0.0001f;
        }

        Assert.IsTrue(pitchPositive && pitchNegative && rollPositive && rollNegative);
        Assert.IsTrue(differentChanges);
        vehicle.Pitch = initialPitch;
        vehicle.Roll = initialRoll;
        AircraftCrash.Impact(aircraft, 0f);
        Assert.AreEqual(initialPitch, vehicle.Pitch);
        Assert.AreEqual(initialRoll, vehicle.Roll);
    }

    [TestMethod]
    public void VehicleOrientationSurvivesSnapshotRoundTrip()
    {
        var vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        vehicle.Parent = aircraft;
        vehicle.Passengers = new List<Entity>();
        vehicle.Pitch = 0.12f;
        vehicle.Roll = -0.07f;
        using var stream = new MemoryStream();
        var writer = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(writer, new BinaryWriter(stream));
        vehicle.DoSnapshot(writer);

        stream.Position = 0;
        var reader = new Snapshotter { mode = Snapshotter.Mode.Load };
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(reader, new BinaryReader(stream));
        var loaded = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        loaded.DoSnapshot(reader);

        Assert.AreEqual(stream.Length, stream.Position);
        Assert.AreEqual(vehicle.Pitch, loaded.Pitch);
        Assert.AreEqual(vehicle.Roll, loaded.Roll);
    }

    [TestMethod]
    public void OccupantsCanBeInjuredOrUnscathedAndCargoTakesDamage()
    {
        var passenger = NewEntity(9704);
        var body = new Body(passenger) { MaxHitpoints = 100f, GlobalHitpoints = 100f };
        var part = new BiologicalBodyPart(new BiologicalBodyPartType { Name = "torso", ToHitProfileFront = 1f }, body)
        {
            Hitpoints = 100f,
            MaxHitpoints = 100f
        };
        body.BodyParts.Add(part);
        AddBody(passenger, body);
        var cargo = NewEntity(9705);
        AddCondition(cargo, 100f);
        cargo.Components[typeof(Item)] = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
        var container = new TestContainer(aircraft, passenger, cargo);
        aircraft.Contains = container;
        int injured = 0;
        int unscathed = 0;
        for (int i = 0; i < 100; i++)
        {
            firstPart.NonLivingEntity.Condition = 100f;
            secondPart.NonLivingEntity.Condition = 100f;
            part.Hitpoints = 100f;
            body.GlobalHitpoints = 100f;
            AircraftCrash.Impact(aircraft, 100f); // below the ejection threshold
            if (part.Hitpoints < 100f) injured++; else unscathed++;
        }
        Assert.IsGreaterThan(0, injured);
        Assert.IsGreaterThan(0, unscathed);
        Assert.IsLessThan(100f, cargo.NonLivingEntity.Condition);
        Assert.HasCount(2, container.Contents);
    }

    [TestMethod]
    public void HardImpactsCanEjectOccupantsAndCargoIndependently()
    {
        var passenger = NewEntity(9704);
        passenger.IsDead = true;
        AddBody(passenger, new Body(passenger));
        var cargo = NewEntity(9705);
        AddCondition(cargo, 100f);
        cargo.Components[typeof(Item)] = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
        var container = new TestContainer(aircraft);
        aircraft.Contains = container;
        bool passengerEjected = false, passengerStayed = false, cargoEjected = false, cargoStayed = false;
        for (int i = 0; i < 100; i++)
        {
            firstPart.NonLivingEntity.Condition = 100f;
            secondPart.NonLivingEntity.Condition = 100f;
            container.Contents.Clear();
            container.Contents.AddRange(new[] { passenger, cargo });
            typeof(Entity).GetField("containedBy", AnyInstance)!.SetValue(passenger, (EntityID?)aircraft.EntityID);
            typeof(Entity).GetField("containedBy", AnyInstance)!.SetValue(cargo, (EntityID?)aircraft.EntityID);
            AircraftCrash.Impact(aircraft, 200f);
            passengerEjected |= passenger.ContainedBy == null;
            passengerStayed |= passenger.ContainedBy != null;
            cargoEjected |= cargo.ContainedBy == null;
            cargoStayed |= cargo.ContainedBy != null;
        }
        Assert.IsTrue(passengerEjected && passengerStayed);
        Assert.IsTrue(cargoEjected && cargoStayed);
    }

    [TestMethod]
    public void EjectedDriverIsRemovedFromTheActualVehicleSeat()
    {
        PassengerOrCargoSlot.CreateLookupCollection();
        var seatType = new PassengerOrCargoSlotType { PassengerSlotType = new PassengerSlotType { IsDriversSeat = true } };
        var type = new VehicleContainerType { PassengerOrCargoSlotTypes = new[] { seatType } };
        type.Initialize();
        type.ItemStorageType = new ItemStorageType();
        aircraft.EntityType.ContainerType = type;
        var vehicle = new VehicleContainer(aircraft);
        aircraft.Contains = vehicle;
        var seat = vehicle.Slots.Single();
        var driver = NewEntity(9704);
        driver.IsDead = true;
        AddBody(driver, new Body(driver));
        LookUp<Entity, EntityID>.Add(driver.EntityID, driver);
        try
        {
            var board = typeof(VehicleContainer).GetMethods(AnyInstance)
                .Single(method => method.Name == "AddToContainList" && method.GetParameters().Length == 10);
            Assert.AreEqual(true, board.Invoke(vehicle, new object?[] { driver, null, null, null, false, false, false, null, seat, true }));
            typeof(Entity).GetField("containedBy", AnyInstance)!.SetValue(driver, (EntityID?)aircraft.EntityID);
            firstPart.NonLivingEntity.Condition = 100f;
            secondPart.NonLivingEntity.Condition = 100f;

            AircraftCrash.Impact(aircraft, 200f);

            Assert.IsNull(driver.ContainedBy);
            Assert.IsNull(driver.DrivingVehicle);
            Assert.IsNull(vehicle.DrivenBy);
            Assert.IsNull(seat.DriversSlot.Driver);
            Assert.AreEqual(0, vehicle.GetNoOfAgentsInside());
        }
        finally
        {
            driver.RemoveIDEntry();
            seat.Destroy();
        }
    }

    private sealed class TestContainer : Container
    {
        public List<Entity> Contents { get; }
        public TestContainer(Entity parent, params Entity[] contents) : base(parent) => Contents = new(contents);
        public override void IterateContained(Action<Entity> action) => Contents.ForEach(action);
        public override bool Contains(EntityID id) => Contents.Any(e => e.EntityID == id);
        public override List<Entity> GetContainedItemsList(Predicate<Entity> rule) => Contents.FindAll(rule);
        public override void Destroy() => Contents.Clear();
        public override void SwitchEntities(Entity entityToRemove, Entity exchangeWithEntity, bool ignoreCapacity = false) => throw new NotSupportedException();
        protected override bool RemoveFromContain(Entity entity, List<PassengerOrCargoSlot> slotsToUse = null!) => Contents.Remove(entity);
        protected override bool AddToContainList(Entity entity, StorageCompartment? compartment = null, StorageCondition placeInStorage = null!,
            List<PassengerOrCargoSlot> slotsToUse = null!, bool ignoreCapacity = false, bool replenish = false,
            bool isProductionOutput = false, UpgradeCategory upgradeCategory = null!) => throw new NotSupportedException();
    }
}
