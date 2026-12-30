using System;
using System.Collections.Generic;
using System.Linq;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Snapshots;

namespace UWGame.SimSide.AI.Activities;

// BASE: activities have lookup IDs so shared references can be snapshotted without duplicating them.
public enum ActivityID : long
{
	Invalid = long.MaxValue,
	Max = Invalid,
	First = 1
}

public class Activity : ISnapshot, ILookUp<Activity, ActivityID>
{
	public List<Entity> Members = new List<Entity>();

	public bool HasStarted;

	public bool HasEnded;

	public int MinimumMembers = 2;

	private List<Activity> listOfJobs;
	private List<EntityID> snapshotMembers;
	private static ActivityID idCounter = ActivityID.First;
	private ActivityID id = ActivityID.Invalid;

	public ActivityID ID => id;
	public int LoadPostProcessOrder => 0;
	public bool IsSnapshotted { get; set; }

	public Activity()
	{
	}

	public Activity(List<Activity> BelongsTo)
	{
		AddToLookup();
		if (BelongsTo != null)
		{
			listOfJobs = BelongsTo;
			listOfJobs.Add(this);
		}
	}

	internal void RestoreOwner(List<Activity> owner)
	{
		listOfJobs = owner;
	}

	public ActivityID GetUniqueID()
	{
		if (idCounter >= ActivityID.Max - 1)
			throw new InvalidOperationException("Activity IDs have been exhausted.");
		return ++idCounter;
	}

	public void AddToLookup()
	{
		id = GetUniqueID();
		LookUp<Activity, ActivityID>.Add(id, this);
	}

	public void RemoveIDEntry() => LookUp<Activity, ActivityID>.Remove(this);
	public void SetInvalid() => id = ActivityID.Invalid;
	void ILookUp<Activity, ActivityID>.ResetIDCounter() { }
	public static void ResetIDCounter() => idCounter = ActivityID.First;
	void ILookUp<Activity, ActivityID>.CreateLookupCollection() { }

	internal static void SnapshotIDCounter(Snapshotter sn)
	{
		ActivityID savedCounter = sn.DoEnum(idCounter);
		if (sn.mode == Snapshotter.Mode.Load && (savedCounter < idCounter || savedCounter >= ActivityID.Invalid))
			throw new InvalidOperationException("Snapshot contains an invalid activity ID counter.");
		idCounter = savedCounter;
	}

	public static void CreateLookupCollection()
	{
		LookUp<Activity, ActivityID>.Create();
		LookUp<Activity, ActivityID>.SetPerformSnapshot(false);
		LookUp<Activity, ActivityID>.SetClearedWithGame(true);
	}

	public virtual Snapshotter.Version DoVersion(Snapshotter sn)
	{
		return sn.DoVersion(Snapshotter.Version.ActivityReferences);
	}

	public virtual ISnapshot DoSnapshot(Snapshotter sn)
	{
		id = sn.DoEnum(id);
		if (sn.mode == Snapshotter.Mode.Load)
		{
			if (id < ActivityID.First || id >= ActivityID.Invalid)
				throw new InvalidOperationException("Snapshot contains an invalid activity ID.");
			LookUp<Activity, ActivityID>.Add(id, this);
			if (id > idCounter)
				idCounter = id;
		}
		if (sn.mode != Snapshotter.Mode.Load)
			snapshotMembers = Members.Select(member => member.EntityID).ToList();
		snapshotMembers = sn.DoList(snapshotMembers);
		HasStarted = sn.DoBool(HasStarted);
		HasEnded = sn.DoBool(HasEnded);
		MinimumMembers = sn.DoInt32(MinimumMembers);
		sn.Ignore(Members);
		sn.Ignore(listOfJobs);
		return this;
	}

	public virtual void LoadPostProcess(Snapshotter sn)
	{
		sn.RegisterLoadPostProcessCall(this);
		Members = snapshotMembers.Select(Entity.FindByID).Where(member => member != null).ToList();
	}

	public void Remove()
	{
		if (listOfJobs != null)
		{
			listOfJobs.Remove(this);
		}
		if (id != ActivityID.Invalid)
			RemoveIDEntry();
	}

	public virtual void AddMember(Entity member)
	{
		Members.Add(member);
	}

	public virtual void LeaveActivity(Entity entity)
	{
		if (Members.Contains(entity))
		{
			Members.Remove(entity);
		}
		if (Members.Count < MinimumMembers)
		{
			Remove();
		}
	}

	public void SendMessageToEveryoneElse(Entity self, Message message)
	{
		foreach (Entity member in Members)
		{
			if (member != self)
			{
				member.SendMessage(message);
			}
		}
	}
}
