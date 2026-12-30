using System;
using Microsoft.Xna.Framework;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide.Entities.Locomotors
{
    /// <summary>NEW: autonomous ground slide after an aircraft crash.</summary>
    public class SlidingLocomotor : ISnapshot
    {
        public Locomotor Parent;
        private Vector2 velocity;
        private float yawSpeed;
        private float initialSpeed;
        private float timeToSuddenStop;

        public SlidingLocomotor()
        {
            System.Diagnostics.Debug.Assert(Snapshotter.IsSnapshotting, "Never call the empty ctor.");
        }

        public SlidingLocomotor(Locomotor parent)
        {
            Parent = parent;
        }

        public void StartMoving(Vector2 horizontalVelocity)
        {
            SlidingLocomotorType type = Parent.Parent.EntityType.LocomotorType.SlidingLocomotorType;
            if (!float.IsFinite(type.Friction) || type.Friction <= 0f || !float.IsFinite(type.YawSpeed) || type.YawSpeed < 0f)
            {
                throw new InvalidOperationException("Sliding requires positive finite friction and non-negative finite yaw speed.");
            }
            float speed = horizontalVelocity.Length();
            if (!float.IsFinite(speed) || speed <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(horizontalVelocity), "A slide needs a finite, non-zero velocity.");
            }
            velocity = horizontalVelocity;
            initialSpeed = speed;
            float sign = The.Sim.GameplayRandomGenerator.NextDouble("SlidingLocomotor") < 0.5 ? -1f : 1f;
            timeToSuddenStop = (float)(-Math.Log(1.0 - The.Sim.GameplayRandomGenerator.NextDouble("SlidingLocomotor")) / GameData.Instance.Constants.AircraftCrash.SuddenSlideStopRate);
            yawSpeed = sign * type.YawSpeed * initialSpeed / GameData.Instance.Constants.AircraftCrash.SlideYawReferenceSpeed;
            Parent.MoveSpeed = initialSpeed;
            Parent.CurrentMoveMode = Locomotor.Mode.Sliding;
        }

        public void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (dt <= 0f)
            {
                return;
            }
            float speed = velocity.Length();
            float deceleration = Parent.Parent.EntityType.LocomotorType.SlidingLocomotorType.Friction * GameData.Instance.Constants.Physics.GravityInWorldCoordinateUnits;
            float movingTime = Math.Min(Math.Min(dt, speed / deceleration), timeToSuddenStop);
            bool suddenStop = timeToSuddenStop <= movingTime;
            timeToSuddenStop -= movingTime;
            float distance = speed * movingTime - 0.5f * deceleration * movingTime * movingTime;
            Vector2 direction = velocity / speed;
            Vector3 oldPosition = Parent.Parent.PlaySiteLocation;
            Vector3 position = oldPosition + new Vector3(direction * distance, 0f);
            Parent.Parent.Location = position;
            Vector2 actualPosition = Parent.Parent.PlaySiteLocation.ToVector2();
            float actualDistance = Vector2.Distance(oldPosition.ToVector2(), actualPosition);
            Parent.Parent.SetRotationAndDir(Parent.Parent.Rotation + yawSpeed * actualDistance / initialSpeed);
            if (actualDistance > 0f)
            {
                // NEW: bounded rocking follows actual slide distance, retaining the impact tilt at rest.
                float distanceBefore = (initialSpeed * initialSpeed - speed * speed) / (2f * deceleration);
                float distanceAfter = distanceBefore + actualDistance;
                var vehicle = Parent.Parent.Vehicle;
                if (vehicle != null)
                {
                    vehicle.Pitch += MathHelper.ToRadians(2.5f) * ((float)Math.Sin(distanceAfter * MathHelper.TwoPi / 40f) - (float)Math.Sin(distanceBefore * MathHelper.TwoPi / 40f));
                    vehicle.Roll += MathHelper.ToRadians(3f) * ((float)Math.Sin(distanceAfter * MathHelper.TwoPi / 60f) - (float)Math.Sin(distanceBefore * MathHelper.TwoPi / 60f));
                }
                float dustFactor = The.Map.GetTile(Parent.Parent.MapPosition.Value).GetDustFactor();
                float intensity = AircraftCrash.SlidingDustIntensity(actualDistance / movingTime,
                    Parent.Parent.EntityType.LocomotorType.SlidingLocomotorType.Friction, dustFactor);
                The.Client.ParticleManager.AddAircraftSlidingDust(Parent.Parent, intensity);
            }

            float nextSpeed = Math.Max(0f, speed - deceleration * movingTime);
            velocity = direction * nextSpeed;
            Parent.MoveSpeed = nextSpeed;
            bool hitMapEdge = Vector2.DistanceSquared(actualPosition, position.ToVector2()) > 0.01f;
            suddenStop |= hitMapEdge;
            if (suddenStop)
            {
                float sign = yawSpeed < 0f ? -1f : 1f;
                Parent.Parent.SetRotationAndDir(Parent.Parent.Rotation + sign * GameData.Instance.Constants.AircraftCrash.SuddenStopYaw);
            }
            if (suddenStop || nextSpeed <= 0f)
            {
                velocity = Vector2.Zero;
                Parent.MoveSpeed = 0f;
                Parent.CurrentMoveMode = Locomotor.Mode.None;
                AircraftCrash.Stopped(Parent.Parent);
                Parent.OnDestinationReached();
            }
        }

        public bool IsSnapshotted { get; set; }

        public Snapshotter.Version DoVersion(Snapshotter sn) => sn.DoVersion(Snapshotter.Version.Original);

        public ISnapshot DoSnapshot(Snapshotter sn)
        {
            velocity = sn.DoVector2(velocity);
            yawSpeed = sn.DoFloat(yawSpeed);
            initialSpeed = sn.DoFloat(initialSpeed);
            timeToSuddenStop = sn.DoFloat(timeToSuddenStop);
            sn.Ignore(Parent);
            return this;
        }

        public void LoadPostProcess(Snapshotter sn) => sn.RegisterLoadPostProcessCall(this);
    }
}
