using System;
using UWGame.SimSide.Entities;
using Microsoft.Xna.Framework;
using UWGame.SimSide.Vehicles;
using Xclna.Xna.Animation;
using UWGame.ClientSide.Renderables;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Snapshots;
namespace UWGame.SimSide.AI.Goals
{

    public class GoalFlyToPosition : Goal
    {
        bool isAtTarget = false;

        public Entity Aircraft;
        private EntityID aircraftID;

        private bool hasLoweredLandingGear = false;

        public Point Destination
        {
            get { return destination; }
            set
            {
                destination = value;
                destinationPoint = new Vector2(MapManager.tileSize * (0.5f + destination.X),
                    MapManager.tileSize * (0.5f + destination.Y));
            }

        }
        private Point destination;
        private Vector2 destinationPoint;

        /// <summary>
        /// The "close enough" limit, if the tank is inside this many pixel 
        /// to it's destination it's considered at it's destination
        /// </summary>
        const float atDestinationLimit = 16f;


        public GoalFlyToPosition(Entity owner, Point destination)
            : base(owner)
        {
            Destination = destination;
        }

        /// <summary>
        /// NEW (issue #33): a flight to a spot StoppingSpot.Find chose and reserved. On the way the
        /// spot is looked at again (Lars: "check the lz regularly, and more often as the distance
        /// closes. Abort if it is no longer suitable"); when it no longer is, Find chooses another
        /// for the same purpose near the same place. Without a purpose - the plain constructor, and
        /// every flight in an older save - nothing is re-checked, as in the studio's game.
        /// </summary>
        public GoalFlyToPosition(Entity owner, Point destination, StopPurpose purpose, Point near)
            : base(owner)
        {
            Destination = destination;
            stopPurpose = purpose;
            stopNear = near;
        }

        private StopPurpose? stopPurpose;
        private Point stopNear;
        private float secondsToRecheck;

        /// <summary>
        /// when changes are made to the fields that should be snapshotted, such as type changes, addition or removal of fields, increase this version number!
        /// </summary>
        Snapshotter.Version version = Snapshotter.Version.Original;
        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn); // each class in the class hierarchy snapshots and maintains their own version.

            version = sn.DoVersion(Snapshotter.Version.StoppingSpots); // increase this number and make sure to add repair code in DoSnapshot to bring older versions up to this new version!
            return version;
        }



        public override ISnapshot DoSnapshot(Snapshotter sn)
        {
            base.DoSnapshot(sn);

            this.isAtTarget = sn.DoBool(isAtTarget);
            // BASE: as in GoalTakeoff.DoSnapshot - queued behind the takeoff, this goal has no Aircraft
            // until Activate, and saving it threw NullReferenceException (Lars's flight audit,
            // 2026-11-17). Not started, it saves Invalid, which loads as no aircraft.
            if (sn.mode != Snapshotter.Mode.Load)
            {
                aircraftID = Aircraft != null ? Aircraft.EntityID : EntityID.Invalid;
            }

            aircraftID = sn.DoEntityID(aircraftID);
            this.hasLoweredLandingGear = sn.DoBool(hasLoweredLandingGear);
            this.destination = sn.DoPoint(destination);
            this.destinationPoint = sn.DoVector2(destinationPoint);
            if (version >= Snapshotter.Version.StoppingSpots)
            {
                bool hasPurpose = sn.DoBool(stopPurpose.HasValue);
                StopPurpose purpose = sn.DoEnum(stopPurpose ?? StopPurpose.Travel);
                stopPurpose = hasPurpose ? purpose : null;
                stopNear = sn.DoPoint(stopNear);
                secondsToRecheck = sn.DoFloat(secondsToRecheck);
            }

            sn.Ignore(Aircraft);

            return this;
        }

        public GoalFlyToPosition()
        {
        }

        public override void LoadPostProcess(Snapshotter sn)
        {
            sn.RegisterLoadPostProcessCall(this);
            base.LoadPostProcess(sn);

            Aircraft = Entity.FindByID(aircraftID);
        }

        public override bool IsSame(Jobs.Job job)
        {
            return false;
        }

        /// <summary>
        /// BASE: a pilot who collapses or dies (Collapse, Die) lets the aircraft fall
        /// (AircraftCrash.PilotDown, issue #26). Not consumed: GoalThink still has to react.
        /// </summary>
        public override bool HandleMessage(Message message)
        {
            AircraftCrash.PilotDown(entity, message);
            return false;
        }
        protected override void Activate()
        {
            if (!entity.GetDrivenVehicle(out Aircraft))
            {
                Status = Goals.Status.Failed;
                return;
            }

            // NEW: reject a failed aircraft before selecting steering, including after a crash.
            if (!Vehicles.Aircraft.CheckAircraftFlightCondition(Aircraft, out bool crashInProgress))
            {
                Status = crashInProgress ? Status.Active : Status.Failed;
                return;
            }
            // NEW: steering and movement belong to the VTOL locomotor.
            Aircraft.Locomotor.VTOLLocomotor.SelectSteeringType(destinationPoint);
            Status = Status.Active;
            // BASE: publish flight state; Renderable handles its client-side effects.
            Aircraft.Renderable.AddParallelAnimationCondition(AirborneAnimationCondition());

            Aircraft.Renderable.StartAdditionalAnimation("raiselandinggear", Playback.Forwards, StartingPoint.Current, BlendMode.Normal); //TODO DECOUPLE

            /*     if (UWGame.SimSide.Instance.map.TileMap[entity.MapPosition.X, entity.MapPosition.Y].ContainsItem(meal))
                 {
                     Status = Status.Active;
                     secondsToEat = Common.RandomSpread(Globals.Instance.Random, baseSecondsToEat, secondsToEatSpread);

                 }
                 else
                 {
                     // cannot get the item. Fail.
                     Status = Status.Failed;
                 }
                 */
        }

        protected override void ProcessWhileActive(GameTime elapsed)
        {
            // NEW: part failure can happen at any point in flight.
            if (!Vehicles.Aircraft.CheckAircraftFlightCondition(Aircraft, out bool crashInProgress))
            {
                Status = crashInProgress ? Status.Active : Status.Failed;
                return;
            }
            //if status is inactive, call Activate()
            // May fail if no item:
            /*   ActivateIfInactive();

               if (Status == Status.Active)
               {*/
            float elapsedTime = (float)elapsed.ElapsedGameTime.TotalSeconds;

            if (!isAtTarget)
            {
                // NEW: the goal retains destination and landing-site decisions; the locomotor flies.
                double distToTarget = Aircraft.Locomotor.VTOLLocomotor.MoveToward(destinationPoint, atDestinationLimit, elapsedTime);

                if (distToTarget < 180 && !hasLoweredLandingGear)
                { // lower landing gear
                    hasLoweredLandingGear = true;
                    Aircraft.Renderable.StartAdditionalAnimation("raiselandinggear", Playback.Backwards, StartingPoint.Current, BlendMode.Normal);
                }

                if (stopPurpose.HasValue && !RecheckSpot(elapsedTime, (float)distToTarget))
                {
                    return;
                }

                float distanceSquaredToTarget = Vector2.DistanceSquared(new Vector2(Aircraft.PlaySiteLocation.X, Aircraft.PlaySiteLocation.Y), destinationPoint);
                if (distanceSquaredToTarget < atDestinationLimit)
                {
                    Aircraft.Locomotor.VTOLLocomotor.Stop();
                    // Aircraft.Renderable.RenderAsModel.RotationSpeed = 0f;
                    isAtTarget = true;

                }
            }
            else
            {
                if (Aircraft.Locomotor.VTOLLocomotor.LevelOut(elapsedTime))
                {
                    Status = Status.Completed;
                }
            }

            /* }

             ExitIfFailedOrCompleted();

             return Status;*/
        }

        // BASE: climb, flight and descent publish the same airborne animation intent.
        public static AnimConditions AirborneAnimationCondition()
        {
            return new AnimConditions
            {
                Action = AnimAction.Moving,
                Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Airborne)
            };
        }

        // BASE: clear the airborne animation flag when flight ends.
        public override void Deactivate()
        {
            if (Aircraft?.Renderable != null)
                Aircraft.Renderable.RemoveParallelAnimationCondition(AirborneAnimationCondition());
            base.Deactivate();
        }

        /// <summary>
        /// NEW (issue #33): every StoppingSpot.RecheckInterval seconds of game time, whether the
        /// spot is still fit to land on. False when the flight is given up: the spot went bad and
        /// there is no other, so the goal fails and GoalThink chooses again - an airborne pilot with
        /// nothing to do then flies home (GoalTakeFive.TryFlyHome).
        /// OPEN (issue #33, question 3): fail, or hover and keep looking for a while.
        /// </summary>
        private bool RecheckSpot(float elapsedTime, float distToTarget)
        {
            secondsToRecheck -= elapsedTime;
            if (secondsToRecheck > 0f)
            {
                return true;
            }
            secondsToRecheck = StoppingSpot.RecheckInterval(distToTarget);

            Vector3 spot = MapManager.TileToWorldPos(destination);
            if (!StoppingSpot.TryGetReserved(entity, Aircraft, out Vector3 held) || MapManager.WorldPosToTile(held) != destination)
            {
                // An older save, or a lock dropped while nobody sat in the aircraft: take it again.
                StoppingSpot.Reserve(entity, Aircraft, spot);
            }
            if (StoppingSpot.IsSuitable(entity, Aircraft, spot))
            {
                return true;
            }

            StoppingSpot.Release(entity, Aircraft);
            if (StoppingSpot.Find(entity, Aircraft, stopNear, stopPurpose.Value, out Vector3 other))
            {
                Destination = MapManager.WorldPosToTile(other);
                return true;
            }
            // Nothing else suitable: fail, and GoalThink chooses again (Lars: "Yes, fail the goal").
            StoppingSpot.SayNoSpot(entity);
            Status = Status.Failed;
            return false;
        }

        /*   public static float TurnToFace(Vector3 position, Vector2 faceThis,
               float currentAngle, float turnSpeed, out float headingDifference)
           {
               return TurnToFace(new Vector2(position.X, position.Y), faceThis, currentAngle, turnSpeed, out headingDifference);
           }
           */
        /// <summary>
        /// Calculates the angle that an object should face, given its position, its
        /// target's position, its current angle, and its maximum turning speed.
        /// </summary>
        public static float TurnToFace(Vector3 position, Vector2 faceThis,
            float currentAngle, float turnSpeed, out float headingDifference)
        {
            // consider this diagram:
            //         C 
            //        /|
            //      /  |
            //    /    | y
            //  / o    |
            // S--------
            //     x
            // 
            // where S is the position of the spot light, C is the position of the cat,
            // and "o" is the angle that the spot light should be facing in order to 
            // point at the cat. we need to know what o is. using trig, we know that
            //      tan(theta)       = opposite / adjacent
            //      tan(o)           = y / x
            // if we take the arctan of both sides of this equation...
            //      arctan( tan(o) ) = arctan( y / x )
            //      o                = arctan( y / x )
            // so, we can use x and y to find o, our "desiredAngle."
            // x and y are just the differences in position between the two objects.
            float x = faceThis.X - position.X;
            float y = faceThis.Y - position.Y;

            // we'll use the Atan2 function. Atan will calculates the arc tangent of 
            // y / x for us, and has the added benefit that it will use the signs of x
            // and y to determine what cartesian quadrant to put the result in.
            // http://msdn2.microsoft.com/en-us/library/system.math.atan2.aspx
            float desiredAngle = (float)Math.Atan2(y, x);

            // so now we know where we WANT to be facing, and where we ARE facing...
            // if we weren't constrained by turnSpeed, this would be easy: we'd just 
            // return desiredAngle.
            // instead, we have to calculate how much we WANT to turn, and then make
            // sure that's not more than turnSpeed.

            // first, figure out how much we want to turn, using WrapAngle to get our
            // result from -Pi to Pi ( -180 degrees to 180 degrees )
            float difference = Common.WrapAngleBetweenMinusPiAndPi(desiredAngle - currentAngle);
            headingDifference = difference;

            // clamp that between -turnSpeed and turnSpeed.
            difference = MathHelper.Clamp(difference, -turnSpeed, turnSpeed);

            // so, the closest we can get to our target is currentAngle + difference.
            // return that, using WrapAngle again.
            // try this instead so we are consistent with the rotation values that we use.
            return Common.WrapAngleBetweenZeroAndTwoPi(currentAngle + difference); //Common.WrapAngleBetweenMinusPiAndPi(currentAngle + difference);
        }


        /// <summary>
        /// True when the aircraft is "close enough" to it's destination
        /// </summary>
        public bool IsAtDestination()
        {
            float distanceToDestination = Vector2.DistanceSquared(new Vector2(Aircraft.PlaySiteLocation.X, Aircraft.PlaySiteLocation.Y), destinationPoint);
            return distanceToDestination < atDestinationLimit;
        }


    }
}
