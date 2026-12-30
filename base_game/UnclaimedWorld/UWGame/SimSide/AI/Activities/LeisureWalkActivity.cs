using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace UWGame.SimSide.AI.Activities;

public class LeisureWalkActivity : GroupMoveActivity
{
	// BASE: the snapshotter constructs the concrete activity type during loading.
	public LeisureWalkActivity()
	{
	}

	public LeisureWalkActivity(List<Activity> addToList, Vector3 destination)
		: base(addToList, destination)
	{
	}
}
