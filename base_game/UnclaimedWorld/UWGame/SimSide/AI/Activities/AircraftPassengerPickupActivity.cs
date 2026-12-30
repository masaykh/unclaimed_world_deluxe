using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Maps;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide.AI.Activities
{
    // NEW: the pilot and prospective passengers share this activity across their goals.
    internal sealed class AircraftPassengerPickupActivity : PassengerPickupActivity
    {
        internal const double PassengerWaitSeconds = 12d;
        private const double PassengerPickupDelaySeconds = 5d;
        private const double PilotBoardingSeconds = 3d;
        private Point destination;
        private Entity pilot => driver;

        public AircraftPassengerPickupActivity()
        {
        }

        private AircraftPassengerPickupActivity(Entity pilot, EntityID aircraft, Point destination) : base(pilot, aircraft)
        {
            this.destination = destination;
        }

        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn);
            return sn.DoVersion(Snapshotter.Version.Original);
        }

        public override ISnapshot DoSnapshot(Snapshotter sn)
        {
            base.DoSnapshot(sn);
            destination = sn.DoPoint(destination);
            return this;
        }

        internal static AircraftPassengerPickupActivity GetOrCreate(Entity pilot, EntityID aircraft, Point destination)
        {
            PassengerPickupActivity previous = pilot.Intelligence.PickupActivity;
            if (previous != null && (!previous.IsVehicle(aircraft) || !(previous is AircraftPassengerPickupActivity)))
            {
                previous.CancelPendingPickups();
                previous.End();
            }
            AircraftPassengerPickupActivity activity = pilot.Intelligence.PickupActivity as AircraftPassengerPickupActivity;
            if (activity == null)
            {
                activity = new AircraftPassengerPickupActivity(pilot, aircraft, destination);
                pilot.Intelligence.PickupActivity = activity;
            }
            activity.destination = destination;
            return activity;
        }

        internal void BeginBoarding()
        {
            HasStarted = true;
        }

        internal override void CheckVehicleKnowledge()
        {
            base.CheckVehicleKnowledge();
            // A lost pre-boarding reservation withdraws the offer for every passenger.
            if (!HasEnded && !HasStarted && driver.DrivingVehicle != vehicleID
                && driver.Intelligence.Allegiance.SharedKnowledge.GetInUseBy(vehicleID) != driver.EntityID)
                CancelPendingPickups();
        }

        internal void ReleasePassengers()
        {
            Entity aircraft = SeenVehicle();
            if (aircraft?.Vehicle == null)
                return;
            foreach (Passenger passenger in PassengerItinerary.ToArray())
            {
                if (passenger.Entity != null && aircraft.Vehicle.Passengers.Contains(passenger.Entity))
                    TellPassengerToGetOff(pilot, vehicleID, passenger.Entity);
            }
        }

        internal void BeforeBoarding(Message message)
        {
            IKnownEntityData aircraft = KnownVehicle();
            if (aircraft == null)
                return;
            PassengerOrCargoSlot driversSlot = aircraft.GetFreeDriversSlot();
            RegionMap footMap = GoalEvaluator.GetRegionMapAndStanceForEvaluator(pilot, null, out _);
            if (driversSlot == null || footMap == null || !pilot.AccessPoint.HasValue)
            {
                return;
            }

            driversSlot.GetEntryPoints(out Vector3 entry, out _);
            float distance = 0f;
            if (footMap.GetDistance(pilot, MapManager.WorldPosToSubtile(pilot.AccessPoint.Value), MapManager.WorldPosToSubtile(entry),
                ref distance, false, null, false) == RegionMap.Result.OK)
            {
                TryAccept(message, GoalEvaluator.GetEvaluatorTimeCostOfDistance(pilot, distance) + PilotBoardingSeconds);
            }
        }

        internal bool TryAccept(Message message, double? pilotSeconds)
        {
            IKnownEntityData aircraft = KnownVehicle();
            if (aircraft == null || message.Sender?.Intelligence == null
                || message.Sender.Intelligence.PassengerActivity != null)
                return false;
            VehicleContainer seen = SeenVehicle()?.Vehicle;
            Goals.FromTo request = (Goals.FromTo)message.OtherInfo;
            // NEW: nobody can have boarded unseen, so the itinerary counts the riders of an unseen aircraft.
            int riders = seen != null ? seen.Passengers.Count + WaitingForPassengers(seen) : PassengerItinerary.Count;
            if (riders >= ((VehicleContainerType)aircraft.EntityType.ContainerType).MaxPassengers)
            {
                return false;
            }

            foreach (Passenger scheduledPassenger in PassengerItinerary)
            {
                if (scheduledPassenger != null && scheduledPassenger.Entity == message.Sender)
                {
                    return false;
                }
            }

            PassengerOrCargoSlot seat = seen?.GetPlaceForNewPassenger();
            if (seen != null && seat == null)
            {
                return false;
            }
            VehicleContainer.GetRendezvousPoint(aircraft.PlaySiteLocation, request.From, out Vector3 rendezvous);
            // NEW: an unseen aircraft's entrance is unknown, so estimate boarding from the rendezvous.
            Vector3 entry = rendezvous;
            seat?.GetEntryPoints(out entry, out _);
            Vector3 landing = StoppingSpot.TryGetReserved(pilot, Entity.FindByID(vehicleID), out Vector3 reserved)
                ? reserved : MapManager.TileToWorldPos(destination);
            Entity passenger = message.Sender;
            RegionMap footMap = GoalEvaluator.GetRegionMapAndStanceForEvaluator(passenger, null, out var stance);
            if (footMap == null || !The.Map.TileIsOnMap(MapManager.WorldPosToTile(rendezvous))
                || !The.Map.TileIsOnMap(MapManager.WorldPosToTile(entry))
                || !GoalEvaluator.WorkSiteIsSafe(passenger, rendezvous, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, entry, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, landing, stance)
                || !GoalEvaluator.WorkSiteIsSafe(passenger, request.To, stance)
                || !IsRideWorthwhile(footMap, passenger, request.From, rendezvous, entry, landing, request.To,
                    GoalEvaluator.GetEvaluatorTimeCostOfDistance(passenger, 1f),
                    // NEW: no vehicle-use penalty for joining a flight; the pickup delay is its cost.
                    EvaluateHaulingJobs.EstimateAirTime(aircraft, landing, aircraft.PlaySiteLocation), pilotSeconds))
            {
                return false;
            }

            // Reserve before notifying the passenger, whose message handler can run synchronously.
            Passenger pickup = new Passenger(null, 0, request.To, passenger);
            PassengerItinerary.Add(pickup);
            AddMember(passenger);
            if (!passenger.SendMessage(new Message(pilot, Message.MessageTypes.GoToRendezvousPoint, aircraft.PlaySiteLocation)))
            {
                RemovePassenger(passenger);
                return false;
            }
            return true;
        }

        private static bool IsRideWorthwhile(RegionMap footMap, Entity passenger, Vector3 start,
            Vector3 rendezvous, Vector3 entry, Vector3 landing, Vector3 destination,
            double walkingSecondsPerPixel, double flightSeconds, double? pilotSeconds)
        {
            float direct = 0f, toRendezvous = 0f, toEntry = 0f, onward = 0f;
            if (footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(start), MapManager.WorldPosToSubtile(destination), ref direct, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(start), MapManager.WorldPosToSubtile(rendezvous), ref toRendezvous, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(rendezvous), MapManager.WorldPosToSubtile(entry), ref toEntry, false, null, false) != RegionMap.Result.OK
                || footMap.GetDistance(passenger, MapManager.WorldPosToSubtile(landing), MapManager.WorldPosToSubtile(destination), ref onward, false, null, false) != RegionMap.Result.OK)
            {
                return false;
            }
            double secondsToBoard = (toRendezvous + toEntry) * walkingSecondsPerPixel;
            if (pilotSeconds.HasValue)
            {
                if (secondsToBoard > pilotSeconds.Value + PassengerWaitSeconds)
                {
                    return false;
                }
                secondsToBoard = Math.Max(secondsToBoard, pilotSeconds.Value);
            }
            return secondsToBoard + onward * walkingSecondsPerPixel + flightSeconds + PassengerPickupDelaySeconds
                < direct * walkingSecondsPerPixel;
        }
    }
}
