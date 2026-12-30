using System;
using System.Collections.Generic;
using System.Text;
using UWGame.SimSide.Entities;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Activities;
using UWGame.SimSide.Snapshots;
using UWGame.SimSide.Entities.Containers.Components;
namespace UWGame.SimSide.AI.Goals
{
    class GoalWaitForPassenger : Goal
    {
        double? maxPeriodInSeconds;
        double waitProgress = 0d;

        Entity passenger;
        EntityID passengerID;

        public GoalWaitForPassenger(Entity owner, double? maxPeriod, Entity passenger)
            : base(owner)
        {
            this.maxPeriodInSeconds = maxPeriod;
            this.passenger = passenger;
        }


        /// <summary>
        /// when changes are made to the fields that should be snapshotted, such as type changes, addition or removal of fields, increase this version number!
        /// </summary>
        Snapshotter.Version version = Snapshotter.Version.Original;
        public override Snapshotter.Version DoVersion(Snapshotter sn)
        {
            base.DoVersion(sn); // each class in the class hierarchy snapshots and maintains their own version.

            version = sn.DoVersion(Snapshotter.Version.VehicleSnapshotReferences); // increase this number and make sure to add repair code in DoSnapshot to bring older versions up to this new version!
            return version;
        }



        public override ISnapshot DoSnapshot(Snapshotter sn)
        {
            base.DoSnapshot(sn);

            this.maxPeriodInSeconds = sn.DoDoubleNullable(maxPeriodInSeconds);
            this.waitProgress = sn.DoDouble(waitProgress);
            if (sn.mode != Snapshotter.Mode.Load)
            {
                passengerID = passenger.EntityID;
            }
            passengerID = sn.DoEntityID(passengerID);
            sn.Ignore(passenger);

            return this;
        }

        public GoalWaitForPassenger()
        {
        }

        public override void LoadPostProcess(Snapshotter sn)
        {
            sn.RegisterLoadPostProcessCall(this);
            base.LoadPostProcess(sn);
            passenger = Entity.FindByID(passengerID);
        }

        protected override void Activate()
        {
            Status = Status.Active;

            // BASE: a passenger can board or a reservation can end while this wait is queued.
            Entity vehicle;
            if (entity.GetDrivenVehicle(out vehicle) && vehicle != null)
            {
                PassengerPickupActivity activity = PassengerPickupActivity.ForDriver(entity, vehicle.EntityID);
                if (activity == null || !activity.IsPending(passenger, vehicle.Vehicle))
                {
                    activity?.PassengerFinished(passenger);
                    Status = Status.Completed;
                    return;
                }
            }

            passenger.SendMessage(new Message(entity, Message.MessageTypes.HopOnBoard, null));
        }
        public override bool IsSame(Jobs.Job job)
        {
            return false;
        }



        protected override void ProcessWhileActive(GameTime elapsed)
        {
            /*  ActivateIfInactive();

              if (Status == Goals.Status.Active)
              {*/
            Entity vehicle;

            if (!entity.GetDrivenVehicle(out vehicle)
                || vehicle == null)
            {
                Status = Goals.Status.Failed;

                // ExitIfFailedOrCompleted();
                return; // Status;
            }

            VehicleContainer vehicleComponent = vehicle.Vehicle;

            // NEW: a boarding message may have been missed while another passenger was awaited.
            PassengerPickupActivity activity = PassengerPickupActivity.ForDriver(entity, vehicle.EntityID);
            if (activity == null || !activity.IsPending(passenger, vehicleComponent))
            {
                activity?.PassengerFinished(passenger);
                Status = Status.Completed;
                return;
            }

            if (maxPeriodInSeconds == null)
            {
                // do nothing... just wait...


            }
            else
            {
                waitProgress += elapsed.ElapsedGameTime.TotalSeconds;

                if (waitProgress > maxPeriodInSeconds)
                {
                    SetNoLongerWaiting(vehicleComponent);
                    Status = Status.Completed;
                }

            }
            /*  }

              ExitIfFailedOrCompleted();

              return Status;*/

        }

        private void SetNoLongerWaiting(VehicleContainer vehicle)
        {
            // NEW: a timed-out rider is no longer part of the activity's itinerary.
            PassengerPickupActivity.ForDriver(entity, vehicle.Parent.EntityID)?.PassengerFinished(passenger);
        }

        public override bool HandleMessage(Message message)
        {
            switch (message.MessageType)
            {
                case Message.MessageTypes.OKImOn:
                    if (message.Sender != passenger)
                    {
                        return false;
                    }

                    Entity vehicle;
                    if (!entity.GetDrivenVehicle(out vehicle)
                        || vehicle == null)
                    {
                        Status = Goals.Status.Failed;
                        return true;
                    }

                    VehicleContainer vehicleComponent = vehicle.Vehicle;

                    SetNoLongerWaiting(vehicleComponent);

                    // Stop waiting!!!
                    Status = Status.Completed;
                    return true;
            }

            return false;
        }


    }
}
