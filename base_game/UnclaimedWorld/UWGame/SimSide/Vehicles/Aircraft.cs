using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Entities.Locomotors;
using UWGame.SimSide.Snapshots;

namespace UWGame.SimSide.Vehicles;

/// <summary>
/// NEW: simulation-side aircraft animation state and flight-condition checks.
/// </summary>
public class Aircraft : ISnapshot
{
	public float RightDuctFanAngle;

	public float LeftDuctFanAngle;

	public float PropellerSpeed;

	// NEW: only configured flight-critical parts, not the aggregate broken-part flag, stop flight.
	public static bool HasFlightCriticalFailure(Entity aircraft)
	{
		if (aircraft.Integrity.HasValue && aircraft.Integrity.Value <= 0f)
		{
			return true;
		}

		var requiredParts = (aircraft.EntityType.ContainerType as VehicleContainerType)?.Aircraft?.FlightCriticalParts;
		if (requiredParts == null)
		{
			return false;
		}

		foreach (var requirement in requiredParts)
		{
			int working = 0;
			if (aircraft.Parts != null)
			{
				foreach (Entity part in aircraft.Parts)
				{
					if (part.EntityType.KeyName == requirement.Key && Entity.IsFunctional(part))
					{
						working++;
					}
				}
			}
			if (working < requirement.Value)
			{
				return true;
			}
		}
		return false;
	}

	// NEW: flight goals must not steer while the crash locomotor owns the aircraft.
	public static bool CheckAircraftFlightCondition(Entity aircraft, out bool crashInProgress)
	{
		Locomotor.Mode mode = aircraft.Locomotor.CurrentMoveMode;
		crashInProgress = mode == Locomotor.Mode.Ballistic || mode == Locomotor.Mode.Sliding;
		if (crashInProgress)
		{
			return false;
		}
		if (!HasFlightCriticalFailure(aircraft))
		{
			return true;
		}
		crashInProgress = GoalExitVehicle.IsAirborne(aircraft) && AircraftCrash.Start(aircraft);
		if (crashInProgress)
		{
			// Only here: a pilot who collapsed or died (AircraftCrash.PilotDown) says nothing.
			aircraft.Vehicle?.DrivenBy?.Intelligence?.Remark("goingDown", UWGame.Locale.Text("I'm going down!"), 4f);
		}
		return false;
	}

	// NEW: duct and propeller animation moved from GoalFlyToPosition.
	public void SetFansAngle(Entity aircraft, float previousMoveSpeed, float headingDifference, float elapsedTime)
	{
		float deltaSpeed = aircraft.Locomotor.MoveSpeed - previousMoveSpeed;
		float drag = 0.5f * aircraft.Locomotor.MoveSpeed / aircraft.TravelLocomotor.NormalSpeed;
		float acceleration = deltaSpeed / elapsedTime;
		float rotate = acceleration + drag > 0
			? MathHelper.Lerp(0, MathHelper.PiOver4, acceleration / 50 + drag)
			: MathHelper.Lerp(-MathHelper.PiOver4, 0, -acceleration / 50 + drag);
		headingDifference = MathHelper.Clamp(headingDifference, -0.3f, 0.3f);
		SetLeftDuctAngle(aircraft, rotate + headingDifference, elapsedTime);
		SetRightDuctAngle(aircraft, rotate - headingDifference, elapsedTime);
	}

	public enum PropDirection { Start, Stop }

	public void UpdatePropellers(Entity aircraft, float elapsedTime, PropDirection direction)
	{
		VehicleContainerType type = (VehicleContainerType)aircraft.EntityType.ContainerType;
		float newRotate = elapsedTime * PropellerSpeed;
		float dir = direction == PropDirection.Start ? 1f : -1f;
		PropellerSpeed = MathHelper.Clamp(PropellerSpeed + dir * elapsedTime * type.Aircraft.PropellerAcceleration,
			0f, type.Aircraft.MaxPropellerSpeed);
		Matrix transform = Matrix.CreateFromYawPitchRoll(MathHelper.PiOver2, 0f, newRotate + MathHelper.PiOver2);
		aircraft.Renderable.SetModelBoneRotation("propeller_joint_right", transform);
		aircraft.Renderable.SetModelBoneRotation("propeller_joint_left", transform);
	}

	public void SetLeftDuctAngle(Entity aircraft, float rotate, float elapsedTime)
	{
		rotate -= aircraft.Vehicle.Pitch;
		// The model calls the left duct "jet_engine_joint".
		LeftDuctFanAngle = SetDuctAngle(aircraft, LeftDuctFanAngle, rotate, "jet_engine_joint", elapsedTime);
	}

	public void SetRightDuctAngle(Entity aircraft, float rotate, float elapsedTime)
	{
		rotate -= aircraft.Vehicle.Pitch;
		RightDuctFanAngle = SetDuctAngle(aircraft, RightDuctFanAngle, rotate, "jet_engine_joint_right", elapsedTime);
	}

	private static float SetDuctAngle(Entity aircraft, float currentAngle, float rotate, string duct, float elapsedTime)
	{
		VehicleContainerType type = (VehicleContainerType)aircraft.EntityType.ContainerType;
		float difference = rotate - currentAngle;
		float maxChange = elapsedTime * type.Aircraft.DuctChangeAngleSpeed;
		difference = MathHelper.Clamp(difference, -maxChange, maxChange);
		float newRotate = currentAngle + difference;
		aircraft.Renderable.SetModelBoneRotation(duct, Matrix.CreateFromYawPitchRoll(MathHelper.PiOver2, 0f, newRotate + MathHelper.PiOver2));
		return newRotate;
	}

	private Snapshotter.Version version = Snapshotter.Version.Original;

	public bool IsSnapshotted { get; set; }

	public Snapshotter.Version DoVersion(Snapshotter sn)
	{
		version = sn.DoVersion(Snapshotter.Version.VehicleSnapshotReferences);
		return version;
	}

	public ISnapshot DoSnapshot(Snapshotter sn)
	{
		RightDuctFanAngle = sn.DoFloat(RightDuctFanAngle);
		LeftDuctFanAngle = sn.DoFloat(LeftDuctFanAngle);
		PropellerSpeed = sn.DoFloat(PropellerSpeed);
		return this;
	}

	public void LoadPostProcess(Snapshotter sn)
	{
		sn.RegisterLoadPostProcessCall(this);
	}
}
