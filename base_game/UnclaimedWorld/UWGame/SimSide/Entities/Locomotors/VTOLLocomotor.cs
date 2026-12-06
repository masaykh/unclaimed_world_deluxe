using System;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide.Entities.Locomotors
{
    public class VTOLLocomotor : ISnapshot, ITravelLocomotor
    {
        public Locomotor Parent;

        public SteeringType SteeringType;

        public float VerticalSpeed;

        public float MaxAirSpeed => Parent.Parent.EntityType.LocomotorType.VTOLLocomotorType.MaxAirSpeed;

        public float NormalSpeed => MaxAirSpeed;

        public float GetTargetSpeed() => MaxAirSpeed;

        public VTOLLocomotor()
        {
            System.Diagnostics.Debug.Assert(Snapshotter.IsSnapshotting, "Never call the empty ctor.");
        }

        public VTOLLocomotor(Locomotor parent)
        {
            Parent = parent;
        }

        // NEW: flight movement and attitude moved from GoalFlyToPosition.
        private Entity Aircraft => Parent.Parent;

        public void SelectSteeringType(Vector2 destination)
        {
            Vector2 location = Aircraft.PlaySiteLocation.ToVector2();
            Vector2 facing = new Vector2(Aircraft.FacingNormal.X, Aircraft.FacingNormal.Y);
            if (Vector2.Dot(destination - location, facing) > 0)
            {
                SteeringType = IsWaypointWithinTurningRadiusAtMaxSpeed(destination)
                    ? SteeringType.SlowTurn : SteeringType.HardTurn;
            }
            else
            {
                SteeringType = SteeringType.Pivot;
            }
        }

        public double MoveToward(Vector2 destination, float atDestinationLimit, float elapsedTime)
        {
            float previousMoveSpeed = Parent.MoveSpeed;
            float desiredMoveSpeed = 0f;
            float headingDifference = 0f;
            if (SteeringType == SteeringType.HardTurn)
            {
                desiredMoveSpeed = FindMaxMoveSpeedForHardTurn(destination, elapsedTime, out headingDifference);
            }
            else if (SteeringType == SteeringType.Pivot)
            {
                desiredMoveSpeed = FindPivotSpeed(destination, elapsedTime);
            }
            else if (SteeringType == SteeringType.SlowTurn)
            {
                desiredMoveSpeed = FindSlowCircleSpeed(destination, elapsedTime, out headingDifference);
            }

            // Measure distance at aircraft height and retain enough speed to reach the destination.
            double distance = Vector2.Distance(destination, new Vector2(Aircraft.Location.Value.X, Aircraft.Location.Value.Y));
            if (distance > 0)
            {
                VehicleContainerType type = (VehicleContainerType)Aircraft.EntityType.ContainerType;
                double speed = MathHelper.Clamp(desiredMoveSpeed,
                    previousMoveSpeed - type.MaxAcceleration * elapsedTime,
                    previousMoveSpeed + type.MaxAcceleration * elapsedTime);
                speed = Math.Min((distance + atDestinationLimit) / type.Deceleration, speed);
                Parent.MoveSpeed = (float)speed;
            }

            SetPitch(previousMoveSpeed, elapsedTime);
            if (Aircraft.Renderable.RenderAsModel.ModelData.HasAircraftDucts)
            {
                Aircraft.Vehicle.Aircraft.SetFansAngle(Aircraft, previousMoveSpeed, headingDifference, elapsedTime);
            }
            Aircraft.Location = Aircraft.Location + new Vector3(Aircraft.FacingNormal.X, Aircraft.FacingNormal.Y, 0) * Parent.MoveSpeed * elapsedTime;
            return distance;
        }

        public void Stop()
        {
            Parent.MoveSpeed = 0f;
        }

        public bool LevelOut(float elapsedTime)
        {
            var vehicle = Aircraft.Vehicle;
            if (Aircraft.Renderable.RenderAsModel.ModelData.HasAircraftDucts)
            {
                vehicle.Aircraft.SetLeftDuctAngle(Aircraft, 0f, elapsedTime);
                vehicle.Aircraft.SetRightDuctAngle(Aircraft, 0f, elapsedTime);
            }

            bool rollIsZero = Common.IsEqual(vehicle.Roll, 0f);
            bool pitchIsZero = Common.IsEqual(vehicle.Pitch, 0f);
            if (rollIsZero && pitchIsZero)
            {
                vehicle.Roll = 0f;
                vehicle.Pitch = 0f;
                return true;
            }
            if (!rollIsZero)
            {
                float difference = 0f - vehicle.Roll;
                vehicle.Roll += MathHelper.Clamp(difference, -elapsedTime * 0.3f, elapsedTime * 0.3f);
            }
            if (!pitchIsZero)
            {
                float difference = 0f - vehicle.Pitch;
                vehicle.Pitch += MathHelper.Clamp(difference, -elapsedTime * 0.3f, elapsedTime * 0.3f);
            }
            return false;
        }

        private void SetPitch(float previousMoveSpeed, float elapsedTime)
        {
            VehicleContainerType type = (VehicleContainerType)Aircraft.EntityType.ContainerType;
            float acceleration = (Parent.MoveSpeed - previousMoveSpeed) / elapsedTime;
            float drag = 0.5f * Parent.MoveSpeed / Aircraft.TravelLocomotor.NormalSpeed;
            float rotate = acceleration + drag > 0
                ? MathHelper.Lerp(0, type.Aircraft.MaxPitchInRadians, acceleration / 50 + drag)
                : MathHelper.Lerp(-type.Aircraft.MaxPitchInRadians, 0, -acceleration / 50 + drag);
            float difference = rotate - Aircraft.Vehicle.Pitch;
            float maxChange = elapsedTime * type.Aircraft.PitchChangeSpeed;
            Aircraft.Vehicle.Pitch += MathHelper.Clamp(difference, -maxChange, maxChange);
        }

        private float FindPivotSpeed(Vector2 destination, float elapsedTime)
        {
            Parent.MoveSpeed = 0;
            float facing = GoalFlyToPosition.TurnToFace(Aircraft.PlaySiteLocation, destination,
                Aircraft.Rotation, Aircraft.EntityType.LocomotorType.MaxAngularSpeed * elapsedTime, out float difference);
            Aircraft.Rotation = facing;
            Aircraft.FacingNormal = new Vector3((float)Math.Cos(facing), (float)Math.Sin(facing), 0);
            return Math.Abs(difference) < 0.2f ? Aircraft.TravelLocomotor.NormalSpeed : 0f;
        }

        private float FindMaxMoveSpeedForHardTurn(Vector2 destination, float elapsedTime, out float headingDifference)
        {
            float speed = Aircraft.TravelLocomotor.NormalSpeed;
            if (!IsWaypointWithinTurningRadiusAtMaxSpeed(destination))
            {
                float radius = Vector2.Distance(Aircraft.PlaySiteLocation.ToVector2(), destination) / 2;
                speed = Aircraft.EntityType.LocomotorType.MaxAngularSpeed * radius;
            }
            float facing = GoalFlyToPosition.TurnToFace(Aircraft.PlaySiteLocation, destination,
                Aircraft.Rotation, Aircraft.EntityType.LocomotorType.MaxAngularSpeed * elapsedTime, out headingDifference);
            Aircraft.Rotation = facing;
            Aircraft.FacingNormal = new Vector3((float)Math.Cos(facing), (float)Math.Sin(facing), 0);
            SetRoll(headingDifference, elapsedTime);
            return speed;
        }

        private bool IsWaypointWithinTurningRadiusAtMaxSpeed(Vector2 waypoint)
        {
            // At maximum speed, a waypoint inside either turning circle requires slowing down.
            float radius = Aircraft.TravelLocomotor.NormalSpeed / Aircraft.EntityType.LocomotorType.MaxAngularSpeed;
            Vector2 orthogonal = new Vector2(Aircraft.FacingNormal.Y, -Aircraft.FacingNormal.X);
            Vector2 location = Aircraft.PlaySiteLocation.ToVector2();
            float closest = Math.Min(Vector2.Distance(waypoint, location + orthogonal * radius),
                Vector2.Distance(waypoint, location - orthogonal * radius));
            return closest >= radius;
        }

        private float FindSlowCircleSpeed(Vector2 destination, float elapsedTime, out float headingDifference)
        {
            if (!IsWaypointWithinTurningRadiusAtMaxSpeed(destination))
            {
                headingDifference = 0f;
                SteeringType = SteeringType.HardTurn;
                return Aircraft.TravelLocomotor.NormalSpeed;
            }
            float angularSpeed = Aircraft.TravelLocomotor.NormalSpeed / FindSlowCircleRadius(destination);
            float facing = GoalFlyToPosition.TurnToFace(Aircraft.PlaySiteLocation, destination,
                Aircraft.Rotation, angularSpeed * elapsedTime, out headingDifference);
            Aircraft.Rotation = facing;
            Aircraft.FacingNormal = new Vector3((float)Math.Cos(facing), (float)Math.Sin(facing), 0);
            SetRoll(headingDifference, elapsedTime);
            return Aircraft.TravelLocomotor.NormalSpeed;
        }

        private void SetRoll(float headingDifference, float elapsedTime)
        {
            VehicleContainerType type = (VehicleContainerType)Aircraft.EntityType.ContainerType;
            float desiredRoll = 5f * (Parent.MoveSpeed / Aircraft.TravelLocomotor.NormalSpeed) * headingDifference;
            float difference = desiredRoll - Aircraft.Vehicle.Roll;
            if (!Common.IsEqual(difference, 0f))
            {
                Aircraft.Vehicle.Roll += MathHelper.Clamp(difference, -0.5f * elapsedTime, 0.5f * elapsedTime);
                Aircraft.Vehicle.Roll = MathHelper.Clamp(Aircraft.Vehicle.Roll,
                    -type.Aircraft.MaxRollDegreeWhenTurning, type.Aircraft.MaxRollDegreeWhenTurning);
            }
        }

        private float FindSlowCircleRadius(Vector2 waypoint)
        {
            // The circle center lies on the perpendiculars to the heading and to the chord midpoint.
            Vector2 origin = Aircraft.PlaySiteLocation.ToVector2();
            Vector2 perpendicular = new Vector2(-Aircraft.FacingNormal.Y, Aircraft.FacingNormal.X);
            Vector2 midpoint = (waypoint - origin) / 2f;
            Vector2 midpointPerpendicular = new Vector2(-midpoint.Y, midpoint.X);
            Vector2 midpointPosition = origin + midpoint;
            Vector2 result = Vector2.Zero;
            Common.IntersectionOfTwoLines(origin, origin + 10000f * perpendicular,
                midpointPosition, midpointPosition + 10000f * midpointPerpendicular, ref result);
            return (origin - result).Length();
        }

        public bool IsSnapshotted { get; set; }

        public Snapshotter.Version DoVersion(Snapshotter sn)
        {
            return sn.DoVersion(Snapshotter.Version.Original);
        }

        public ISnapshot DoSnapshot(Snapshotter sn)
        {
            SteeringType = sn.DoEnum(SteeringType);
            VerticalSpeed = sn.DoFloat(VerticalSpeed);
            sn.Ignore(Parent);
            return this;
        }

        public void LoadPostProcess(Snapshotter sn)
        {
            sn.RegisterLoadPostProcessCall(this);
        }
    }
}
