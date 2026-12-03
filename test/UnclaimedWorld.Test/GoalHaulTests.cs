using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Jobs;
using UWGame.SimSide.Processes;

namespace UnclaimedWorld.Test;

[TestClass]
public sealed class GoalHaulTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type HaulType = typeof(Goal).Assembly.GetType("UWGame.SimSide.AI.Goals.GoalHaul")!;

    private static CompositeGoal Haul(HaulingJob job)
    {
        var goal = (CompositeGoal)Activator.CreateInstance(HaulType)!;
        HaulType.GetField("job", Instance)!.SetValue(goal, job);
        return goal;
    }

    private static HaulingJobSpecificItem Job(float x = 0, float y = 0) => new()
    {
        Item = (EntityID)1,
        ToLocation = new Vector3(x, y, 0)
    };

    private static void Enqueue(CompositeGoal parent, CompositeGoal child)
    {
        object queue = HaulType.GetField("goalsToNest", Instance)!.GetValue(parent)!;
        queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new object[] { child });
    }

    private static void AddNested(CompositeGoal parent, CompositeGoal child) =>
        ((IList)HaulType.GetField("addedNestedGoals", Instance)!.GetValue(parent)!).Add(child);

    private static bool Flag(CompositeGoal goal, string name) => (bool)HaulType.GetField(name, Instance)!.GetValue(goal)!;
    private static void SetFlag(CompositeGoal goal, string name, bool value) => HaulType.GetField(name, Instance)!.SetValue(goal, value);
    private static object? Invoke(CompositeGoal goal, string method, params object?[] args) =>
        HaulType.GetMethod(method, Instance)!.Invoke(goal, args);

    private static List<HaulingJob> DestinationPile(CompositeGoal goal)
    {
        var pile = new List<HaulingJob>();
        HaulType.GetField("DestinationPiledItemJobs", Instance)!.SetValue(goal, pile);
        return pile;
    }

    [TestMethod]
    public void IsSameRecognizesOwnQueuedAddedAndDestinationJobsButNotAnUnrelatedJob()
    {
        var own = Job();
        var queued = Job();
        var added = Job();
        var destination = Job();
        var goal = Haul(own);
        Enqueue(goal, Haul(queued));
        AddNested(goal, Haul(added));
        DestinationPile(goal).Add(destination);

        Assert.IsTrue(goal.IsSame(own));
        Assert.IsTrue(goal.IsSame(queued));
        Assert.IsTrue(goal.IsSame(added));
        Assert.IsTrue(goal.IsSame(destination));
        Assert.IsFalse(goal.IsSame(Job()));
    }

    [TestMethod]
    public void GoalHasJobTraversesSubgoalsAddedGoalsAndQueuedGoalsRecursively()
    {
        var goal = Haul(Job());
        var subgoal = Haul(Job());
        var added = Haul(Job());
        var queued = Haul(Job());
        var descendantJob = Job();
        Enqueue(queued, Haul(descendantJob));
        goal.Subgoals.Enqueue(subgoal);
        AddNested(goal, added);
        Enqueue(goal, queued);

        Assert.IsTrue((bool)Invoke(goal, "GoalHasJob", HaulType.GetField("job", Instance)!.GetValue(goal))!);
        Assert.IsTrue((bool)Invoke(goal, "GoalHasJob", HaulType.GetField("job", Instance)!.GetValue(subgoal))!);
        Assert.IsTrue((bool)Invoke(goal, "GoalHasJob", HaulType.GetField("job", Instance)!.GetValue(added))!);
        Assert.IsTrue((bool)Invoke(goal, "GoalHasJob", descendantJob)!);
        Assert.IsFalse((bool)Invoke(goal, "GoalHasJob", Job())!);
    }

    [TestMethod]
    public void DestinationPileIncludesConsecutiveJobsOnSameTileAndStopsAtFirstDifferentTile()
    {
        var goal = Haul(Job(1, 1));
        var pile = DestinationPile(goal);
        var sameJob = Job(47, 47);
        var otherJob = Job(48, 1);
        var laterJob = Job(2, 2);
        var same = Haul(sameJob);
        var other = Haul(otherJob);
        var later = Haul(laterJob);
        Enqueue(goal, same);
        Enqueue(goal, other);
        Enqueue(goal, later);

        Invoke(goal, "HandleItemsThatWillBePiledAtDestination");

        CollectionAssert.AreEqual(new[] { sameJob }, pile);
        Assert.IsTrue(Flag(same, "DestinationPileIsHandled"));
        Assert.IsFalse(Flag(other, "DestinationPileIsHandled"));
        Assert.IsFalse(Flag(later, "DestinationPileIsHandled"));
    }

    [TestMethod]
    public void DestinationPileMatchesStorageEntityEvenWhenStorageCompartmentsDiffer()
    {
        var outer = Job();
        outer.ToLocation = null;
        outer.ToStorage = new StorageTarget((EntityID)42, (StorageID)1);
        var nestedJob = Job();
        nestedJob.ToLocation = null;
        nestedJob.ToStorage = new StorageTarget((EntityID)42, (StorageID)2);
        var goal = Haul(outer);
        var nested = Haul(nestedJob);
        var pile = DestinationPile(goal);
        Enqueue(goal, nested);

        Invoke(goal, "HandleItemsThatWillBePiledAtDestination");

        CollectionAssert.AreEqual(new[] { nestedJob }, pile);
        Assert.IsTrue(Flag(nested, "DestinationPileIsHandled"));
    }

    [TestMethod]
    public void AlreadyHandledDestinationDoesNotAddOrMarkNestedJobs()
    {
        var goal = Haul(Job());
        var nested = Haul(Job());
        var pile = DestinationPile(goal);
        SetFlag(goal, "DestinationPileIsHandled", true);
        Enqueue(goal, nested);

        Invoke(goal, "HandleItemsThatWillBePiledAtDestination");

        Assert.IsEmpty(pile);
        Assert.IsFalse(Flag(nested, "DestinationPileIsHandled"));
    }

    [TestMethod]
    [DataRow(Message.MessageTypes.CancelJobOrItemInUse)]
    [DataRow(Message.MessageTypes.CancelJobForAIReset)]
    public void CancellationFailsGoalEvenWhenActiveChildHandlesMessage(Message.MessageTypes type)
    {
        var goal = Haul(Job());
        goal.Status = Status.Active;
        var child = new MessageGoal { Status = Status.Active };
        goal.Subgoals.Enqueue(child);

        Assert.IsTrue(goal.HandleMessage(new Message(type)));
        Assert.AreEqual(1, child.MessagesReceived);
        Assert.AreEqual(Status.Failed, goal.Status);
    }

    [TestMethod]
    public void NonCancellationMessageHandledByActiveChildDoesNotFailGoal()
    {
        var goal = Haul(Job());
        goal.Status = Status.Active;
        var child = new MessageGoal { Status = Status.Active };
        goal.Subgoals.Enqueue(child);

        Assert.IsTrue(goal.HandleMessage(new Message(Message.MessageTypes.PathFound)));
        Assert.AreEqual(1, child.MessagesReceived);
        Assert.AreEqual(Status.Active, goal.Status);
    }

    [TestMethod]
    [DataRow(Message.MessageTypes.DistanceFound)]
    [DataRow(Message.MessageTypes.DistanceFoundNoAccess)]
    public void DistanceReplyIsNotHandledWhenNotSearchingForExtraCargo(Message.MessageTypes type)
    {
        var goal = Haul(Job());
        goal.Status = Status.Active;

        Assert.IsFalse(goal.HandleMessage(new Message(type)));
        Assert.AreEqual(Status.Active, goal.Status);
    }

    [TestMethod]
    public void NestedActivationAndPreconditionsFailForMissingItem()
    {
        var job = Job();
        job.Item = null;
        var goal = Haul(job);
        SetFlag(goal, "IsOuterGoal", false);

        Assert.IsFalse((bool)Invoke(goal, "ArePreconditionsOK")!);
        Invoke(goal, "Activate");
        Assert.AreEqual(Status.Failed, goal.Status);
    }

    [TestMethod]
    public void ActiveAnyItemJobFailsIfItsItemDisappears()
    {
        var goal = Haul(new HaulingJobAnyItemOfType());
        goal.Status = Status.Active;

        Invoke(goal, "ProcessWhileActive", new GameTime());

        Assert.AreEqual(Status.Failed, goal.Status);
    }

    [TestMethod]
    [DataRow(2.999, false)]
    [DataRow(3.0, false)]
    [DataRow(3.001, true)]
    public void RecentlyHauledBonusStartsStrictlyAfterThreeSeconds(double elapsed, bool expected)
    {
        var goal = Haul(Job());
        HaulType.GetProperty("TimeSpentInTopLevelGoal", Instance)!.SetValue(goal, elapsed);

        Assert.AreEqual(expected, (bool)Invoke(goal, "GetsRecentlyHauledScoreBonus")!);
    }

    [TestMethod]
    public void BoldStanceReflectsTheRequiringProcess()
    {
        var job = Job();
        var goal = Haul(job);
        Assert.IsFalse(goal.RequiresBoldStance());
        var processJob = (ProcessJob)RuntimeHelpers.GetUninitializedObject(typeof(ProcessJob));
        processJob.ProcessType = new ProcessType { RequiresBoldStance = true };
        job.RequiredByProcessJob = processJob;
        Assert.IsTrue(goal.RequiresBoldStance());
        job.RequiredByProcessJob.ProcessType.RequiresBoldStance = false;
        Assert.IsFalse(goal.RequiresBoldStance());
    }

    private sealed class MessageGoal : Goal
    {
        public int MessagesReceived { get; private set; }
        public override bool IsSame(UWGame.SimSide.Jobs.Job job) => false;
        protected override void Activate() { }
        protected override void ProcessWhileActive(GameTime elapsed) { }
        public override bool HandleMessage(Message message)
        {
            MessagesReceived++;
            return true;
        }
    }
}
