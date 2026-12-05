using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Serialization;
using Microsoft.Xna.Framework;
using UWGame;
using UWGame.ClientSide;
using UWGame.ClientSide.Particles;
using UWGame.ClientSide.Renderables;
using UWGame.Control;
using UWGame.Control.Replays;
using UWGame.SimSide;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AllGameData;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Entities.Locomotors;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Systems;
using UWGame.SimSide.Vehicles;

namespace UnclaimedWorld.Test;

[TestClass]
[DoNotParallelize]
public sealed class AircraftSlidingTests
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private Sim? oldSim;
    private MapManager? oldMap;
    private Client? oldClient;
    private MapClient? oldMapUI;
    private Constants? oldConstants;
    private ParticleSystemType? oldDustType;
    private ParticleSystemType? oldRotorDustType;
    private ParticleSystem dustSystem = null!;
    private ParticleSystem rotorDustSystem = null!;
    private Entity aircraft = null!;
    private Locomotor locomotor = null!;
    private SlidingLocomotor sliding = null!;

    private static GameTime Step(double seconds) => new(TimeSpan.Zero, TimeSpan.FromSeconds(seconds));

    private static ParticleSystem CreateDustSystem(string key)
    {
        var type = new ParticleSystemType(key, 1)
        {
            EmitParticlesManually = true, IsAffectedByWind = false, MinNumParticles = 1, MaxNumParticles = 1,
            minLifetime = 1f, maxLifetime = 1f, minScale = 1f, maxScale = 1f
        };
        type.Initialize();
        GameData.Instance.AllParticleSystems[key] = type;
        var system = (ParticleSystem)RuntimeHelpers.GetUninitializedObject(typeof(ParticleSystem));
        system.ParticleSystemType = type;
        system.FreeParticles = new Queue<Particle>(Enumerable.Range(0, 20).Select(_ => new Particle()));
        typeof(ParticleSystem).GetField("AllEmitters", AnyInstance)!.SetValue(system, new SleepyUpdater<ParticleEmitter>());
        typeof(ParticleSystem).GetField("allEmittersForParticleUpdates", AnyInstance)!.SetValue(system, new List<ParticleEmitter>());
        The.Client.ParticleManager.ParticleSystems[type] = system;
        return system;
    }

    [TestInitialize]
    public void Setup()
    {
        oldSim = The.Sim;
        oldMap = The.Map;
        oldClient = The.Client;
        oldMapUI = The.MapUI;
        oldConstants = GameData.Instance.Constants;
        GameData.Instance.AllParticleSystems.TryGetValue("dust", out oldDustType);
        GameData.Instance.AllParticleSystems.TryGetValue("rotorWashDust", out oldRotorDustType);
        The.Sim = (Sim)RuntimeHelpers.GetUninitializedObject(typeof(Sim));
        typeof(Sim).GetField("gameplayRandomGenerator", AnyInstance)!.SetValue(The.Sim, new RandomGenerator(1, RandomGenerator.GeneratorType.Sim));
        var controller = (Controller)RuntimeHelpers.GetUninitializedObject(typeof(Controller));
        typeof(Controller).GetField("recorder", AnyInstance)!.SetValue(controller, new Recorder(controller));
        typeof(Controller).GetField("replayer", AnyInstance)!.SetValue(controller, new Replayer(null!, controller, null!));
        typeof(GameScreen).GetProperty("Controller")!.SetValue(The.Sim, controller);
        The.Map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
        The.Map.MaxWorldPos = new Vector3(143f, 143f, 1000f);
        The.Map.TileMap = Enumerable.Range(0, 3).Select(_ => Enumerable.Range(0, 3)
            .Select(_ => (TerrainTile)RuntimeHelpers.GetUninitializedObject(typeof(TerrainTile))).ToArray()).ToArray();
        The.MapUI = (MapClient)RuntimeHelpers.GetUninitializedObject(typeof(MapClient));
        The.MapUI.mapWindowWidth = The.MapUI.mapWindowHeight = 200;
        The.Client = (Client)RuntimeHelpers.GetUninitializedObject(typeof(Client));
        The.Client.ClientRandomGenerator = new RandomGenerator(1, RandomGenerator.GeneratorType.Client);
        typeof(Client).GetField("renderables", AnyInstance)!.SetValue(The.Client, new SleepyUpdater<Renderable>());
        The.Client.ParticleManager = new ParticleManager();
        GameData.Instance.Constants = new Constants();
        dustSystem = CreateDustSystem("dust");
        rotorDustSystem = CreateDustSystem("rotorWashDust");
        Entity.CreateLookupCollection();
        aircraft = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
        aircraft.Components = new();
        aircraft.DebugLog = new();
        typeof(Entity).GetField("id", AnyInstance)!.SetValue(aircraft, (EntityID)9801);
        typeof(Entity).GetProperty("EntityType")!.SetValue(aircraft, new EntityType("slide-test")
        {
            NonLivingType = new NonLivingType(),
            ContainerType = new VehicleContainerType { Aircraft = new AircraftType() },
            LocomotorType = new LocomotorType { SlidingLocomotorType = new SlidingLocomotorType { Friction = 0.5f, YawSpeed = 1f } }
        });
        aircraft.Renderable = (Renderable)RuntimeHelpers.GetUninitializedObject(typeof(Renderable));
        aircraft.Renderable.Entity = aircraft;
        typeof(GameObject).GetField("location", AnyInstance)!.SetValue(aircraft, (Vector3?)new Vector3(100f, 100f, 0f));
        typeof(Entity).GetField("mapPosition", AnyInstance)!.SetValue(aircraft, (Point?)new Point(2, 2));
        LookUp<Entity, EntityID>.Add(aircraft.EntityID, aircraft);
        var condition = (NonLivingEntity)RuntimeHelpers.GetUninitializedObject(typeof(NonLivingEntity));
        condition.Parent = aircraft;
        condition.Condition = 1f;
        condition.MaxCondition = 1f;
        aircraft.Components[typeof(NonLivingEntity)] = condition;
        var vehicle = (VehicleContainer)RuntimeHelpers.GetUninitializedObject(typeof(VehicleContainer));
        vehicle.Aircraft = new Aircraft();
        aircraft.Contains = vehicle;
        locomotor = (Locomotor)RuntimeHelpers.GetUninitializedObject(typeof(Locomotor));
        locomotor.Parent = aircraft;
        locomotor.BallisticLocomotor = new BallisticLocomotor(locomotor);
        sliding = new SlidingLocomotor(locomotor);
        locomotor.SlidingLocomotor = sliding;
        aircraft.Components[typeof(Locomotor)] = locomotor;
    }

    [TestCleanup]
    public void Cleanup()
    {
        aircraft.RemoveIDEntry();
        The.Sim = oldSim!;
        The.Map = oldMap!;
        The.Client = oldClient!;
        The.MapUI = oldMapUI!;
        GameData.Instance.Constants = oldConstants!;
        if (oldDustType == null)
            GameData.Instance.AllParticleSystems.Remove("dust");
        else
            GameData.Instance.AllParticleSystems["dust"] = oldDustType;
        if (oldRotorDustType == null)
            GameData.Instance.AllParticleSystems.Remove("rotorWashDust");
        else
            GameData.Instance.AllParticleSystems["rotorWashDust"] = oldRotorDustType;
    }

    private void SuddenStopAfter(float seconds) => typeof(SlidingLocomotor).GetField("timeToSuddenStop", AnyInstance)!.SetValue(sliding, seconds);

    [TestMethod]
    public void BallisticImpactStartsSlideOnlyAboveThreshold()
    {
        locomotor.BallisticLocomotor.Drop(new Vector3(20f, 0f, 0f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        Assert.AreEqual(20f, locomotor.MoveSpeed, 0.001f);
        Assert.AreEqual(102f, aircraft.PlaySiteLocation.X, 0.001f);

        locomotor.BallisticLocomotor.Drop(new Vector3(2f, 0f, 0f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);

        aircraft.EntityType.LocomotorType.SlidingLocomotorType = null;
        locomotor.BallisticLocomotor.Drop(new Vector3(20f, 0f, 0f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
    }

    [TestMethod]
    public void ImpactAndSlidingUseIndependentEmittersFromRotorWash()
    {
        var tile = The.Map.GetTile(aircraft.MapPosition!.Value);
        tile.Moisture = 0.25f;
        GoalTakeoff.AddSkimmerDust(aircraft);
        var rotor = aircraft.Renderable.ParticleEmitters.Single();
        Assert.AreSame(rotorDustSystem, rotor.System);
        Assert.AreEqual(19, rotorDustSystem.FreeParticleCount);
        Assert.AreEqual(20, dustSystem.FreeParticleCount);
        Assert.AreEqual(0.75f, rotor.Intensity, 0.001f);

        locomotor.BallisticLocomotor.Drop(new Vector3(20f, 0f, -20f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(19, dustSystem.FreeParticleCount);
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        var impact = tile.RenderablesOnTile.Single();
        Assert.AreNotSame(aircraft.Renderable, impact);
        var impactEmitter = impact.ParticleEmitters.Single();
        var impactParticles = (List<Particle>)typeof(ParticleEmitter).GetField("activeParticles", AnyInstance)!.GetValue(impactEmitter)!;
        Assert.AreEqual(aircraft.PlaySiteLocation.ToVector2(), impactParticles[0].Position);
        Assert.AreEqual(AircraftCrash.ImpactDustIntensity(20f, 0.75f), impactEmitter.Intensity, 0.0001f);

        SuddenStopAfter(100f);
        locomotor.UpdatePlaySite(Step(0.01));
        Assert.AreEqual(18, dustSystem.FreeParticleCount);
        var slideEmitter = aircraft.Renderable.ParticleEmitters.Single(e => e != rotor);
        Assert.AreSame(dustSystem, slideEmitter.System);
        var slideParticles = (List<Particle>)typeof(ParticleEmitter).GetField("activeParticles", AnyInstance)!.GetValue(slideEmitter)!;
        Assert.AreEqual(aircraft.PlaySiteLocation.ToVector2(), slideParticles[0].Position);
        float firstIntensity = slideEmitter.Intensity;
        Assert.AreEqual(0.75f, rotor.Intensity, 0.001f, "slide dust does not change rotor wash");
        locomotor.UpdatePlaySite(Step(0.01));
        Assert.IsLessThan(firstIntensity, slideEmitter.Intensity, "slower sliding disturbs less dust");
        Assert.AreEqual(18, dustSystem.FreeParticleCount, "sliding has its own cooldown");
        SuddenStopAfter(0.1f);
        typeof(Sim).GetProperty("TotalUnPausedGameTime")!.SetValue(The.Sim, TimeSpan.FromSeconds(0.6));
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(17, dustSystem.FreeParticleCount);
        Assert.AreEqual(aircraft.PlaySiteLocation.ToVector2(), slideParticles[1].Position);
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        locomotor.UpdatePlaySite(Step(1));
        Assert.AreEqual(17, dustSystem.FreeParticleCount, "dust stops when sliding ends");
    }

    [TestMethod]
    public void RotorDustDoesNotReuseAnExistingSlideEmitter()
    {
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
        SuddenStopAfter(100f);
        locomotor.UpdatePlaySite(Step(0.01));
        var slideEmitter = aircraft.Renderable.ParticleEmitters.Single();
        float intensity = slideEmitter.Intensity;
        GoalTakeoff.AddSkimmerDust(aircraft);
        Assert.HasCount(2, aircraft.Renderable.ParticleEmitters);
        Assert.AreEqual(intensity, slideEmitter.Intensity);
        Assert.AreSame(dustSystem, slideEmitter.System);
        Assert.AreSame(rotorDustSystem, aircraft.Renderable.ParticleEmitters.Single(e => e != slideEmitter).System);
        Assert.AreEqual(19, dustSystem.FreeParticleCount);
        Assert.AreEqual(19, rotorDustSystem.FreeParticleCount);
    }

    [TestMethod]
    public void ImpactWithoutSlidingEmitsDustButOffscreenImpactDoesNot()
    {
        locomotor.BallisticLocomotor.Drop(new Vector3(2f, 0f, -20f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.AreEqual(19, dustSystem.FreeParticleCount);

        The.MapUI.mapWindowWidth = The.MapUI.mapWindowHeight = 0;
        locomotor.BallisticLocomotor.Drop(new Vector3(2f, 0f, -20f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(19, dustSystem.FreeParticleCount);
    }

    [TestMethod]
    public void DustSystemsAreDistinctAndRoundTripThroughTheParticleTable()
    {
        var types = ParticlesLoader.Init();
        var dust = types.Single(t => t.KeyName == "dust");
        var rotor = types.Single(t => t.KeyName == "rotorWashDust");
        Assert.AreNotSame(dust, rotor);
        Assert.AreEqual(dust.TextureFilename, rotor.TextureFilename);
        Assert.AreEqual(dust.MaxNumParticles, rotor.MaxNumParticles);
        Assert.IsTrue(rotor.EmitParticlesManually);
        rotor.maxScale = 9f;
        Assert.AreEqual(3f, dust.maxScale);
        var serializer = new XmlSerializer(typeof(List<ParticleSystemType>));
        using var stream = new MemoryStream();
        serializer.Serialize(stream, types);
        stream.Position = 0;
        var loaded = (List<ParticleSystemType>)serializer.Deserialize(stream)!;
        var loadedDust = loaded.Single(t => t.KeyName == "dust");
        var loadedRotor = loaded.Single(t => t.KeyName == "rotorWashDust");
        loadedDust.Initialize();
        loadedRotor.Initialize();
        Assert.AreEqual(3f, loadedDust.maxScale);
        Assert.AreEqual(9f, loadedRotor.maxScale);
        Assert.IsTrue(loadedRotor.EmitParticlesManually);
        List<string>? errors = null;
        loadedDust.PostDataCompleteValidate(ref errors!);
        loadedRotor.PostDataCompleteValidate(ref errors!);
        Assert.IsNull(errors);
    }

    [TestMethod]
    public void DustIntensityDependsOnImpactEnergySlideWorkAndDryness()
    {
        Assert.AreEqual(0.25f, AircraftCrash.ImpactDustIntensity(60f, 1f), 0.0001f);
        Assert.AreEqual(1f, AircraftCrash.ImpactDustIntensity(240f, 1f), 0.0001f);
        Assert.AreEqual(0.125f, AircraftCrash.ImpactDustIntensity(60f, 0.5f), 0.0001f);
        Assert.AreEqual(0f, AircraftCrash.ImpactDustIntensity(0f, 1f));
        Assert.AreEqual(0.5f, AircraftCrash.SlidingDustIntensity(60f, 0.5f, 1f), 0.0001f);
        Assert.AreEqual(0.125f, AircraftCrash.SlidingDustIntensity(30f, 0.5f, 0.5f), 0.0001f);
        Assert.AreEqual(0f, AircraftCrash.SlidingDustIntensity(60f, 0.5f, 0f));
    }

    [TestMethod]
    public void ImpactPuffOutlivesAircraftRenderableAndIsCleanedUp()
    {
        locomotor.BallisticLocomotor.Drop(new Vector3(0f, 0f, -20f), 0);
        locomotor.UpdatePlaySite(Step(0.1));
        var tile = The.Map.GetTile(aircraft.MapPosition!.Value);
        var impact = tile.RenderablesOnTile.Single();
        aircraft.Renderable.Destroy();
        Assert.HasCount(1, impact.ParticleEmitters);
        Assert.AreEqual(19, dustSystem.FreeParticleCount);
        typeof(Sim).GetProperty("TotalUnPausedGameTime")!.SetValue(The.Sim, TimeSpan.FromSeconds(3));
        The.Client.ParticleManager.Update();
        Assert.IsEmpty(tile.RenderablesOnTile);
        Assert.IsEmpty(impact.ParticleEmitters);
        Assert.AreEqual(20, dustSystem.FreeParticleCount);
    }

    [TestMethod]
    public void NonAircraftBallisticImpactDoesNotEmitDust()
    {
        ((VehicleContainer)aircraft.Contains).Aircraft = null;
        locomotor.BallisticLocomotor.Drop(new Vector3(2f, 0f, 0f), 0);
        locomotor.BallisticLocomotor.MoveTowardsLocation(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.AreEqual(20, dustSystem.FreeParticleCount);
        Assert.IsNull(aircraft.Renderable.ParticleEmitters);
    }

    [TestMethod]
    public void StartMovingInitializesSlideAndRejectsMismatchedArguments()
    {
        locomotor.SlidingLocomotor = null;
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(12f, 16f));
        Assert.IsNotNull(locomotor.SlidingLocomotor);
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        Assert.AreEqual(20f, locomotor.MoveSpeed, 0.001f);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => locomotor.StartMoving(Locomotor.Mode.Ballistic, Vector2.One));
        Assert.ThrowsExactly<ArgumentException>(() => locomotor.StartMoving(Locomotor.Mode.Sliding, Vector3.Zero, 0f, 0f, null, default, null!, null, null!));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => locomotor.StartMoving(Locomotor.Mode.Sliding, Vector2.Zero));
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        Assert.AreEqual(20f, locomotor.MoveSpeed, 0.001f);
        aircraft.EntityType.LocomotorType.SlidingLocomotorType = null;
        Assert.ThrowsExactly<InvalidOperationException>(() => locomotor.StartMoving(Locomotor.Mode.Sliding, Vector2.One));
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
    }

    [TestMethod]
    public void SlideMovesAndRotatesThenStopsFromFrictionWithoutATarget()
    {
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
        SuddenStopAfter(100f);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        Assert.AreEqual(100f + 2f - 0.5f * 0.5f * GameData.Instance.Constants.Physics.GravityInWorldCoordinateUnits * 0.01f, aircraft.PlaySiteLocation.X, 0.001f);
        Assert.IsGreaterThan(0f, Math.Abs(aircraft.Rotation));
        locomotor.UpdatePlaySite(Step(1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.AreEqual(0f, locomotor.MoveSpeed);
        Assert.AreEqual(100f + 400f / GameData.Instance.Constants.Physics.GravityInWorldCoordinateUnits, aircraft.PlaySiteLocation.X, 0.01f);
    }

    [TestMethod]
    public void SuddenStopOccursAtScheduledTimeAndAddsAbruptYaw()
    {
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
        SuddenStopAfter(0.1f);
        locomotor.UpdatePlaySite(Step(1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.AreEqual(0f, locomotor.MoveSpeed);
        Assert.IsGreaterThan(GameData.Instance.Constants.AircraftCrash.SuddenStopYaw, Math.Abs(aircraft.Rotation));
        Assert.IsLessThan(102f, aircraft.PlaySiteLocation.X);
    }

    [TestMethod]
    public void RandomStopsAreSometimesScheduledBeforeNaturalRest()
    {
        float naturalDuration = 20f / (0.5f * GameData.Instance.Constants.Physics.GravityInWorldCoordinateUnits);
        var field = typeof(SlidingLocomotor).GetField("timeToSuddenStop", AnyInstance)!;
        int early = 0, natural = 0;
        for (int i = 0; i < 200; i++)
        {
            locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
            if ((float)field.GetValue(sliding)! < naturalDuration) early++; else natural++;
        }
        Assert.IsGreaterThan(0, early);
        Assert.IsGreaterThan(0, natural);
    }

    [TestMethod]
    public void SlideStopsAtMapEdgeAndTurnsAbruptly()
    {
        The.Map.MaxWorldPos = new Vector3(101f, 143f, 1000f);
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
        SuddenStopAfter(100f);
        locomotor.UpdatePlaySite(Step(0.2));
        Assert.AreEqual(101f, aircraft.PlaySiteLocation.X, 0.001f);
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.IsGreaterThan(GameData.Instance.Constants.AircraftCrash.SuddenStopYaw, Math.Abs(aircraft.Rotation));
    }

    [TestMethod]
    public void SlideStateRoundTripsThroughSnapshot()
    {
        locomotor.StartMoving(Locomotor.Mode.Sliding, new Vector2(20f, 0f));
        SuddenStopAfter(0.2f);
        using var stream = new MemoryStream();
        var sn = new Snapshotter { mode = Snapshotter.Mode.Save };
        typeof(Snapshotter).GetField("m_writer", AnyInstance)!.SetValue(sn, new BinaryWriter(stream));
        sn.DoISnapshot(locomotor, verifyField: false);
        stream.Position = 0;
        sn.mode = Snapshotter.Mode.Load;
        typeof(Snapshotter).GetField("m_reader", AnyInstance)!.SetValue(sn, new BinaryReader(stream));
        bool wasSnapshotting = Snapshotter.IsSnapshotting;
        Locomotor restored;
        try
        {
            Snapshotter.IsSnapshotting = true;
            restored = (Locomotor)sn.DoISnapshot<Locomotor>(null!, verifyField: false);
        }
        finally
        {
            Snapshotter.IsSnapshotting = wasSnapshotting;
        }
        restored.LoadPostProcess(sn);
        aircraft.Components[typeof(Locomotor)] = restored;
        locomotor = restored;
        Assert.AreSame(locomotor, locomotor.SlidingLocomotor.Parent);
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.Sliding, locomotor.CurrentMoveMode);
        locomotor.UpdatePlaySite(Step(0.1));
        Assert.AreEqual(Locomotor.Mode.None, locomotor.CurrentMoveMode);
        Assert.IsGreaterThan(GameData.Instance.Constants.AircraftCrash.SuddenStopYaw, Math.Abs(aircraft.Rotation));
    }
}
