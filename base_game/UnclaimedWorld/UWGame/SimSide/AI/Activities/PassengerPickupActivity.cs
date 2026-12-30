using System;
using System.Collections.Generic;
using UWGame.SimSide.AI;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Vehicles;

namespace UWGame.SimSide.AI.Activities
{
    // NEW: shared ownership and lifecycle for a driver's passenger agreements.
    internal abstract class PassengerPickupActivity : Activity
    {
        protected Entity driver;
        private EntityID driverID;
        protected EntityID vehicleID;
        internal List<Passenger> PassengerItinerary = new List<Passenger>();

        protected PassengerPickupActivity() { }

        protected PassengerPickupActivity(Entity driver, EntityID vehicle) : base(null)
        {
            this.driver = driver;
            driverID = driver.EntityID;
            vehicleID = vehicle;
            MinimumMembers = 1;
            AddMember(driver);
        }

        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn);
            return sn.DoVersion(Snapshotter.Version.Original);
        }

        public override ISnapshot DoSnapshot(Snapshotter sn)
        {
            base.DoSnapshot(sn);
            if (sn.mode != Snapshotter.Mode.Load)
            {
                driverID = driver.EntityID;
            }
            driverID = sn.DoEntityID(driverID);
            vehicleID = sn.DoEntityID(vehicleID);
            PassengerItinerary = sn.DoList(PassengerItinerary);
            sn.Ignore(driver);
            return this;
        }

        public override void LoadPostProcess(Snapshotter sn)
        {
            base.LoadPostProcess(sn);
            driver = Entity.FindByID(driverID);
            if (driver == null)
                throw new InvalidOperationException("Passenger pickup activity references a missing driver.");
            foreach (Passenger passenger in PassengerItinerary)
                passenger.LoadPostProcess(sn);
        }

        internal bool IsVehicle(EntityID id) => vehicleID == id;

        public override void AddMember(Entity member)
        {
            if (member != driver)
            {
                Intelligence intelligence = member.Intelligence
                    ?? throw new InvalidOperationException("A pickup passenger requires intelligence.");
                if (intelligence.PassengerActivity != null && intelligence.PassengerActivity != this)
                    throw new InvalidOperationException("Passenger already belongs to another pickup activity.");
                intelligence.PassengerActivity = this;
            }
            base.AddMember(member);
        }

        private void ClearPassengerActivity(Entity passenger)
        {
            if (passenger?.Intelligence?.PassengerActivity == this)
                passenger.Intelligence.PassengerActivity = null;
        }

        internal static PassengerPickupActivity ForDriver(Entity driver, EntityID vehicle)
        {
            PassengerPickupActivity activity = driver?.Intelligence?.PickupActivity;
            return activity?.IsVehicle(vehicle) == true ? activity : null;
        }

        internal static void TellPassengerToGetOff(Entity driver, EntityID vehicle, Entity passenger)
        {
            PassengerPickupActivity activity = ForDriver(driver, vehicle);
            passenger.SendMessage(new Message(driver, Message.MessageTypes.GetOff, null));
            activity?.RemovePassenger(passenger);
        }

        internal bool IsPending(Entity passenger, VehicleContainer vehicle) =>
            Members.Contains(passenger) && !vehicle.Passengers.Contains(passenger);

        internal int WaitingForPassengers(VehicleContainer vehicle)
        {
            int waiting = 0;
            foreach (Passenger pickup in PassengerItinerary)
                if (IsPending(pickup.Entity, vehicle))
                    waiting++;
            return waiting;
        }

        internal virtual void CheckVehicleKnowledge()
        {
            Entity vehicle = SeenVehicle();
            if (vehicle?.Vehicle == null)
                return;

            // Boarded riders have finished waiting; a missing one has since left or been ejected.
            foreach (Passenger pickup in PassengerItinerary.ToArray())
                if (!Members.Contains(pickup.Entity) && !vehicle.Vehicle.Passengers.Contains(pickup.Entity))
                    RemovePassenger(pickup.Entity);
        }

        // NEW: the vehicle as the driver knows it: seen, or remembered at its last known location.
        protected IKnownEntityData KnownVehicle()
        {
            EntityResult result = driver.Intelligence.GetKnownData(vehicleID, out IKnownEntityData data);
            if (result == EntityResult.Destroyed)
                End();
            return result is EntityResult.SeenDirectly or EntityResult.Remembered ? data : null;
        }

        // NEW: live state such as occupancy is only read from a seen vehicle.
        protected Entity SeenVehicle() => KnownVehicle() as Entity;

        internal void PassengerFinished(Entity passenger)
        {
            if (Members.Contains(passenger))
                LeaveActivity(passenger);
            Entity vehicle = SeenVehicle();
            if (vehicle != null && !vehicle.Vehicle.Passengers.Contains(passenger)
                && PassengerItinerary.RemoveAll(pickup => pickup.Entity == passenger) > 0)
            {
                ClearPassengerActivity(passenger);
                if (PassengerItinerary.Count == 0)
                    End();
            }
        }

        internal void CancelPendingPickups()
        {
            Entity seen = SeenVehicle();
            if (HasEnded)
                return;
            VehicleContainer vehicle = seen?.Vehicle;
            foreach (Passenger pickup in PassengerItinerary.ToArray())
            {
                // Pending riders remain activity members; boarded riders have finished waiting.
                if (Members.Contains(pickup.Entity) && (vehicle == null || !vehicle.Passengers.Contains(pickup.Entity)))
                {
                    LeaveActivity(pickup.Entity);
                    PassengerItinerary.Remove(pickup);
                    ClearPassengerActivity(pickup.Entity);
                }
            }
            if (PassengerItinerary.Count == 0)
                End();
        }

        internal void RemovePassenger(Entity passenger)
        {
            PassengerItinerary.RemoveAll(pickup => pickup.Entity == passenger);
            ClearPassengerActivity(passenger);
            PassengerFinished(passenger);
            if (PassengerItinerary.Count == 0)
                End();
        }

        internal void End()
        {
            if (HasEnded)
                return;
            HasEnded = true;
            foreach (Passenger pickup in PassengerItinerary)
                ClearPassengerActivity(pickup.Entity);
            PassengerItinerary.Clear();
            while (Members.Count > 0)
            {
                Entity member = Members[Members.Count - 1];
                ClearPassengerActivity(member);
                LeaveActivity(member);
            }
            Remove();
            if (driver.Intelligence?.PickupActivity == this)
                driver.Intelligence.PickupActivity = null;
        }
    }
}
