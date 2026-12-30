using System;
using System.Collections.Generic;
using System.Text;
using UWGame.SimSide.Items;
using UWGame.SimSide.Entities;
using Microsoft.Xna.Framework;
using UWGame.SimSide.Vehicles;
using UWGame.ClientSide.Renderables;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Containers.Components;//TODO DECOUPLE
using UWGame.SimSide.Maps;
using UWGame.SimSide.Systems.Triggers;
using Xclna.Xna.Animation;
namespace UWGame.SimSide.AI.Goals
{
    public class GoalTakeoff : CompositeGoal
    {
        public Entity Aircraft;
        private EntityID aircraftID;
        VehicleContainer vehicleComponent;

        /*  public Point Destination
          {
              get { return destination; }
              set
              {
                  destination = value;
                  destinationPoint = new Vector2(UWGame.SimSide.Instance.map.tileWidth * (0.5f + destination.X),
                      UWGame.SimSide.Instance.map.tileHeight * (0.5f + destination.Y));
              }

          }
          private Point destination;*/
        private Vector3 destinationPoint;
        private Point? plannedDestination;

        /// <summary>
        /// The "close enough" limit, if the tank is inside this many pixel 
        /// to it's destination it's considered at it's destination
        /// // Remember: distance is squared!
        /// </summary>
        const float atDestinationLimit = 16f;

        // TEASER XXX:
        // public const float TargetAltitude = 300f; //200f;



        public GoalTakeoff(Entity owner)
            : this(owner, null)
        {
        }

        public GoalTakeoff(Entity owner, Point? plannedDestination)
            : base(owner)
        {
            this.plannedDestination = plannedDestination;
        }

        /// <summary>
        /// when changes are made to the fields that should be snapshotted, such as type changes, addition or removal of fields, increase this version number!
        /// </summary>
        Snapshotter.Version version = Snapshotter.Version.Original;
        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn); // each class in the class hierarchy snapshots and maintains their own version.

            version = sn.DoVersion(Snapshotter.Version.AircraftPassengerRoutes);
            return version;
        }



        public override ISnapshot DoSnapshot(Snapshotter sn)
        {
            base.DoSnapshot(sn);

            // BASE: GoalMoveToPosition queues takeoff, flight and landing together, every goal is saved,
            // and Aircraft is set only in Activate - so a save while the pilot walked to the skimmer
            // or waited threw NullReferenceException here (Lars's flight audit, 2026-11-17). A goal
            // that has not started saves no aircraft: Invalid, not the default 0, which is a real
            // entity that LoadPostProcess would find. Activate looks the aircraft up again anyway.
            if (sn.mode != Snapshotter.Mode.Load)
            {
                aircraftID = Aircraft != null ? Aircraft.EntityID : EntityID.Invalid;
            }

            aircraftID = sn.DoEntityID(aircraftID);
            this.destinationPoint = sn.DoVector3(destinationPoint);
            if (version == Snapshotter.Version.VehicleAnimationRequests)
                sn.DoBool(false);
            if (version >= Snapshotter.Version.AircraftPassengerRoutes)
            {
                bool hasPlannedDestination = sn.DoBool(plannedDestination.HasValue);
                Point destination = sn.DoPoint(plannedDestination ?? Point.Zero);
                plannedDestination = hasPlannedDestination ? destination : null;
            }

            sn.Ignore(Aircraft);
            sn.Ignore(vehicleComponent);

            return this;
        }

        public GoalTakeoff()
        {
        }

        public override void LoadPostProcess(Snapshotter sn)
        {
            sn.RegisterLoadPostProcessCall(this);
            base.LoadPostProcess(sn);

            Aircraft = Entity.FindByID(aircraftID);
            vehicleComponent = Aircraft?.Vehicle;
        }

        public override bool HandleMessage(Message message)
        {
            // BASE: before the subgoals, which may consume it: a pilot who collapses or dies
            // (Collapse, Die) partway up lets the aircraft fall (AircraftCrash.PilotDown, issue #26).
            if (AircraftCrash.PilotDown(entity, message))
            {
                return false; // not consumed: GoalThink still has to react
            }

            if (ForwardMessageToFrontMostSubgoal(message))
            {
                return true;
            }

            if (message.MessageType == Message.MessageTypes.OKImOn)
            {
                return true;
            }

            // NEW: only pickup requests reach the passenger ride evaluation.
            if (message.MessageType == Message.MessageTypes.PickMeUp)
            {
                return HandlePickMeUp(message);
            }
            return false;
        }

        private bool HandlePickMeUp(Message message)
        {
            if (Aircraft == null || vehicleComponent == null || !plannedDestination.HasValue
                || StartsInTheAir(Aircraft.PlaySiteLocation.Z))
            {
                return true;
            }

            if (TryAcceptPassenger(Aircraft, message, null))
            {
                AddSubgoal(new GoalWaitForPassenger(entity, PassengerWaitSeconds, message.Sender));
            }
            return true;
        }

        /// <summary>
        /// NEW (issue #49): a ride request while the pilot is still walking to the aircraft and this
        /// goal is queued. Activate adds the wait for whoever is accepted here.
        /// </summary>
        public void HandlePickMeUpBeforeBoarding(Entity acquiredAircraft, Message message)
        {
            PassengerOrCargoSlot driversSlot = acquiredAircraft.Vehicle?.GetFreeDriversSlot();
            RegionMap footMap = GoalEvaluator.GetRegionMapAndStanceForEvaluator(entity, null, out _);
            if (!plannedDestination.HasValue || driversSlot == null || footMap == null)
            {
                return;
            }
            driversSlot.GetEntryPoints(out Vector3 entry, out _);
            float distance = 0f;
            if (footMap.GetDistance(entity, MapManager.WorldPosToSubtile(entity.AccessPoint.Value), MapManager.WorldPosToSubtile(entry),
                ref distance, false, null, false) == RegionMap.Result.OK)
            {
                TryAcceptPassenger(acquiredAircraft, message,
                    GoalEvaluator.GetEvaluatorTimeCostOfDistance(entity, distance) + PilotBoardingSeconds);
            }
        }

        /// <param name="pilotSeconds">until the pilot is seated; null when he already is.</param>
        private bool TryAcceptPassenger(Entity aircraft, Message message, double? pilotSeconds)
        {
            VehicleContainer vehicleComponent = aircraft.Vehicle;
            FromTo request = (FromTo)message.OtherInfo;
            if (vehicleComponent.Passengers.Count + vehicleComponent.WaitingForPassengers
                >= ((VehicleContainerType)aircraft.EntityType.ContainerType).MaxPassengers)
            {
                return false;
            }

            foreach (Passenger scheduledPassenger in vehicleComponent.PassengerItinerary)
            {
                if (scheduledPassenger != null && scheduledPassenger.Entity == message.Sender)
                {
                    return false;
                }
            }

            // NEW: judge the trip from the passenger's perspective, including both walking legs.
            PassengerOrCargoSlot seat = vehicleComponent.GetPlaceForNewPassenger();
            if (seat == null)
            {
                return false;
            }
            seat.GetEntryPoints(out Vector3 entry, out _);
            vehicleComponent.GetRendezvousPoint(aircraft.PlaySiteLocation, request.From, out Vector3 rendezvous);
            Vector3 landing = StoppingSpot.TryGetReserved(entity, aircraft, out Vector3 reserved)
                ? reserved : MapManager.TileToWorldPos(plannedDestination.Value);
            Entity passenger = message.Sender;
            RegionMap footMap = GoalEvaluator.GetRegionMapAndStanceForEvaluator(passenger, null, out var stance);
            if (footMap == null || !The.Map.TileIsOnMap(MapManager.WorldPosToTile(rendezvous))
                || !The.Map.TileIsOnMap(MapManager.WorldPosToTile(entry))
                || !GoalEvaluator.WorkSiteIsSafe(passenger, rendezvous, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, entry, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, landing, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, request.To, stance)
                || !IsAircraftRideWorthwhile(footMap, passenger, request.From, rendezvous, entry, landing, request.To,
                    GoalEvaluator.GetEvaluatorTimeCostOfDistance(passenger, 1f),
                    EvaluateHaulingJobs.EstimateAirTime(aircraft, landing, aircraft.PlaySiteLocation)
                        + GameData.Instance.AIConstants.EvaluatorTimePenaltyForUsingVehicles, pilotSeconds))
            {
                return false;
            }

            // BASE: send the vehicle position before the wait can activate; GoalFollowPath computes the offset.
            passenger.SendMessage(new Message(entity, Message.MessageTypes.GoToRendezvousPoint, Aircraft.PlaySiteLocation));
            QueuePassengerPickup(passenger, request.To);
            return true;
        }

        private void QueuePassengerPickup(Entity passenger, Vector3 destination)
        {
            vehicleComponent.PassengerItinerary.Add(new Passenger(null, 0, destination, passenger));
            vehicleComponent.WaitingForPassengers++;
            AddSubgoal(new GoalWaitForPassenger(entity, 12, passenger));
            // BASE: close the passenger canopy after a pickup accepted during takeoff.
            AddSubgoal(new GoalWait(entity, new List<AnimConditions>
            {
                new AnimConditions
                {
                    Action = AnimAction.Containing,
                    Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Passenger)
                }
            }, 3d, animationTargetEntity: Aircraft));
        }

        // NEW: the passenger must save more time than the pilot's estimated pickup delay.
        private const double PassengerPickupDelaySeconds = 5d;

        // The longest the seated pilot waits for each passenger.
        private const double PassengerWaitSeconds = 12d;

        // The canopy wait in GoalEnterVehicleAsDriver.
        private const double PilotBoardingSeconds = 3d;

        private static bool IsAircraftRideWorthwhile(RegionMap footMap, Entity passenger, Vector3 start,
            Vector3 rendezvous, Vector3 entry, Vector3 landing, Vector3 destination,
            double walkingSecondsPerPixel, double flightSeconds, double? pilotSeconds)
        {
            float direct = 0f, toRendezvous = 0f, toEntry = 0f, onward = 0f;
            if (footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(start), MapManager.WorldPosToSubtile(destination), ref direct, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(start), MapManager.WorldPosToSubtile(rendezvous), ref toRendezvous, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(rendezvous), MapManager.WorldPosToSubtile(entry), ref toEntry, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(landing), MapManager.WorldPosToSubtile(destination), ref onward, false, null, false) != RegionMap.Result.OK)
            {
                // A not-yet-ready map is retried on the next driven-vehicle trigger.
                return false;
            }
            double secondsToBoard = (toRendezvous + toEntry) * walkingSecondsPerPixel;
            if (pilotSeconds.HasValue)
            {
                // NEW (issue #49): both are still walking. The pilot leaves without a rider who is too
                // far behind him, and a rider who is there first waits for the pilot.
                if (secondsToBoard > pilotSeconds.Value + PassengerWaitSeconds)
                {
                    return false;
                }
                secondsToBoard = Math.Max(secondsToBoard, pilotSeconds.Value);
            }
            return secondsToBoard + onward * walkingSecondsPerPixel + flightSeconds + PassengerPickupDelaySeconds
                < direct * walkingSecondsPerPixel;
        }

        protected override void Activate()
        {
            //make sure the subgoal list is clear.
            RemoveAllSubgoals();

            if (!entity.GetDrivenVehicle(out Aircraft))
            {
                Status = Goals.Status.Failed;
                return;
            }
            vehicleComponent = Aircraft.Vehicle;
            // NEW: do not start engines or reset a crash's motion on a failed aircraft.
            if (!Vehicles.Aircraft.CheckAircraftFlightCondition(Aircraft, out bool crashInProgress))
            {
                Status = crashInProgress ? Status.Active : Status.Failed;
                return;
            }

            // BASE: a completed landing leaves one-shot stop requests on the aircraft; clear them
            // before a later takeoff so its next landing can request the clips again.
            foreach (AnimConditions condition in LandingAnimationConditions())
            {
                Aircraft.Renderable.RemoveParallelAnimationCondition(condition);
            }

            // NEW (issue #33): leaving the spot it stood on frees it for the others. Only that one -
            // when the flight's landing spot was found before the takeoff, the lock already moved there.
            if (StoppingSpot.TryGetReserved(entity, Aircraft, out Vector3 heldSpot)
                && Aircraft.MapPosition.HasValue && Maps.MapManager.WorldPosToTile(heldSpot) == Aircraft.MapPosition.Value)
            {
                StoppingSpot.Release(entity, Aircraft);
            }

            Status = Status.Active;
            /*
            destinationPoint = new Vector3(MapManager.tileSize * (0.5f + entity.MapPosition.X),
                    MapManager.tileSize * (0.5f + entity.MapPosition.Y), TargetAltitude);
            */ // NEW: use the aircraft position instead of the pilot's:
            destinationPoint = new Vector3(Aircraft.PlaySiteLocation.X, Aircraft.PlaySiteLocation.Y, Aircraft.EntityType.LocomotorType.VTOLLocomotorType.CruiseAltitude);


            /**
            Aircraft.Renderable.RenderAsModel.TryStartAnimation("driver_entry", Playback.Backwards, StartingPoint.Current, RenderAsModel.Mode.Additive);
            Aircraft.Renderable.RenderAsModel.TryStartAnimation("passenger_entry", Playback.Backwards, StartingPoint.Current, RenderAsModel.Mode.Additive);
            Aircraft.Renderable.RenderAsModel.TryStartAnimation("open_for_loading", Playback.Backwards, StartingPoint.Current, RenderAsModel.Mode.Additive);
            */

            /*  AddSubgoal(new GoalStartAnimationAndWaitForEnd(entity, Aircraft, "propeller_right_start", Playback.Forwards, StartingPoint.Current,
                   RenderAsModel.Mode.Additive, false));
              */


            // PORT FIX. Nothing finishes a flight that is cut short - GoalFlyToPosition has no
            // cleanup - so a pilot whose task was removed mid-air left the skimmer hanging there, and
            // his next flight began here with the whole ground sequence: fifteen seconds of engine and
            // door waits, in the air, before it moved (Kastuk, 2026-11-14: "pausing during flight
            // maneuvers too, wait some, then switching to another task"). Already in the air, the
            // engines are running and the doors shut: climb at once, from a standstill rather than
            // the speed the cut-short flight left behind.
            if (StartsInTheAir(Aircraft.PlaySiteLocation.Z))
            {
                Aircraft.Locomotor.MoveSpeed = 0f;
                // BASE: the vertical speed too. A landing cut short left it descending, and this climb
                // began at that downward speed, with 30 px/s per second to turn it round (Lars's flight audit,
                // 2026-11-17). A speed, not a position: nothing jumps.
                Aircraft.Locomotor.VTOLLocomotor.VerticalSpeed = 0f;
                return;
            }

            // BASE: a pilot already in the aircraft may not have a driven-vehicle trigger.
            entity.AttachTrigger(new Trigger(entity, null, GameData.Instance.AllTriggerTypes["drivenVehicle"]));

            // BASE: wait for passengers reserved to board before starting the engines.
            int passengersToWaitFor = vehicleComponent.WaitingForPassengers;
            foreach (Passenger passenger in vehicleComponent.PassengerItinerary)
            {
                if (passengersToWaitFor == 0)
                {
                    break;
                }

                if (passenger != null && passenger.Entity != null && !vehicleComponent.Passengers.Contains(passenger.Entity))
                {
                    AddSubgoal(new GoalWaitForPassenger(entity, PassengerWaitSeconds, passenger.Entity));
                    passengersToWaitFor--;
                }
            }

            // Request both engine starts and both door closures concurrently. The three-second
            // simulation delay is fixed; takeoff does not depend on client animation completion.
            AddSubgoal(new GoalWait(entity, new List<AnimConditions>(TakeoffAnimationConditions()), 3d, animationTargetEntity: Aircraft));



            //// close all doors and start the engines:
            //AddSubgoal(new GoalStartAnimationAndWaitForEnd(entity, new List<AnimationToRun>
            //{
            //    new AnimationToRun(){ 
            //         targetEntity = Aircraft,
            //         animationKey = "propeller_right_start", 
            //        AnimationStates = new AnimState[] { AnimState.Pre, AnimState.Right, AnimState.Slow },

            //         playback = Playback.Forwards, //TODO DECOUPLE
            //         startingPoint = StartingPoint.FromBeginning,
            //         mode = BlendMode.Additive, runToEndIfInterrupted = false
            //    },
            //    new AnimationToRun(){ 
            //         targetEntity = Aircraft,
            //         animationKey = "propeller_left_start", 
            //        AnimationStates = new AnimState[] { AnimState.Pre, AnimState.Left, AnimState.Slow },
            //         playback = Playback.Forwards, 
            //         startingPoint = StartingPoint.FromBeginning,
            //         mode = BlendMode.Additive, runToEndIfInterrupted = false
            //    },
            //    new AnimationToRun(){ 
            //         targetEntity = Aircraft,
            //         animationKey = "driver_entry", 
            //        AnimationStates = new AnimState[] { AnimState.Containing, AnimState.Crew },
            //         playback = Playback.Backwards, //TODO not sure why this is backwards
            //         startingPoint = StartingPoint.Current,
            //         mode = BlendMode.Additive, runToEndIfInterrupted = false
            //    },
            //    new AnimationToRun(){ 
            //         targetEntity = Aircraft,
            //         animationKey = "passenger_entry", 
            //        AnimationStates = new AnimState[] { AnimState.Containing, AnimState.Passenger },
            //         playback = Playback.Backwards, //TODO not sure why this is backwards
            //         startingPoint = StartingPoint.Current,
            //         mode = BlendMode.Additive, runToEndIfInterrupted = false
            //    },
            //    new AnimationToRun(){ 
            //         targetEntity = Aircraft,
            //         animationKey = "open_for_loading", 
            //        AnimationStates = new AnimState[] { AnimState.Open },
            //         playback = Playback.Backwards, //TODO not sure why this is backwards
            //         startingPoint = StartingPoint.Current,
            //         mode = BlendMode.Additive, runToEndIfInterrupted = false
            //    }
            //}
            //));
        }

        // NEW: takeoff reverses the cargo door's opening clip.
        public static AnimConditions CargoDoorCondition(bool close)
        {
            return new AnimConditions
            {
                Action = AnimAction.Containing,
                Modifiers = close
                    ? new BitMask64(typeof(AnimModifier), (int)AnimModifier.Cargo, (int)AnimModifier.Reverse)
                    : new BitMask64(typeof(AnimModifier), (int)AnimModifier.Cargo)
            };
        }

        // NEW: cargo opening starts on arrival and clears its request when the wait ends.
        public static GoalWait CreateCargoDoorOpenWait(Entity hauler, EntityID vehicle)
        {
            return new GoalWait(hauler, new List<AnimConditions> { CargoDoorCondition(false) }, 3d,
                vehicle);
        }

        private static IEnumerable<AnimConditions> TakeoffAnimationConditions()
        {
            yield return new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Right, (int)AnimModifier.Slow) };
            yield return new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Pre, (int)AnimModifier.Left, (int)AnimModifier.Slow) };
            yield return new AnimConditions { Action = AnimAction.Containing, Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Crew) };
            yield return new AnimConditions { Action = AnimAction.Containing, Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Passenger) };
            // NEW: clear the cargo close request with the other takeoff requests.
            yield return CargoDoorCondition(true);
        }

        public static IEnumerable<AnimConditions> LandingAnimationConditions()
        {
            yield return new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Post, (int)AnimModifier.Right, (int)AnimModifier.Slow) };
            yield return new AnimConditions { Modifiers = new BitMask64(typeof(AnimModifier), (int)AnimModifier.Post, (int)AnimModifier.Left, (int)AnimModifier.Slow) };
        }

        // PORT: GoalLand puts an aircraft down at altitude 0; anything above a pixel is still flying.
        public static bool StartsInTheAir(float altitude)
        {
            return altitude > 1f;
        }

        public static bool UpdateAircraftUpDown(float desiredMoveSpeed, Microsoft.Xna.Framework.GameTime elapsed, Entity pilot, Entity aircraft, VehicleContainer vehicleComponent, Vector3 destinationPoint)
        {
            float elapsedTime = (float)elapsed.ElapsedGameTime.TotalSeconds;

            Vector2 planeAdjustment = Vector2.Zero;
            float previousMoveSpeed = aircraft.Locomotor.VTOLLocomotor.VerticalSpeed;

            // do vertical accel/decel:
            double distToTarget = Vector3.Distance(destinationPoint, aircraft.PlaySiteLocation);
            if (distToTarget > 0)
            {
                VehicleContainerType vehicleContainerType = (VehicleContainerType)aircraft.EntityType.ContainerType;
                double speed = MathHelper.Clamp(desiredMoveSpeed,
                    previousMoveSpeed - vehicleContainerType.Aircraft.MaxVerticalAcceleration * elapsedTime,
                    previousMoveSpeed + vehicleContainerType.Aircraft.MaxVerticalAcceleration * elapsedTime);

                // decelerate:
                speed = (Math.Sign(speed)) * Math.Min(distToTarget / vehicleContainerType.Deceleration, Math.Abs(speed));

                aircraft.Locomotor.VTOLLocomotor.VerticalSpeed = (float)speed;

            }

            // make a small adjustment to x and y pos if needed:
            float maxAdjustment = 10f * elapsedTime;
            planeAdjustment.X = MathHelper.Clamp(destinationPoint.X - aircraft.PlaySiteLocation.X, -maxAdjustment, maxAdjustment);
            planeAdjustment.Y = MathHelper.Clamp(destinationPoint.Y - aircraft.PlaySiteLocation.Y, -maxAdjustment, maxAdjustment);

            // move the aircraft:  
            ////pilot.Location = aircraft.Location + new Vector3(planeAdjustment, aircraft.Locomotor.VTOLLocomotor.VerticalSpeed * elapsedTime);
            aircraft.Location = aircraft.Location + new Vector3(planeAdjustment, aircraft.Locomotor.VTOLLocomotor.VerticalSpeed * elapsedTime);


            if (aircraft.Renderable.RenderAsModel.ModelData.HasAircraftDucts)
            {
                // NEW: duct animation is owned by the aircraft component.
                vehicleComponent.Aircraft.SetLeftDuctAngle(aircraft, 0f, elapsedTime);
                vehicleComponent.Aircraft.SetRightDuctAngle(aircraft, 0f, elapsedTime);

                // use anims instead...
                //vehicleComponent.Aircraft.UpdatePropellers(aircraft, elapsedTime, Vehicles.Aircraft.PropDirection.Start);
            }

            if (Vector3.DistanceSquared(aircraft.PlaySiteLocation, destinationPoint)
                      < atDestinationLimit)
            {
                return true;     // target reached           
            }

            return false;

        }

        protected override void ProcessWhileActive(GameTime elapsed)
        {
            // NEW: check even while waiting for the ground sequence or climbing.
            if (!Vehicles.Aircraft.CheckAircraftFlightCondition(Aircraft, out bool crashInProgress))
            {
                Status = crashInProgress ? Status.Active : Status.Failed;
                return;
            }
            //if status is inactive, call Activate()
            /*   ActivateIfInactive();

               if (Status == Goals.Status.Active)
               {*/
            Status = ProcessSubgoals(elapsed);

            if (Status == Status.Completed)
            {
                // BASE: publish airborne intent while climbing; repeated sets are harmless.
                Aircraft.Renderable.AddParallelAnimationCondition(GoalFlyToPosition.AirborneAnimationCondition());
                float desiredMoveSpeed = Aircraft.EntityType.LocomotorType.VTOLLocomotorType.MaxVerticalMoveSpeed;


                if (UpdateAircraftUpDown(desiredMoveSpeed, elapsed, entity, Aircraft, vehicleComponent, destinationPoint))
                {
                    Aircraft.Locomotor.MoveSpeed = 0f;
                    Aircraft.Locomotor.VTOLLocomotor.VerticalSpeed = 0f;
                    Status = Status.Completed;
                }
                else
                {
                    AddSkimmerDust(Aircraft);

                    Status = Status.Active;
                }
            }
            /* }

             ExitIfFailedOrCompleted();

             return Status;*/
        }

        // BASE: clear airborne intent, including on interruption.
        public override void Deactivate()
        {
            if (Aircraft?.Renderable != null)
                Aircraft.Renderable.RemoveParallelAnimationCondition(GoalFlyToPosition.AirborneAnimationCondition());
            base.Deactivate();
        }

        public static void AddSkimmerDust(Entity aircraft)
        {
            float altitudeForDust = ((VehicleContainerType)aircraft.EntityType.ContainerType).Aircraft.AltitudeForDust;
            float dustIntensity = Math.Max((altitudeForDust - aircraft.PlaySiteLocation.Z) / altitudeForDust, 0f);
            dustIntensity *= The.Map.GetTile(aircraft.MapPosition.Value).GetDustFactor();

            // NEW: rotor wash and ground-contact dust use independently tunable particle systems.
            The.Client.ParticleManager.AddRotorWashDust(aircraft, aircraft.PlaySiteLocation, dustIntensity, GameData.Instance.Constants.SkimmerDustScale);
        }
    }
}
