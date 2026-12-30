using System;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide.AI.Activities
{
    // NEW: ground vehicle pickup is WIP; this coordination has not been tested in gameplay.
    internal sealed class GroundVehiclePassengerPickupActivity : PassengerPickupActivity
    {
        public GroundVehiclePassengerPickupActivity() { }

        private GroundVehiclePassengerPickupActivity(Entity driver, EntityID vehicle) : base(driver, vehicle) { }

        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn);
            return sn.DoVersion(Snapshotter.Version.Original);
        }

        internal static GroundVehiclePassengerPickupActivity GetOrCreate(Entity driver, EntityID vehicle)
        {
            PassengerPickupActivity previous = driver.Intelligence.PickupActivity;
            if (previous != null && (!previous.IsVehicle(vehicle) || !(previous is GroundVehiclePassengerPickupActivity)))
            {
                previous.CancelPendingPickups();
                previous.End();
            }
            GroundVehiclePassengerPickupActivity activity = driver.Intelligence.PickupActivity as GroundVehiclePassengerPickupActivity;
            if (activity == null)
            {
                activity = new GroundVehiclePassengerPickupActivity(driver, vehicle);
                driver.Intelligence.PickupActivity = activity;
            }
            return activity;
        }

        internal bool Schedule(Passenger passenger)
        {
            Entity vehicle = SeenVehicle();
            if (vehicle?.Vehicle == null || passenger.Entity?.Intelligence == null
                || passenger.Entity.Intelligence.PassengerActivity != null
                || PassengerItinerary.Exists(existing => existing.Entity == passenger.Entity))
                return false;
            PassengerItinerary.Add(passenger);
            AddMember(passenger.Entity);
            return true;
        }

        internal void Reject(Passenger passenger)
        {
            if (PassengerItinerary.Contains(passenger))
                RemovePassenger(passenger.Entity);
        }
    }
}
