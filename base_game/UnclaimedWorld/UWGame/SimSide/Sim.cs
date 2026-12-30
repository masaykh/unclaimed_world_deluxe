#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using GameStateManagement;
using Kensei.Dev;
using Microsoft.Xna.Framework;
using UWGame.ClientSide.Feedback;
using UWGame.ClientSide.Interface;
using UWGame.ClientSide.Interface.BuyAndSell;
using UWGame.ClientSide.Interface.Inventory;
using UWGame.ClientSide.Interface.Ledger;
using UWGame.ClientSide.Interface.Overlays;
using UWGame.ClientSide.Interface.Tasks;
using UWGame.ClientSide.Log;
using UWGame.ClientSide.Particles;
using UWGame.ClientSide.Renderables;
using UWGame.Control;
using UWGame.Control.Commands;
using UWGame.Control.Replays;
using UWGame.SimSide.AI;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AI.Needs;
using UWGame.SimSide.AI.Pathfinding;
using UWGame.SimSide.AllGameData;
using UWGame.SimSide.AllGameData.Scenarios;
using UWGame.SimSide.Allegiances;
using UWGame.SimSide.Collisions;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Biological;
using UWGame.SimSide.Entities.Body;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Owners;
using UWGame.SimSide.Entities.Substances;
using UWGame.SimSide.Expeditions;
using UWGame.SimSide.GatheringSites;
using UWGame.SimSide.InGameEvents;
using UWGame.SimSide.InGameEvents.Actions;
using UWGame.SimSide.Items;
using UWGame.SimSide.Jobs;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Overland;
using UWGame.SimSide.Overland.Locations;
using UWGame.SimSide.Overland.Missions;
using UWGame.SimSide.Overland.Missions.Templates;
using UWGame.SimSide.Processes;
using UWGame.SimSide.Resources;
using UWGame.SimSide.Scenarios;
using UWGame.SimSide.SimEffects;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Systems;
using UWGame.SimSide.Systems.TimeSlicing;
using UWGame.SimSide.Systems.Triggers;
using UWGame.SimSide.Trees;
using UWGame.SimSide.Vegetation;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide;

/// <summary>should someday encompass all the Sim side classes and manages thier updates and such
/// It includes the Map 
/// The entities
/// anything that evaluates
/// jobs
/// AI
/// anything that thinks
/// Client side objects are freely accessible and writable from classes on SimSide. SimSide classes are responsible for constructing and monitoring client classes, and ensuring they really exist. Client class is still responsible for giving client classes an update timeslice.    
/// 
///if the gameclient is missing or disabled, the simulation
// will operate unaltered. This is called playing "headless"
// Renderable gets updated in a separate block in the game main loop, after the simulation tick
// also, the refresh rate of the client (Renderables...) may be different from the simulation
// Entities and their components are considered SIMULATION side, and Renderable types are CLIENT side
// These should always stay decoupled. Simulation is read-only to the client, and client is write-only to simulation
// MLo
/// </summary>
public class Sim : GameScreen, ISnapshot
{
	public enum SerializeMode
	{
		WriteAndRead,
		NoSerialize,
		Read
	}

	public enum PersonSex
	{
		Male,
		Female
	}

	public enum DayPhases : ulong
	{
		Work,
		Leisure,
		Sleep
	}

	public enum EngineMode
	{
		Game,
		Edit
	}

	private enum QUEUESTATE
	{
		BEGIN,
		LOAD_BASE_DATA,
		LOAD_SCENARIO_DATA,
		LOAD_MAP_DATA,
		LOAD_MOD_DATA,
		Initialize,
		PostDataCompleteInitialize,
		CREATE_META_DATA,
		INIT_CONSTANTS,
		EVERYTHING_ELSE,
		DONE,
		WRITESCENARIOS
	}

	public class FileOpenException : Exception
	{
		public FileOpenException(string message, Exception innerException)
			: base(message, innerException)
		{
		}
	}

	private enum LoadSaveGameProgressFlag
	{
		NotStarted,
		Ongoing,
		Done
	}

	private class LoadSavedGameParams
	{
		public string LoadFilePath;
	}

	public enum StartGameMode
	{
		Edit,
		DebugNewGame,
		DebugLoadSaved,
		ScenarioNewGame,
		ScenarioLoadSaved
	}

	public enum WaitingFor
	{
		Regions,
		Path
	}

	private Speeds speed = Speeds.Normal;

	public bool IsGameOver;

	public static SerializeMode CurrentSerializeMode = SerializeMode.NoSerialize;

	public TriggerSystem TriggerSystem;

	public Dictionary<EntityID, Tuple<WaitingFor, double>> WaitingAgents = new Dictionary<EntityID, Tuple<WaitingFor, double>>();

	public DateAndTime DateAndTime;

	public const int HasNoLimitValue = -1;

    /// <summary>
    /// move these to Site???
    /// </summary>    
    public List<EntityID> AllStructures = new List<EntityID>();

	public List<EntityID> AllTerrainEntities = new List<EntityID>();

	public List<string> DebugAttackLog = new List<string>();

    /// <summary>
    /// these values are saved for debugging purposes, nothing else...
    /// </summary>
    public Dictionary<ResourceType, Tuple<NoiseParams, SimplexNoise>> ResourceNoiseSeeds;

    /// <summary>
    /// The site for the local map. a cached reference to the single Site in World that has IsPlaySite set to true
    /// </summary>
    public Site PlaySite;

	private SiteID snapshotPlaySite;

    /// <summary>
    /// The currently simulated world.
    /// </summary>
    public World World;

	public Dictionary<ProcessJob, List<GoalDoProduceAtomic>> ProductionJobsRequiringEnergy = new Dictionary<ProcessJob, List<GoalDoProduceAtomic>>();

	public CycleManager CycleManager;

    /// <summary>
    /// this should do everything, playsite and othersite, agents, degrading etc.
    /// </summary>
    private SleepyUpdater<Entity> entities;

    /// <summary>
    /// holds non-sleeping entities when snapshotting
    /// </summary>
    private List<EntityID> snapshotEntities;

	private static Collections CollectionOfCollections = new Collections();

	public const double SleepPhaseStarts = 0.923;

	public const double WorkPhaseStarts = 0.23;

	public const double LeisurePhaseStarts = 0.615;

    /// <summary>
    /// Who are currently attacking this entity?
    /// use this list to disperse/find spots for attackers...
    /// 
    /// This list does not belong in Entity, because it does not depend on the entity being still alive.
    /// It also does not belong in MemoryFact, since it is shared by all allegiances.
    /// </summary> 
    public Dictionary<EntityID, Dictionary<EntityID, Vector3>> MeleeAttackers = new Dictionary<EntityID, Dictionary<EntityID, Vector3>>();

	public EngineMode Mode;

	public StartGameParams StartGameParams;

	public StartGameMode startGameMode;

	private List<EntityID> snapshotCollisionManagerList;

	private List<Pair<EntityID, Vector2>> snapshotAgentQuadTree;

	public const int FoodStockSize = 2;

	private Regulator performanceRegulator;

	public GameTime GameTime = new GameTime();

	// NEW: scoped to this run; pending debug commands are not part of a save game.
	internal readonly DebugScenarioCommandQueue DebugScenarioCommands = new DebugScenarioCommandQueue();

	private TimeSpan totalUnPausedGameTime;

	private TimeSpan elapsedTime = TimeSpan.Zero;

	private int entityCounter;

	private RandomGenerator gameplayRandomGenerator;

	private Vector2? snapshotMapWindowWorldPosition;

	private List<EventDialogData> snapshotEvents;

	private OverlaySettings snapshotOverlaySettings;

	private InventorySettings snapshotInventorySettings;

	private TaskSettings snapshotTaskSettings;

	private BuySellPanelSettings snapshotBuySettings;

	private BuySellPanelSettings snapshotSellSettings;

	private FoodProductionSettings snapshotFoodProductionSettings;

	private ProductionSettings snapshotProductionSettings;

	private KillsSettings snapshotKillsSettings;

	private NutrientSheetSettings snapshotNutrientSheetSettings;

	private BaseDataLoader baseDataLoader;

	private DataLoader scenarioDataLoader;

    /// <summary>       
    /// data priority: base data - mods - map - scenario 
    /// load base data first, then mods, then map, then scenario - overwrite keys/delete them
    /// </summary>
    /// <returns></returns>
    private QUEUESTATE queueState;

    /// <summary>
    /// Remeber that the Sim instance with this reference is replaced during load
    /// </summary>
    private Thread loadSaveGameThread;

	private LoadSaveGameProgressFlag loadSaveGameProgressFlag;

    /// <summary>
    /// needs to be static since Sim is exchanged
    /// 
    /// is set true in case of exceptions too.
    /// </summary>
    public static bool LoadIsFinished = false;

	public static Exception LoadException = null;

    /// <summary>
    /// when changes are made to the fields that should be snapshotted, such as type changes, addition or removal of fields, increase this version number!
	/// Note: For new feature development (such as vehicles) it will be decided beforehand if it should be backwards compatible with older save files.
	/// Vehicle feature is not backwards compatible.
    /// </summary>
    private Snapshotter.Version version = Snapshotter.Version.Original;

	public int beginRunProgress;

	private int geoLayoutEntityProgress;

	private int placeGeoLayoutProgress;
	public const int ProgressAfterSaveLoad = 4;

	private List<string> startGameActionLog = new List<string>();

	private List<string> startGamePopulationSpawnLog = new List<string>();

	private List<EventActionType> sortedStartGameEventActions;

	private int startGameEventActionsProgress;

	public bool IsInNormalGameLoop;

	public Speeds Speed => speed;

	public bool IsPaused => speed == Speeds.Pause;

	private float GameSpeed => speed switch
	{
		Speeds.Normal => 1f, 
		Speeds.TwiceNormal => 2f, 
		Speeds.FourTimesNormal => 4f, 
		_ => 1f, 
	};

	public TimeSpan TotalUnPausedGameTime
	{
		get
		{
			return totalUnPausedGameTime;
		}
		private set
		{
			totalUnPausedGameTime = value;
			TotalUnPausedGameTimeInSeconds = totalUnPausedGameTime.TotalSeconds;
		}
	}

    /// <summary>
    /// a cached conversion from ticks to seconds
    /// gets persisted in save games
    /// 
    /// does it cause problems to use this for Client stuff too..???
    /// </summary>
    public double TotalUnPausedGameTimeInSeconds { get; private set; }

	public RandomGenerator GameplayRandomGenerator => gameplayRandomGenerator;

	public bool IsSnapshotted { get; set; }

	public static void AddLookupCollectible(Type t, ILookUpCollectible collection)
	{
        // don't call this from a static ctor.           
        // add all static col instances explicitly when starting a new game instead of lazily via static ctors
        // still snapshot the col? yes. then the col of cols will always be complete

        if (!CollectionOfCollections.ContainsKey(t))
		{
			CollectionOfCollections.Add(t, collection);
		}
	}

	public Sim(Controller screenManager, StartGameParams startGameParams, int? randomSeed)
	{
		base.Controller = screenManager;
		StartGameParams = startGameParams;
		base.TransitionOnTime = TimeSpan.FromSeconds(1.5);
		base.TransitionOffTime = TimeSpan.FromSeconds(0.5); // if transition time is 0, The.Sim is destroyed immediately when clicking OK on the last modal dialog. Then Client must check Sim to avoid crashing while finishing its update.
        The.Sim = this;

        // IMPORTANT!
        // all the rest of the construction is now done in QueueSimInit, below
        // -MLo
        if (randomSeed.HasValue)
		{
			gameplayRandomGenerator = new RandomGenerator(randomSeed.Value, RandomGenerator.GeneratorType.Sim);
		}
		else
		{
			gameplayRandomGenerator = new RandomGenerator(RandomGenerator.GeneratorType.Sim);
		}

        // do this before loading game data types
        CreateLookupCollections();
	}

	private void CreateRegulators()
	{
		performanceRegulator = new Regulator(gameplayRandomGenerator, 0.3, "Sim");
	}

	public bool QueueGameDataAndSimInit()
	{
		Scenario scenario = StartGameParams?.StartScenarioParams?.Scenario;
		switch (queueState)
		{
			case QUEUESTATE.BEGIN:
				baseDataLoader = new BaseDataLoader();
				if (scenario != null)
				{
					scenarioDataLoader = AllScenarioLoader.GetScenarioDataLoader(scenario);
				}
				queueState = QUEUESTATE.LOAD_BASE_DATA;
				break;
			case QUEUESTATE.LOAD_BASE_DATA:
				if (baseDataLoader.QueueInitGameData(scenario))
				{
					The.LoadScreen.Progress("Load scenario data...", 200);
					queueState = QUEUESTATE.LOAD_SCENARIO_DATA;
				}
				break;
			// add MODS here

			case QUEUESTATE.LOAD_SCENARIO_DATA: // load any scenario-specific entity types, events etc. In case of conflicts, they will override the previously defined types.
                {
					bool flag = false;
					if (scenarioDataLoader != null)
					{
						if (scenarioDataLoader.QueueInitGameData(scenario))
						{
							flag = true;
						}
					}
					else
					{
						flag = true;
					}
					if (flag)
					{
						The.LoadScreen.Progress("PostDataCompleteInitialize...", 1015);
						queueState = QUEUESTATE.PostDataCompleteInitialize;
					}
					break;
				}
			case QUEUESTATE.PostDataCompleteInitialize:

                // here we want to do a second pass and call Initialize + PostInitializeValidate after all collections are complete.

                GameData.Instance.PostDataCompleteInitialize();
				The.LoadScreen.Progress("Replace data placeholders...", 1015);
				if (CurrentSerializeMode == SerializeMode.WriteAndRead)
				{
					The.LoadScreen.Progress("Write scenarios...", 3015);
					queueState = QUEUESTATE.WRITESCENARIOS;
				}
				else
				{
					The.LoadScreen.Progress("More SimInit stuff...", 50);
					queueState = QUEUESTATE.EVERYTHING_ELSE;
				}
				break;

			case QUEUESTATE.WRITESCENARIOS:
				if (CurrentSerializeMode == SerializeMode.WriteAndRead)
				{
					RGScenarioLoader.Serialize();
				}
				The.LoadScreen.Progress("More SimInit stuff...", 50);
				queueState = QUEUESTATE.EVERYTHING_ELSE;
				break;

			case QUEUESTATE.EVERYTHING_ELSE:
				DateAndTime = new DateAndTime();
				TriggerSystem = new TriggerSystem();
				Locale.Init();
				The.Map = new MapManager();
				CycleManager = new CycleManager();
				InitEntityUpdater();
				CreateRegulators();
				queueState = QUEUESTATE.DONE;
				break;

			case QUEUESTATE.DONE:
                // set progress variable back so it will be ready for the next time we load/restart:
                queueState = QUEUESTATE.BEGIN;
				return true;
		}
		return false;
	}

	public override void Init()
	{
		base.Init();
		The.Map.Init();
	}

	public void DoSave(string fullFilePath)
	{
		SnapshotHeader header = new SnapshotHeader(StartGameParams);
		FileStream stream;
		try
		{
			stream = File.Open(fullFilePath, FileMode.Create);
		}
		catch (Exception ex)
		{
			throw new FileOpenException(ex.Message, ex);
		}
		using BinaryWriter writer = new BinaryWriter(new BufferedStream(new GZipStream(stream, CompressionMode.Compress), 65536));
		The.Snapshotter.Save(writer, header, verifyCompleteness: true, snapShotHeader: true, snapShotBody: true);
	}

    /// <summary>
    /// can be polled by main thread to see if the worker is finished.
    /// 
    /// Sim progress variables are replaced together with the Sim instance!
    /// 
    /// Client will never see the thread finish..? Since the dialog will have been replaced, it will not receive any Updates while hidden
    /// </summary>
    /// <param name="fullFilePath"></param>
    /// <returns></returns>
    public bool LoadSavedGame(string fullFilePath)
	{
		if (loadSaveGameProgressFlag == LoadSaveGameProgressFlag.NotStarted)
		{
			loadSaveGameThread = new Thread(LoadSavedGameInThread);
			loadSaveGameThread.IsBackground = true;
			loadSaveGameProgressFlag = LoadSaveGameProgressFlag.Ongoing;
			LoadIsFinished = false;
			loadSaveGameThread.Priority = ThreadPriority.AboveNormal;
			loadSaveGameThread.Start(new LoadSavedGameParams
			{
				LoadFilePath = fullFilePath
			});
		}
		else if (LoadIsFinished)
        {
			// only the progress screen will enter this code, not the save/load dialog

            if (loadSaveGameThread != null && loadSaveGameThread.IsAlive && Thread.CurrentThread != loadSaveGameThread)
			{
				loadSaveGameThread.Join();
			}
			loadSaveGameProgressFlag = LoadSaveGameProgressFlag.Done;
			if (LoadException != null)
			{
				throw LoadException;
			}
		}
		return false;
	}

	private static void LoadSavedGameInThread(object parms)
	{
		string loadFilePath = (parms as LoadSavedGameParams).LoadFilePath;
		try
		{
			using BinaryReader reader = new BinaryReader(new BufferedStream(new GZipStream(File.Open(loadFilePath, FileMode.Open), CompressionMode.Decompress), 65536));
			The.Snapshotter.Load(reader);
		}
		catch (Exception innerException)
		{
			LoadIsFinished = true;
			LoadException = new UWException("This Save game failed to load. This can be because the file is out of date. " + Environment.NewLine + Environment.NewLine + "SOLUTION: If your current version of the game is different than the version number on the save file, you can revert to an earlier version of the game. Steam makes it possible to select a different branch/version of the game, and on the Unclaimed World forum on Steam there are instructions on how to do this. " + Environment.NewLine + Environment.NewLine + "If this does not work, you can make a post in the Unclaimed World forum on Steam and paste the error report." + Environment.NewLine + Environment.NewLine, innerException)
			{
				IncludePasteInstructions = false
			};
		}
	}

	public void FreeMemoryBeforeLoad()
	{
		ClearData(clearBaseData: false);
	}

	private void ClearData(bool clearBaseData)
    {
		// Important: prevent memory leaks - clear all static collections!!!        

        foreach (ILookUpCollectible value in CollectionOfCollections.Values)
		{
			// BASE: Was value.SnapshotThis, which left out the vehicle seats: their lookup is not
			// saved as a collection, each vehicle saves its own seats, and since the vehicles feature
			// every seat puts itself back into the lookup as it is read (PassengerOrCargoSlot.DoSnapshot).
			// SAVE reloads the file into the same session, so a game with a vehicle - a trader's barge -
			// read seat 2 while the old seat 2 was still there, and the load died on a duplicate key
			// (Kastuk, 2026-11-17: The Clay Pit, Making Headway, Cudgel Hills and the Muckroot maps
			// crashed on SAVE). The LOAD menu starts from an emptied Sim, which is why the same file
			// loads there.
			if (clearBaseData || value.ClearedWithGame)
			{
				value.ClearCollection();
			}
		}
		Cyclable.ResetIDCounterNoInvoke();
		ResourceItem.ResetIDCounterNoInvoke();
		Composite.ResetIDCounterNoInvoke();
		HasMembers.ResetIDCounterNoInvoke();
		Detectable.ResetIDCounterNoInvoke();
		MethodCounter.ResetIDCounterNoInvoke();
		IMapCounter.ResetIDCounterNoInvoke();
		Owner.ResetIDCounterNoInvoke();
		HasEntityGroup.ResetIDCounterNoInvoke();
		HasCrops.ResetIDCounterNoInvoke();
		Event.ResetOtherIDCounter();
		TalkEvent.ResetOtherIDCounter();
		ItemStorage.ResetIDCounterNoInvoke();
		GoalDoProduceAtomic.ClearPool();
		GoalTraverseEdgeBetweenWaypointsAtomic.ClearPool();
		GoalDoTakeFiveAtomic.ClearPool();
		BodyPart.ResetBodyPartCounter();
		The.AgentQuadTree = null;
		The.CollisionManager = null;
		The.Map = null;
		The.Sim = null;
	}

    /// <summary>
    /// is this called during Save/Load..? no.
    /// </summary>
    public override void Destroy()
	{
		base.Destroy();
		ClearData(clearBaseData: true);
		GameData.UnloadAllData();
		Options.RemoveAllOptions();
	}

	public void DestroyAllEntities()
	{
		for (int num = The.Sim.PlaySite.Entities.Count - 1; num > 0; num--)
		{
			The.Sim.PlaySite.Entities[num].Destroy(destroyParts: false);
		}
	}

	public override void ExitScreen()
	{
		base.ExitScreen();
		base.Controller.GameEnded();
	}

	public string GetDifficultyKey()
	{
		return The.Sim.StartGameParams.StartScenarioParams?.MainDifficultyKey;
	}

	public ISnapshot DoSnapshot(Snapshotter sn)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		if (sn.mode != Snapshotter.Mode.Load)
		{
			if (The.Client != null)
			{
				snapshotMapWindowWorldPosition = The.MapUI.MapWindowWorldPosition;
				snapshotEvents = The.Client.EventDialogsData;
				if (The.InGameUI != null)
				{
					snapshotOverlaySettings = The.InGameUI.OverlaySettings;
					snapshotInventorySettings = The.InGameUI.InventorySettings;
					snapshotBuySettings = The.InGameUI.BuySettings;
					snapshotSellSettings = The.InGameUI.SellSettings;
					snapshotTaskSettings = The.InGameUI.TaskSettings;
					snapshotFoodProductionSettings = The.InGameUI.FoodProductionSettings;
					snapshotKillsSettings = The.InGameUI.KillsSettings;
					snapshotProductionSettings = The.InGameUI.ProductionSettings;
					snapshotNutrientSheetSettings = The.InGameUI.NutrientSheetSettings;
				}
				else
				{
					snapshotOverlaySettings = null;
					snapshotInventorySettings = null;
					snapshotBuySettings = null;
					snapshotSellSettings = null;
					snapshotTaskSettings = null;
					snapshotFoodProductionSettings = null;
					snapshotProductionSettings = null;
					snapshotNutrientSheetSettings = null;
				}
			}
			else
			{
				snapshotMapWindowWorldPosition = null;
				snapshotEvents = null;
				snapshotOverlaySettings = null;
				snapshotInventorySettings = null;
			}
		}
		snapshotMapWindowWorldPosition = sn.DoVector2Nullable(snapshotMapWindowWorldPosition);
		snapshotEvents = sn.DoList(snapshotEvents);
		snapshotOverlaySettings = (OverlaySettings)sn.DoISnapshot(snapshotOverlaySettings);
		snapshotInventorySettings = (InventorySettings)sn.DoISnapshot(snapshotInventorySettings);
		snapshotBuySettings = (BuySellPanelSettings)sn.DoISnapshot(snapshotBuySettings);
		snapshotSellSettings = (BuySellPanelSettings)sn.DoISnapshot(snapshotSellSettings);
		snapshotTaskSettings = (TaskSettings)sn.DoISnapshot(snapshotTaskSettings);
		snapshotFoodProductionSettings = (FoodProductionSettings)sn.DoISnapshot(snapshotFoodProductionSettings);
		snapshotProductionSettings = (ProductionSettings)sn.DoISnapshot(snapshotProductionSettings);
		snapshotKillsSettings = (KillsSettings)sn.DoISnapshot(snapshotKillsSettings);
		snapshotNutrientSheetSettings = (NutrientSheetSettings)sn.DoISnapshot(snapshotNutrientSheetSettings);
		if (sn.mode != Snapshotter.Mode.Load)
		{
			snapshotEntities = new List<EntityID>();
			entities.IterateItems(delegate(Entity e)
			{
				snapshotEntities.Add(e.ID);
			});
		}
		snapshotEntities = sn.DoList(snapshotEntities);
		CollectionOfCollections = (Collections)sn.DoISnapshot(CollectionOfCollections);
		// BASE: preserve the activity allocator even if its highest-ID activity has ended.
		AI.Activities.Activity.SnapshotIDCounter(sn);
		AllStructures = sn.DoList(AllStructures);
		AllTerrainEntities = sn.DoList(AllTerrainEntities);
		elapsedTime = sn.DoTimeSpan(elapsedTime);
		entityCounter = sn.DoInt32(entityCounter);
		MeleeAttackers = sn.DoNestedDictionary(MeleeAttackers);
		Mode = sn.DoEnum(Mode);
		ProductionJobsRequiringEnergy = sn.DoMultiMap(ProductionJobsRequiringEnergy);
		startGameActionLog = sn.DoList(startGameActionLog);
		startGamePopulationSpawnLog = sn.DoList(startGamePopulationSpawnLog);
		IsGameOver = sn.DoBool(IsGameOver);
		TotalUnPausedGameTime = sn.DoTimeSpan(TotalUnPausedGameTime);
		TotalUnPausedGameTimeInSeconds = sn.DoDouble(TotalUnPausedGameTimeInSeconds);
		World = (World)sn.DoISnapshot(World);
		DateAndTime = (DateAndTime)sn.DoISnapshot(DateAndTime);
		Cyclable.DoSnapshot(sn);
		Composite.DoSnapshot(sn);
		ResourceItem.DoSnapshot(sn);
		HasMembers.DoSnapshot(sn);
		Detectable.DoSnapshot(sn);
		MethodCounter.DoSnapshot(sn);
		IMapCounter.DoSnapshot(sn);
		HasEntityGroup.DoSnapshot(sn);
		Owner.DoSnapshot(sn);
		HasCrops.DoSnapshot(sn);
		gameplayRandomGenerator = (RandomGenerator)sn.DoISnapshot(gameplayRandomGenerator);
		The.Map = (MapManager)sn.DoISnapshot(The.Map);
		if (sn.mode != Snapshotter.Mode.Load)
		{
			snapshotCollisionManagerList = (from e in The.CollisionManager.GetAllObjects()
				select e.ID).ToList();
			snapshotAgentQuadTree = (from p in The.AgentQuadTree.GetAllObjectsAndPositions()
				select new Pair<EntityID, Vector2>(p.First.ID, p.Second)).ToList();
		}
		The.CollisionManager = (CollisionManager<Entity>)sn.DoISnapshot(The.CollisionManager);
		snapshotCollisionManagerList = sn.DoList(snapshotCollisionManagerList);
		The.AgentQuadTree = (PointQuadTree<Entity>)sn.DoISnapshot(The.AgentQuadTree);
		snapshotAgentQuadTree = sn.DoList(snapshotAgentQuadTree);
		CycleManager = (CycleManager)sn.DoISnapshot(CycleManager);
		snapshotPlaySite = sn.SnapshotID<Site, SiteID>(PlaySite).Value;
		TriggerSystem = (TriggerSystem)sn.DoISnapshot(TriggerSystem);
		sn.Ignore(WaitingAgents);
		sn.Ignore(GameTime);
		// NEW: scheduled debug commands belong to the live run, not its snapshot.
		sn.Ignore(DebugScenarioCommands);
		sn.Ignore(fixedStep);
		sn.Ignore(baseDataLoader);
		sn.Ignore(queueState);
		sn.Ignore(scenarioDataLoader);
		sn.Ignore(StartGameParams);
		sn.Ignore(ResourceNoiseSeeds);
		sn.Ignore(IsPaused);
		sn.Ignore(DebugAttackLog);
		sn.Ignore(CurrentSerializeMode);
		sn.Ignore(base.Controller);
		sn.Ignore(IsInNormalGameLoop);
		sn.Ignore(beginRunProgress);
		sn.Ignore(entities);
		sn.Ignore(speed);
		sn.Ignore(sortedStartGameEventActions);
		sn.Ignore(startGameEventActionsProgress);
		sn.Ignore(LoadException);
		sn.Ignore(loadSaveGameThread);
		sn.Ignore(loadSaveGameProgressFlag);
		sn.Ignore(startGameMode);
		sn.Ignore(placeGeoLayoutProgress);
		sn.Ignore(geoLayoutEntityProgress);
		IgnoreSnapshotFields(sn);
		stopwatch.Stop();
		return this;
	}

	public void LoadPostProcess(Snapshotter sn)
	{
        //lookups and other fix-ups
        //Since this is the root object, here  
        //there should be a huge block not unlike that in DoSnapshot,
        //but which calls LoadPostProcess on every object of type ISnapshot.      

        sn.RegisterLoadPostProcessCall(this);
		CycleManager.LoadPostProcess(sn);
		TriggerSystem.LoadPostProcess(sn);
		World.LoadPostProcess(sn);
		DateAndTime.LoadPostProcess(sn);
		PlaySite = LookUp<Site, SiteID>.FindByID(snapshotPlaySite);
		List<Pair<Entity, Vector2>> preLoadPostProcess = snapshotAgentQuadTree.Select((Pair<EntityID, Vector2> t) => new Pair<Entity, Vector2>(Entity.FindByID(t.First), t.Second)).ToList();
		The.AgentQuadTree.SetPreLoadPostProcess(preLoadPostProcess);
		The.AgentQuadTree.LoadPostProcess(sn);
		The.Map.LoadPostProcess(sn);
		CollectionOfCollections.LoadPostProcess(sn);
		List<Collidable<Entity>> preLoadPostProcess2 = snapshotCollisionManagerList.Select((EntityID t) => Entity.FindByID(t).Collidable).ToList();
		The.CollisionManager.SetPreLoadPostProcess(preLoadPostProcess2);
		The.CollisionManager.LoadPostProcess(sn);
		if (snapshotOverlaySettings != null)
		{
			snapshotOverlaySettings.LoadPostProcess(sn);
		}
		if (snapshotInventorySettings != null)
		{
			snapshotInventorySettings.LoadPostProcess(sn);
		}
		if (snapshotBuySettings != null)
		{
			snapshotBuySettings.LoadPostProcess(sn);
		}
		if (snapshotSellSettings != null)
		{
			snapshotSellSettings.LoadPostProcess(sn);
		}
		InitEntityUpdater();
		if (snapshotEntities != null)
		{
			foreach (EntityID snapshotEntity in snapshotEntities)
			{
				entities.Add(LookUp<Entity, EntityID>.FindByID(snapshotEntity), null, keepExistingTimepoint: true);
			}
			snapshotEntities.Clear();
		}
		CreateRegulators();
		RecreateClientAfterInGameSave(sn);
		speed = Speeds.Normal;
	}

	public void RecreateClientAfterInGameSave(Snapshotter sn)
	{
		if (snapshotMapWindowWorldPosition.HasValue)
		{
			The.MapUI.MapWindowWorldPosition = snapshotMapWindowWorldPosition.Value;
		}
		if (snapshotEvents != null)
		{
			foreach (EventDialogData snapshotEvent in snapshotEvents)
			{
				snapshotEvent.LoadPostProcess(sn);
			}
			The.Client.EventDialogsData = snapshotEvents;
		}
		The.InGameUI.OverlaySettings = snapshotOverlaySettings;
		The.InGameUI.InventorySettings = snapshotInventorySettings;
		The.InGameUI.BuySettings = snapshotBuySettings;
		The.InGameUI.SellSettings = snapshotSellSettings;
		The.InGameUI.TaskSettings = snapshotTaskSettings;
		The.InGameUI.FoodProductionSettings = snapshotFoodProductionSettings;
		The.InGameUI.ProductionSettings = snapshotProductionSettings;
		The.InGameUI.KillsSettings = snapshotKillsSettings;
		The.InGameUI.NutrientSheetSettings = snapshotNutrientSheetSettings;
		The.InGameUI.OverlaySettings.LoadPostProcess(sn);
		The.InGameUI.InventorySettings.LoadPostProcess(sn);
		The.InGameUI.BuySettings.LoadPostProcess(sn);
		The.InGameUI.SellSettings.LoadPostProcess(sn);
		The.InGameUI.TaskSettings.LoadPostProcess(sn);
		The.InGameUI.FoodProductionSettings.LoadPostProcess(sn);
		The.InGameUI.ProductionSettings.LoadPostProcess(sn);
		The.InGameUI.KillsSettings.LoadPostProcess(sn);
		The.InGameUI.NutrientSheetSettings.LoadPostProcess(sn);
	}

	public Snapshotter.Version DoVersion(Snapshotter sn)
	{
		version = sn.DoVersion(Snapshotter.Version.ActivityReferences);
		return version;
	}

	public Sim()
	{
	}

	public bool TimepointReached(long TimepointInTicks)
	{
		return TotalUnPausedGameTime.Ticks >= TimepointInTicks;
	}

	public bool TimepointReached(double TimepointInSeconds)
	{
		return Common.IsGreaterThanOrEqual(TotalUnPausedGameTimeInSeconds, TimepointInSeconds);
	}

	public bool TimepointReached(double? TimepointInSeconds)
	{
		if (TimepointInSeconds.HasValue)
		{
			return Common.IsGreaterThanOrEqual(TotalUnPausedGameTimeInSeconds, TimepointInSeconds.Value);
		}
		return false;
	}

	public bool TimepointReached(double? lastTimepointInSeconds, double firstTimepoint, double minimumTimeInSeconds)
	{
		if (!lastTimepointInSeconds.HasValue)
		{
			if (Common.IsGreaterThanOrEqual(TotalUnPausedGameTimeInSeconds, firstTimepoint))
			{
				return true;
			}
			return false;
		}
		return Common.IsGreaterThanOrEqual(TotalUnPausedGameTimeInSeconds, lastTimepointInSeconds.Value + minimumTimeInSeconds);
	}

	public void SetGameSpeed(Speeds speed)
	{
		this.speed = speed;
	}

	public void PauseGame()
	{
		speed = Speeds.Pause;
		Trace.WriteLine("PauseGame()");
		Trace.WriteLine(Environment.StackTrace);
	}

	public void ResumeGame()
	{
		speed = Speeds.Normal;
	}

	public void PostLoadMap()
	{
		The.Map.InitPostLoadMap();
		if (Mode == EngineMode.Game)
        {
			// in editor mode we only use terrain maps to check accessibility for instance.
            foreach (Allegiance allegiance in PlaySite.Allegiances)
			{
				allegiance.SharedKnowledge.PlaySiteKnowledge.InitAuxiliaryMaps();
			}
		}

        //TODO this should be pulled by client, not pushed to it
        if (The.InGameUI != null && The.InGameUI.Minimap != null)
		{
			The.InGameUI.Minimap.CreateMap();
		}


        //TODO this should be pulled by client, not pushed to it
        if (The.InGameUI != null && The.InGameUI.FogMap != null)
		{
			The.InGameUI.FogMap.CreateMap();
		}
	}

	private void AdvancePlaceGeoLayout(int progress)
	{
		The.LoadScreen.Progress("Sim PlaceGeoLayout stage " + (placeGeoLayoutProgress + 1), progress);
		placeGeoLayoutProgress++;
	}

	private void Advance(int progress)
	{
		The.LoadScreen.Progress("Sim BeginRun stage " + (beginRunProgress + 1), progress);
		beginRunProgress++;
	}

	/// <summary>
	/// Timesliced.
	/// AFTER Initialize AND LoadContent.
	/// </summary>
	public bool QueueBeginRun()
	{
		switch (beginRunProgress)
		{
			case 0:
				// let's check that all assets referenced in GameData is there:
				// Decouple..?
				GameData.Instance.PostLoadContentValidate();
				Advance(60);
				return false;
			case 1:
				StartGamePreLoadMap();
				Advance(10);
				return false;
			case 2:
				InitRenderablesForEditorOrGame();
				Advance(10);
				return false;
			case 3:
                // use a subqueue here - this takes too long for one step
                if (StartGameLoadMapOrSavedGame())// this loads the scenario map. if loading, it replaces this Sim instance with a new one in The.Sim.    takes 8 sec.        
                {
					Advance(10);
					return false;
				}
				return false;
			case 4:
				StartGamePostLoadMap();
				Advance(10);
				return false;
			case 5:
				if (StartGamePostLoadMapPrepareEventActions())
				{
					Advance(10);
					return false;
				}
				return false;
			case 6:
				if (StartGamePostLoadMapExecuteEvents())
				{
					Advance(10);
					return false;
				}
				return false;
			case 7:
				if (StartGamePostLoadMapRegisterEvents())
				{
					Advance(10);
					return false;
				}
				return false;
			case 8:
				if (PlaySite.PlaceAllGeometry(ref geoLayoutEntityProgress, 100))
				{
					Advance(67);
					return false;
				}
				AdvancePlaceGeoLayout(50);
				return false;
			case 9:
				PlaySite.InitAuxiliaryMaps();
				beginRunProgress = 0;
				return true;
			default:
				beginRunProgress++;
				return false;
		}
	}

	private void InitRenderablesForEditorOrGame()
	{
		foreach (KeyValuePair<string, EntityType> allEntityType in GameData.Instance.AllEntityTypes)
		{
			allEntityType.Value.InitRenderableTypeMode();
		}
	}

    /// <summary>
    /// only need to call this when starting a new game for the first time in the program session. 
    /// The static instances can survive going to the main menu and starting again... but perhapps we don't want that.
    /// </summary>
    private void CreateLookupCollections()
	{
		Allegiance.CreateLookupCollection();
		AllegianceRelation.CreateLookupCollection();
		Household.CreateLookupCollection();
		Expedition.CreateLookupCollection();
		Terrain.CreateLookupCollection();
		TerrainTile.CreateLookupCollection();
		SubtileLayer.CreateLookupCollection();
		SubtileLayers.CreateLookupCollection();
		Goal.CreateLookupCollection();
		AI.Activities.Activity.CreateLookupCollection(); // BASE: activities are saved by their owners.
		SimProcess.CreateLookupCollection();
		ProcessMemory.CreateLookupCollection();
		SimEffect.CreateLookupCollection();
		SubstancePool.CreateLookupCollection();
		Tree.CreateLookupCollection();
		DiscomfortMap.CreateLookupCollection();
		Site.CreateLookupCollection();
		Route.CreateLookupCollection();
		PassengerOrCargoSlot.CreateLookupCollection();
		Trigger.CreateLookupCollection();
		TileResourceItem.CreateLookupCollection();
		GatheringSite.CreateLookupCollection();
		GatheringSiteType.CreateLookupCollection();
		Mission.CreateLookupCollection();
		MissionStop.CreateLookupCollection();
		MissionStopTemplate.CreateLookupCollection();
		MissionTemplate.CreateLookupCollection();
		MissionActionTemplate.CreateLookupCollection();
		ContractTemplate.CreateLookupCollection();
		ReplenishActionType.CreateLookupCollection();
		ActionSetData.CreateLookupCollection();
		Conversation.CreateLookupCollection();
		ThreatGroup.CreateLookupCollection();
		ToolTypeCombination.CreateLookupCollection();
		LowVegetation.CreateLookupCollection();
		ResourceContainer.CreateLookupCollection();
		Job.CreateLookupCollection();
		NeedType.CreateLookupCollection();
		EntityGroup.CreateLookupCollection();
		Zone.CreateLookupCollection();
		Entity.CreateLookupCollection();
		MemoryFact.CreateLookupCollection();
		InfluenceMap.CreateLookupCollection();
		RegionSearchRequest.CreateLookupCollection();
		RegionPath.CreateLookupCollection();
		ActionLookup<IKnownProcess>.Create();
		ActionLookup<float>.Create();
		ActionLookup<List<EntityID>>.Create();
		ActionLookup<SimProcess>.Create();
		ActionLookup<int>.Create();
		ActionLookup.Create();
		Entity.CreateSleepyLookupCollection();
		Renderable.CreateSleepyLookupCollection();
		ParticleEmitter.CreateSleepyLookupCollection();
		Trigger.CreateSleepyLookupCollection();
		PolledEvent.CreateSleepyLookupCollection();
		SimProcess.CreateSleepyLookupCollection();
		EventAction.CreateSleepyLookupCollection();
		AccessibilityFeedback.CreateSleepyLookupCollection();
		ReplenishFeedback.CreateSleepyLookupCollection();
		TileResourceContainer.CreateSleepyLookupCollection();
		LookUp<ICyclable, CyclableID>.Create();
		LookUpICanIterateEntities.Create();
		LookUpHasEntityGroup.Create();
		LookUpIComposites.Create();
		LookUpIHasCrops.Create();
		LookUpOwners.Create();
		LookUpIDetectables.Create();
	}

	private bool StartGamePreLoadMap()
	{
		IsInNormalGameLoop = false;
		startGameMode = GetStartGameMode();
		switch (startGameMode)
		{
		case StartGameMode.Edit:
			Mode = StartGameParams.StartGameEditorParams.EngineMode;
			The.Sim.World = World.CreateFromWorldData(new WorldData
			{
				WorldRadius = GameData.Instance.Constants.DefaultWorldRadius
			});
			new Site("editorSite", isPlaySite: true).PlayerAllegiance = new Allegiance(AllegianceType.Player, GameData.Instance.AllEntityTypes["entity:human"], "editorAllegiance");
			The.Map.StartLoadMap(new DirectoryInfo(StartGameParams.StartGameEditorParams.MapToLoadPath));
			break;
		case StartGameMode.DebugNewGame:
		{
			StartDebugScenarioParams startDebugScenarioParams = StartGameParams.StartDebugScenarioParams;
			The.Sim.World = World.CreateFromWorldData(new WorldData
			{
				WorldRadius = GameData.Instance.Constants.DefaultWorldRadius
			});
			new Site("debugSite", isPlaySite: true)
			{
				Coords = new GeodeticCoordinate(10.0, 60.0),
				Name = "Debug Site"
			};
			The.Map.StartLoadMap(startDebugScenarioParams.MapKey);
			break;
		}
		case StartGameMode.ScenarioNewGame:
		{
			StartScenarioParams startScenarioParams = StartGameParams.StartScenarioParams;
			DateAndTime.ResetTimeOfYearAndTimeOfDay(startScenarioParams.Scenario.TimeDateYear);
			ExecuteStartAction(startScenarioParams.Scenario.ScenarioData.SpawnWorldAction);
			ExecuteStartAction(startScenarioParams.Scenario.ScenarioData.SpawnSiteAction);
			The.Map.StartLoadMap(startScenarioParams.Scenario.MapKey);
			break;
		}
		}
		return true;
	}

	private StartGameMode GetStartGameMode()
	{
		try
		{
			if (StartGameParams.StartGameEditorParams != null)
			{
				return StartGameMode.Edit;
			}
			if (StartGameParams.StartDebugScenarioParams != null)
			{
				if (string.IsNullOrEmpty(StartGameParams.SavedGameToLoad))
				{
					return StartGameMode.DebugNewGame;
				}
				return StartGameMode.DebugLoadSaved;
			}
			if (StartGameParams.StartScenarioParams != null)
			{
				if (string.IsNullOrEmpty(StartGameParams.SavedGameToLoad))
				{
					return StartGameMode.ScenarioNewGame;
				}
				return StartGameMode.ScenarioLoadSaved;
			}
		}
		catch (Exception innerException)
		{
			string text = "";
			if (this == null)
			{
				text = "Sim is null";
			}
			else if (StartGameParams == null)
			{
				text = "StartGameParams is null";
			}
			else
			{
				if (StartGameParams.StartDebugScenarioParams == null)
				{
					text = "StartDebugScenarioParams is null";
				}
				if (StartGameParams.StartGameEditorParams == null)
				{
					text = "StartGameEditorParams is null";
				}
				if (StartGameParams.StartScenarioParams == null)
				{
					text = "StartScenarioParams is null";
				}
				if (StartGameParams.SavedGameToLoad == null)
				{
					text = "SavedGameToLoad is null";
				}
			}
			throw new Exception("GetStartGameMode " + text, innerException);
		}
		return StartGameMode.Edit;
	}

	private bool StartGamePostLoadMap()
	{
		switch (startGameMode)
		{
		case StartGameMode.Edit:
			PostLoadMap();
			if (Mode != EngineMode.Edit && PlaySite != null)
			{
				new Expedition(The.Sim.PlaySite.PlayerAllegiance, "Start", "Start", MapManager.TileToWorldPos(new Point(15, 5)));
			}
			break;
		case StartGameMode.DebugNewGame:
		{
			PostLoadMap();
			The.Sim.World.GetPlaySite().PlayerAllegiance = new Allegiance(AllegianceType.Player, GameData.Instance.AllEntityTypes["entity:human"], "debugAllegiance");
			StartDebugScenarioParams startDebugScenarioParams = StartGameParams.StartDebugScenarioParams;
			if (startDebugScenarioParams.ScenarioKey != PlaceGameEntities.DebugScenarios.None)
			{
				PlaceGameEntities.BeginRun(startDebugScenarioParams.ScenarioKey);
			}
			break;
		}
		case StartGameMode.ScenarioNewGame:
			PostLoadMap();
			break;
		}
		ReportWhatStarted();
		return true;
	}

	/// <summary>
	/// PORT DIAGNOSTIC. One line in Errors.txt naming what was actually started.
	///
	/// Three different starts land in a playable game - a scenario, a debug scenario, and the map
	/// editor's TEST MAP - and from a screenshot they are indistinguishable. A day was spent on
	/// "the test scenarios are empty" that was TEST MAP loading a raw map with no colonists on it,
	/// correctly, every time. The report is four facts and settles it without a screenshot.
	/// </summary>
	private void ReportWhatStarted()
	{
		try
		{
			int persons = 0;
			int members = 0;
			var allegiance = PlaySite?.PlayerAllegiance;
			if (allegiance != null)
			{
				persons = allegiance.Persons?.Count ?? 0;
				members = allegiance.Members?.Count ?? 0;
			}
			string scenario = StartGameParams?.StartDebugScenarioParams == null
				? "-"
				: StartGameParams.StartDebugScenarioParams.ScenarioKey.ToString();
			string map = StartGameParams?.StartDebugScenarioParams?.MapKey
				?? StartGameParams?.StartScenarioParams?.Scenario?.MapKey
				?? "-";

			GameStateManagement.UnclaimedWorld.LogError(
				"    start mode       " + startGameMode + System.Environment.NewLine
				+ "    debug scenario   " + scenario + System.Environment.NewLine
				+ "    map              " + map + System.Environment.NewLine
				+ "    colonists placed " + persons + "   (allegiance members " + members + ")"
				+ System.Environment.NewLine
				+ "    sim clock        " + (DateAndTime == null ? "-" : DateAndTime.CurrentTimeDateYear.TotalDays.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
				+ System.Environment.NewLine + System.Environment.NewLine
				+ "Edit means the map editor or the TEST MAP button: a raw map, no colonists."
				+ System.Environment.NewLine
				+ "DebugNewGame means the dev panel's TEST SCENARIO."
				+ System.Environment.NewLine
				+ "ScenarioNewGame means NEW GAME.",
				"Game started");
		}
		catch (System.Exception)
		{
			// A note about what started must never be what stops it.
		}
	}

	private bool StartGamePostLoadMapPrepareEventActions()
	{
		StartGameMode startGameMode = this.startGameMode;
		if (startGameMode == StartGameMode.ScenarioNewGame)
		{
			StartScenarioParams startScenarioParams = StartGameParams.StartScenarioParams;
			List<EventActionType> list = new List<EventActionType>();
			if (startScenarioParams.Scenario.ScenarioData.Actions != null)
			{
				string[] actions = startScenarioParams.Scenario.ScenarioData.Actions;
				foreach (string key in actions)
				{
					EventActionType item = GameData.Instance.AllEventActionTypes[key];
					list.Add(item);
				}
			}
			foreach (KeyValuePair<string, Option> option in startScenarioParams.Options)
			{
				list.AddRange(option.Value.GetStartActions());
			}
			sortedStartGameEventActions = list.OrderBy((EventActionType e) => e.DelayInSeconds).ToList();
		}
		return true;
	}

	private bool StartGamePostLoadMapExecuteEvents()
	{
		if (sortedStartGameEventActions != null)
		{
			int d = startGameEventActionsProgress + 15;
			d = Common.ClampTop(d, sortedStartGameEventActions.Count);
			for (int i = startGameEventActionsProgress; i < d; i++)
			{
				new EventAction(sortedStartGameEventActions[i], null).Execute();
			}
			if (d == sortedStartGameEventActions.Count)
			{
				sortedStartGameEventActions = null;
				startGameEventActionsProgress = 0;
				return true;
			}
			startGameEventActionsProgress = d;
			return false;
		}
		return true;
	}

	private bool StartGamePostLoadMapRegisterEvents()
	{
		StartGameMode startGameMode = this.startGameMode;
		if (startGameMode == StartGameMode.ScenarioNewGame)
		{
			StartScenarioParams startScenarioParams = StartGameParams.StartScenarioParams;
			startScenarioParams.Scenario.RegisterEvents();
			foreach (KeyValuePair<string, Option> option in startScenarioParams.Options)
			{
				if (option.Value.ConditionalEvents != null)
				{
					string[] conditionalEvents = option.Value.ConditionalEvents;
					foreach (string eventKey in conditionalEvents)
					{
						PlaySite.EventManager.AddPolledEvent(eventKey);
					}
				}
			}
		}
		return true;
	}

	/// <summary>
	/// is timesliced
	/// </summary>
	/// <returns></returns>
	private bool StartGameLoadMapOrSavedGame()
	{
		IsInNormalGameLoop = false;
		switch (startGameMode)
		{
			case StartGameMode.Edit:
				return The.Map.LoadMapQueued();
			case StartGameMode.DebugNewGame:
				return The.Map.LoadMapQueued();
			case StartGameMode.DebugLoadSaved:
				// load a saved game in a new thread, also creates a client and calls BeginRun on it:
				return LoadSavedGame(StartGameParams.SavedGameToLoad);
			case StartGameMode.ScenarioNewGame:
				return The.Map.LoadMapQueued();
			case StartGameMode.ScenarioLoadSaved:
				return LoadSavedGame(StartGameParams.SavedGameToLoad);
			default:
				return true;
		}
	}

	private void ExecuteStartAction(string actionKey)
	{
		new EventAction(GameData.Instance.AllEventActionTypes[actionKey], null).Execute();
	}

	public void InitializeBioEntityToPlace(PersonSex sex, float? age, AIAgeGroup? ageGroup, Allegiance allegiance, Entity entity)
	{
		entity.BiologicalEntity.CasteType = entity.EntityType.BiologicalType.Castes[(sex == PersonSex.Female) ? 1 : 0];
		if (allegiance == null && Mode == EngineMode.Game)
		{
			allegiance = new Allegiance(AllegianceType.Other, entity.EntityType);
		}
		entity.BiologicalEntity.SetAgePreInit(age, ageGroup);
		entity.Initialize(PlaySite, allegiance);
		entity.InitializeModelAndOnScreenFunctionality();
	}

	public void ExploreShroud(TilePos from, TilePos to, int startRadiusInTiles, int endRadiusInTiles, Entity byEntity)
	{
		WorldLocation fromLocation = MapManager.TilePosToWorldLocation(from);
		WorldLocation toLocation = MapManager.TilePosToWorldLocation(to);
		float startRadiusInPixels = startRadiusInTiles * 48;
		float endRadiusInPixels = endRadiusInTiles * 48;
		ExploreShroud(fromLocation, toLocation, startRadiusInPixels, endRadiusInPixels, byEntity, DetectMode.RollToDetectHiddenEntities);
	}

    /// <summary>
    /// explore the whole map - does not detect entities?!?!
    /// </summary>
    /// <param name="location"></param>
    /// <param name="toLocation"></param>
    /// <param name="radiusInPixels"></param>
    /// <param name="endRadiusInPixels"></param>
    /// <param name="byEntity"></param>
    public void ExploreShroud(Entity byEntity, DetectMode detectMode)
	{
		TerrainTile[][] tileMap = The.Map.TileMap;
		Sensor c = null;
		SharedKnowledge sharedKnowledge = null;
		if (byEntity != null)
		{
			byEntity.Find<Sensor>(out c);
			sharedKnowledge = byEntity.Intelligence.Allegiance.SharedKnowledge;
		}
		List<IDetectable> allDetectables = new List<IDetectable>();
		for (int i = 0; i < The.Map.mapTileWidth; i++)
		{
			TerrainTile[] array = tileMap[i];
			for (int j = 0; j < The.Map.mapTileHeight; j++)
			{
				TerrainTile tile = array[j];
				ExploreTile(byEntity, sharedKnowledge, detectMode, c, tile, allDetectables);
			}
		}
	}

	public void ExploreShroud(WorldLocation fromLocation, WorldLocation toLocation, float startRadiusInPixels, float endRadiusInPixels, Entity byEntity, DetectMode rollToDetect)
	{
		int num = (int)(startRadiusInPixels / 48f);
		int num2 = (int)(endRadiusInPixels / 48f);
		Vector2 vector = (toLocation - fromLocation).ToVector3().ToVector2();
		float num3 = vector.Length();
		vector.Normalize();
		float num4 = 0f;
		float num5 = 30f;
		WorldLocation worldLocation = fromLocation;
		for (; num4 < num3; num4 += num5)
		{
			worldLocation = new WorldLocation(fromLocation.X + num4 * vector.X, fromLocation.Y + num4 * vector.Y, 0f);
			int radiusInTiles = (int)MathHelper.Lerp(num, num2, num4 / num3);
			ExploreCircularSpot(byEntity, worldLocation, rollToDetect, radiusInTiles);
		}
	}

	public void ExploreCircularSpot(Entity byEntity, WorldLocation location, DetectMode rollToDetect, float radiusInPixels)
	{
		int radiusInTiles = (int)(radiusInPixels / 48f);
		The.Sim.ExploreCircularSpot(byEntity, location, rollToDetect, radiusInTiles);
	}

	public void ExploreCircularSpot(Entity byEntity, WorldLocation location, DetectMode rollToDetect, int radiusInTiles)
	{
		byEntity.Find<Sensor>(out var c);
		TerrainTile[][] tileMap = The.Map.TileMap;
		int jaggedArrayWidth = Common.GetJaggedArrayWidth(tileMap);
		int jaggedArrayHeight = Common.GetJaggedArrayHeight(tileMap);
		TilePos p = MapManager.WorldPosToTilePos(location);
		List<IDetectable> allDetectables = new List<IDetectable>();
		int num = Math.Max(0, p.X - radiusInTiles);
		int num2 = Math.Max(0, p.Y - radiusInTiles);
		int num3 = Math.Min(jaggedArrayWidth - 1, p.X + radiusInTiles);
		int num4 = Math.Min(jaggedArrayHeight - 1, p.Y + radiusInTiles);
		SharedKnowledge sharedKnowledge = null;
		if (byEntity != null)
		{
			sharedKnowledge = byEntity.Intelligence.Allegiance.SharedKnowledge;
		}
		for (int i = num; i <= num3; i++)
		{
			TerrainTile[] array = tileMap[i];
			for (int j = num2; j <= num4; j++)
			{
				if (Common.DistanceOctile(p, new TilePos(i, j)) <= (float)radiusInTiles)
				{
					TerrainTile tile = array[j];
					ExploreTile(byEntity, sharedKnowledge, rollToDetect, c, tile, allDetectables);
				}
			}
		}
	}

	private static void ExploreTile(Entity byEntity, SharedKnowledge sharedKnowledge, DetectMode detectMode, Sensor sensor, TerrainTile tile, List<IDetectable> allDetectables)
	{
		if (tile.HasEverBeenSeenByPlayer)
		{
			return;
		}
		tile.HasEverBeenSeenByPlayer = true;
		if (detectMode != DetectMode.NoEntityDetection && sensor != null)
		{
			allDetectables.Clear();
			tile.GetDetectablesOnTile(allDetectables);
			if (allDetectables.Count > 0)
			{
				bool rollToDetectHiddenEntities = detectMode == DetectMode.RollToDetectHiddenEntities;
				sensor.RollToDetect(byEntity, sharedKnowledge, allDetectables, suppressClientFeedbackAndEvents: true, detectAllWhichHasMinimumRange: true, unseeAfterDetecting: true, rollToDetectHiddenEntities, doAssert: false);
			}
		}
	}

	public override void LoadContent()
	{
	}

	public void AddWaitingAgent(Entity entity, WaitingFor waitingFor)
	{
	}

	private void InitEntityUpdater()
	{
		entities = new SleepyUpdater<Entity>(Module.Sim, staggerUpdates: true);
	}

	public void AddEntity(Entity entity)
	{
		entities.Add(entity);
	}

	public void RemoveEntity(Entity entity)
	{
		entities.Remove(entity);
	}

	public void AdvanceTime(double seconds)
	{
		TotalUnPausedGameTime = TotalUnPausedGameTime.Add(new TimeSpan(0, 0, 0, 0, (int)(seconds * 1000.0)));
		DateAndTime.AdvanceTime(seconds);
		foreach (Entity @as in PlaySite.Entities.GetAsList())
		{
			@as.CreateBioSystemsRegulator();
		}
	}

	public override void Update(GameTime gameTime, bool otherScreenHasFocus, bool coveredByOtherScreen)
	{
		gameTime = ScaleToGameSpeed(gameTime);
		base.Update(gameTime, otherScreenHasFocus: false, coveredByOtherScreen: false);
		if (!base.IsActive || !The.LoadScreen.IsLoadFinished)
		{
			return;
		}
		RunFrame(gameTime);
	}

	/// <summary>
	/// The studio's Sim.Update opening: a drawn frame's time, scaled by the game speed and added to
	/// this game's clock. PORT DEVIATION 22: split out, with <see cref="RunFrame"/>, so that
	/// tools/DataExport steps a loaded game through the game's own speed, pause and step code.
	/// </summary>
	public GameTime ScaleToGameSpeed(GameTime gameTime)
	{
		if (GameTime == null)
		{
			gameTime = new GameTime(new TimeSpan((long)(GameSpeed * (float)gameTime.TotalGameTime.Ticks)), new TimeSpan((long)(GameSpeed * (float)gameTime.ElapsedGameTime.Ticks)));
		}
		else
		{
			TimeSpan timeSpan = new TimeSpan((long)(GameSpeed * (float)gameTime.ElapsedGameTime.Ticks));
			TimeSpan totalGameTime = GameTime.TotalGameTime.Add(timeSpan);
			gameTime = new GameTime(totalGameTime, timeSpan);
		}
		return gameTime;
	}

	/// <summary>The rest of the studio's Sim.Update: one drawn frame of game time, already scaled.</summary>
	public void RunFrame(GameTime gameTime)
	{
		IsInNormalGameLoop = true;
		GameTime = gameTime;
		// PORT: the editor's terrain changes reach the region maps (MapManager.FinishTerrainRegionRepairs).
		if (Mode == EngineMode.Edit)
		{
			The.Map.FinishTerrainRegionRepairs();
		}
		if (IsPaused)
		{
			return;
		}
		// PORT: the simulation runs in fixed steps of game time, not one update per drawn frame
		// (AdvanceSimulation, PORT DEVIATION 22).
		AdvanceSimulation(gameTime);
	}

	/// <summary>
	/// PORT DEVIATION 22 (UWGame.Port.FixedSimStep). Advances the simulation by one frame's game
	/// time: in the studio's way - one update as long as the frame - when the fixed rate is off or
	/// the engine is not running a game, and otherwise in whole steps of exactly 1/rate s.
	///
	/// During each step <see cref="GameTime"/> is the STEP's clock, because simulation code reads
	/// The.Sim.GameTime.ElapsedGameTime (Locomotor.ApplyPushVector, GoalTraverseEdgeBetweenWaypointsAtomic's
	/// sliding, ProcessJob, SimProcess, EventManager). Afterwards it is the frame's clock again, as
	/// the studio meant it - "use this for interface animations which never pause" - so models,
	/// particles and fades still advance every frame.
	/// </summary>
	private void AdvanceSimulation(GameTime frameTime)
	{
		UWGame.Port.FixedSimStep fixedStep = FixedStep;
		if (Mode != EngineMode.Game || !fixedStep.IsOn)
		{
			CycleManager?.BeginFrame(1);
			Simulate(frameTime);
			return;
		}
		int steps = fixedStep.Advance(frameTime.ElapsedGameTime);
		CycleManager.BeginFrame(steps);
		for (int i = 0; i < steps; i++)
		{
			// The step's clock is the frame's, less the steps still to run and the time still owed,
			// so it rises by exactly one step each time and never passes the frame's own clock.
			TimeSpan stepTotal = frameTime.TotalGameTime - fixedStep.Pending - new TimeSpan(fixedStep.Step.Ticks * (steps - 1 - i));
			GameTime = new GameTime(stepTotal, fixedStep.Step);
			Simulate(GameTime);
			StepsSimulated++;
			// An event can pause the game, or end it, part way through a frame.
			if (IsGameOver || IsPaused || The.Sim != this)
			{
				break;
			}
		}
		GameTime = frameTime;
	}

	/// <summary>
	/// PORT DEVIATION 22. The fixed step, at the rate PORT's FIXED SIMULATION RATE sets - or, during
	/// a recording or a replay, the rate held for it (<see cref="PinnedStepsPerSecond"/>). Not saved: a loaded
	/// game starts with nothing owed.
	/// </summary>
	public UWGame.Port.FixedSimStep FixedStep
	{
		get
		{
			int rate = PinnedStepsPerSecond ?? UWGame.Mods.PortSettings.SimulationStepsPerSecond;
			if (fixedStep == null)
			{
				fixedStep = new UWGame.Port.FixedSimStep(rate);
			}
			fixedStep.SetRate(rate);
			return fixedStep;
		}
	}

	private UWGame.Port.FixedSimStep fixedStep;

	/// <summary>
	/// PORT DEVIATION 22. The step rate held for a whole recording or replay: while recording, the
	/// rate it started at, so changing the setting part way cannot desynchronise it; while a replay
	/// plays, the rate it was recorded with (0: the studio's variable step, which is how every
	/// replay made before the fixed step was recorded). Null otherwise, and then the setting decides.
	/// </summary>
	public static int? PinnedStepsPerSecond;

	/// <summary>PORT DEVIATION 22. Fixed steps run since the game started or loaded; renderables interpolate by it.</summary>
	public long StepsSimulated { get; private set; }

	/// <summary>
	/// PORT DEVIATION 22. Whether drawn movers sit between their last two simulated positions
	/// (RenderAsModel): only while the simulation runs in fixed steps, which a drawn frame falls
	/// between.
	/// </summary>
	public bool DrawBetweenSteps => Mode == EngineMode.Game && fixedStep != null && fixedStep.IsOn;

	/// <summary>PORT DEVIATION 22. How far the game clock is past the last step, as a fraction of a step.</summary>
	public double StepFraction => DrawBetweenSteps ? (double)fixedStep.Pending.Ticks / fixedStep.Step.Ticks : 0.0;

	/// <summary>One simulation update of <paramref name="gameTime"/>'s length: the studio's Sim.Update body.</summary>
	private void Simulate(GameTime gameTime)
	{
		TotalUnPausedGameTime = TotalUnPausedGameTime.Add(new TimeSpan(gameTime.ElapsedGameTime.Ticks));
		Trace.WriteLine("Sim.Update #2 " + TotalUnPausedGameTimeInSeconds);
		if (Mode == EngineMode.Game)
		{
			The.Client.MarkPerformanceTime("before sim update", Color.Yellow);
			DateAndTime.Update(gameTime);
			TriggerSystem.Update(gameTime);
			World.Update(gameTime);
			The.Client.MarkPerformanceTime("World.Update", Color.Blue);
			entities.Update(gameTime);
			The.Client.MarkPerformanceTime("Entities.Update", Color.Beige);
			LookUp<EntityGroup, EntityGroupID>.IterateMembers(delegate(EntityGroup g)
			{
				g.Update(gameTime);
			});
			The.Client.MarkPerformanceTime("HaulingJobManager.Update", Color.Purple);
			// MOD: OwnershipMod pays households and plans their cooking when work turns to leisure.
			UWGame.Mods.OwnershipMod.OnSimTick(this);
			CycleManager.Update();
			if (IsGameOver)
			{
				IsInNormalGameLoop = true;
				return;
			}
			The.Client.MarkPerformanceTime("CycleManager.Update", Color.Red);
			CheckPerformance();
		}
		The.Map.Update(gameTime);
	}

	private void CheckPerformance()
	{
		if (performanceRegulator.IsReady() && (float)WaitingAgents.Count >= GameData.Instance.Constants.NumberOfAgentsWatingToTriggerAlert)
		{
			double num = The.Sim.WaitingAgents.Average((KeyValuePair<EntityID, Tuple<WaitingFor, double>> a) => TotalUnPausedGameTimeInSeconds - a.Value.Item2);
			if (num > (double)GameData.Instance.Constants.AverageAgentWatingTimeToTriggerAlert && base.Controller.Options.ShowPerformanceWarning)
			{
				The.Client.AddLogEvent(The.Client.Log.GeneralEvent, null, string.Format(UWGame.Locale.Text("Warning: Slowdown detected. Average agent waiting time: {0:N1}s"), num), UWGame.ClientSide.Log.Priority.High);
			}
		}
	}

	public Entity GetRepresentativeEntity()
	{
		if (PlaySite.PlayerAllegiance.Persons.Count != 0)
		{
			return PlaySite.PlayerAllegiance.Persons.FirstOrDefault((Entity p) => p.IsOnPlaySite());
		}
		List<PointTreeDweller<Entity>> pointObjectList = null;
		The.AgentQuadTree.GetAllObjects(ref pointObjectList);
		if (pointObjectList != null && pointObjectList.Count > 0)
		{
			return pointObjectList[0].ObjectAndPosition.First;
		}
		return null;
	}

	public override void Draw(GameTime gameTime)
	{
	}
}
