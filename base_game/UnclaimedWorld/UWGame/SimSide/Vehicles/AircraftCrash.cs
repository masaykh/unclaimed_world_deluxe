using System.Collections.Generic;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.AI.Activities;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Body;
using UWGame.SimSide.Entities.Containers.Components;
using UWGame.SimSide.Entities.Locomotors;

namespace UWGame.SimSide.Vehicles;

/// <summary>
/// BASE: an aircraft whose pilot collapses or dies in the air falls, instead of hovering where he
/// went down forever (issue #26). Only the pilot's flight goals (GoalTakeoff, GoalFlyToPosition,
/// GoalLand) ever moved an aircraft, and his goals end when he collapses or dies.
/// NEW: flight-critical failure uses the same fall and impact mechanics.
///
/// Lars's design (PR #30): the pilot's Brain is told - Message.MessageTypes.Collapse where a
/// collapse starts (Entity.UpdateBiological, GoalThink on HitAndCollapse), Message.MessageTypes.Die
/// from Entity.Kill - and the flight goal in front hears it first and calls <see cref="PilotDown"/>,
/// which switches the aircraft to the BallisticLocomotor its EntityType defines. The arrows use the
/// same locomotor, so the fall is saved and loaded with the Locomotor and needs no goal.
///
/// The numbers below are first guesses, named to be tuned.
/// </summary>
public static class AircraftCrash
{
    // NEW: visual estimates, not measured soil physics; impact scales with vertical energy,
    // sliding with frictional work per second. Terrain moisture suppresses both.
    public static float ImpactDustIntensity(float verticalSpeed, float dustFactor)
    {
        return 2f * MathHelper.Clamp(Severity(verticalSpeed), 0f, 1f) * MathHelper.Clamp(dustFactor, 0f, 1f);
    }

    public static float SlidingDustIntensity(float speed, float friction, float dustFactor)
    {
        return MathHelper.Clamp(speed * friction / (0.5f * GameData.Instance.Constants.AircraftCrash.ReferenceImpactSpeed), 0f, 1f)
            * MathHelper.Clamp(dustFactor, 0f, 1f);
    }

    /// <summary>True for the two messages that mean the pilot has stopped flying: Collapse and Die.</summary>
    public static bool IsPilotDown(Message message)
    {
        return message.MessageType == Message.MessageTypes.Collapse
            || message.MessageType == Message.MessageTypes.Die;
    }

    /// <summary>
    /// Called by the flight goals (GoalTakeoff, GoalFlyToPosition, GoalLand) from HandleMessage: on
    /// Collapse or Die, the aircraft <paramref name="pilot"/> is flying starts to fall, if it is in
    /// the air. Returns whether it did. The goals do not consume the message: GoalThink still has
    /// to put the pilot's collapse goals in place.
    /// </summary>
    public static bool PilotDown(Entity pilot, Message message)
    {
        if (!IsPilotDown(message))
        {
            return false;
        }
        Entity aircraft = AircraftLosingItsPilot(pilot);
        return aircraft != null && Start(aircraft);
    }

    /// <summary>The aircraft <paramref name="pilot"/> is flying, if he is its pilot and it is in the air.</summary>
    public static Entity AircraftLosingItsPilot(Entity pilot)
    {
        if (!pilot.DrivingVehicle.HasValue)
        {
            return null;
        }
        Entity aircraft = Entity.FindByID(pilot.DrivingVehicle.Value);
        if (aircraft == null || !GoalExitVehicle.IsAirborne(aircraft))
        {
            return null;
        }
        return aircraft;
    }

    /// <summary>
    /// Starts the fall on the aircraft's BallisticLocomotor, carrying on at the speed and heading it
    /// was flying. Returns false if it cannot fall, or is falling already (Die after Collapse, or a
    /// flight goal and its subgoal, may both ask).
    /// </summary>
    public static bool Start(Entity aircraft)
    {
        Locomotor locomotor = aircraft.Locomotor;
        if (locomotor == null || locomotor.CurrentMoveMode == Locomotor.Mode.Ballistic
            || locomotor.CurrentMoveMode == Locomotor.Mode.Sliding)
        {
            return false;
        }

        if (locomotor.BallisticLocomotor == null)
        {
            if (aircraft.EntityType.LocomotorType?.BallisticLocomotorType == null)
            {
                return false; // an aircraft type that defines no fall (a mod's) stays where it is, as before
            }
        }

        Vector3 velocity = new Vector3(aircraft.FacingNormal.X, aircraft.FacingNormal.Y, 0f) * locomotor.MoveSpeed;
        locomotor.MoveSpeed = 0f;
        if (locomotor.VTOLLocomotor != null)
        {
            locomotor.VTOLLocomotor.VerticalSpeed = 0f; // the flight goals' climb is not the fall's
        }
        locomotor.BallisticLocomotor.Drop(velocity, GameData.Instance.Constants.AircraftCrash.FallGravity);
        // NEW: the planned ride ends immediately, including when its pilot dies before impact.
        PassengerPickupActivity.ForDriver(aircraft.Vehicle?.DrivenBy, aircraft.EntityID)?.End();
        The.Client?.LogAircraftCrashing(aircraft); // NEW
        return true;
    }

    // NEW: a crashed aircraft that has stopped moving no longer has a pilot, and its passengers' ride is over.
    public static void Stopped(Entity aircraft)
    {
        VehicleContainer vehicle = aircraft.Vehicle;
        if (vehicle == null)
        {
            return;
        }

        // the pilot's own goals have failed already, so tell the others before he joins them
        PassengerPickupActivity.ForDriver(vehicle.DrivenBy, aircraft.EntityID)?.End();
        foreach (Entity passenger in vehicle.Passengers.ToArray())
        {
            passenger.SendMessage(new Message(vehicle.DrivenBy, Message.MessageTypes.RideCrashed, null));
        }
        vehicle.MakeDriverPassenger();
    }

    /// <summary>Approximate average vertical deceleration in standard g, assuming a half-metre stop.</summary>
    public static float ImpactGForce(float impactSpeed)
    {
        var physics = GameData.Instance.Constants.Physics;
        float speedMetresPerSecond = MathHelper.Max(impactSpeed, 0f) / physics.WorldCoordinateUnitsPerMetre;
        return speedMetresPerSecond * speedMetresPerSecond / (2f * physics.StoppingDistanceMetres * physics.StandardGravity);
    }

    /// <summary>Impact energy relative to the reference fall, capped at twice.</summary>
    public static float Severity(float impactSpeed)
    {
        return MathHelper.Clamp(ImpactGForce(impactSpeed) / ImpactGForce(GameData.Instance.Constants.AircraftCrash.ReferenceImpactSpeed), 0f, 2f);
    }

    private static float RandomDamageFactor()
    {
        return 0.4f + 1.2f * (float)The.Sim.GameplayRandomGenerator.NextDouble("AircraftCrash");
    }

    /// <summary>The aircraft has hit the ground at vertical speed <paramref name="impactSpeed"/> in px/s.</summary>
    public static void Impact(Entity aircraft, float impactSpeed)
    {
        // BASE: initial impact damage uses vertical speed only; horizontal speed drives the subsequent slide.
        float gForce = ImpactGForce(impactSpeed);
        float severity = Severity(impactSpeed);
        if (severity <= 0f)
        {
            return;
        }

        // BASE: copy first; ejection and damage can remove entities from the container.
        List<Entity> contents = new List<Entity>();
        aircraft.Contains?.IterateContained(e => contents.Add(e));
        float ejectionChance = MathHelper.Clamp((gForce - GameData.Instance.Constants.AircraftCrash.EjectionThresholdG) / 25f, 0f, 0.8f);
        float injuryChance = MathHelper.Clamp(gForce / 20f, 0f, 0.95f);
        foreach (Entity contained in contents)
        {
            if (ejectionChance > 0f && The.Sim.GameplayRandomGenerator.NextDouble("AircraftCrash") < ejectionChance)
            {
                if (!aircraft.Contains.Uncontain(contained))
                {
                    aircraft.DebugLog.Add($"Aircraft crash could not eject entity {contained.ID}.");
                }
            }

            if (contained.Body != null && !contained.IsDead)
            {
                if (The.Sim.GameplayRandomGenerator.NextDouble("AircraftCrash") < injuryChance)
                {
                    BodyPart part = contained.Body.GetRandomBodyPartToHit(BodyPart.AttackDirection.Front);
                    if (part != null)
                    {
                        part.DoDamage(GameData.Instance.Constants.AircraftCrash.InjuryFractionAtReferenceSpeed * severity * RandomDamageFactor() * part.MaxHitpoints);
                    }
                }
            }
            else if (contained.Body == null && contained.Item != null)
            {
                contained.DoDamage(GameData.Instance.Constants.AircraftCrash.AircraftDamageAtReferenceSpeed * severity * RandomDamageFactor());
            }
        }

        // Entity.DoDamage applies the same amount to every part; roll separately for each leaf.
        DamageAircraft(aircraft, GameData.Instance.Constants.AircraftCrash.AircraftDamageAtReferenceSpeed * severity);

        // NEW: a crash leaves a small, independently randomized tilt on each axis.
        if (aircraft.Vehicle != null)
        {
            const float maxTiltChange = MathHelper.Pi / 36f; // five degrees
            aircraft.Vehicle.Pitch += maxTiltChange * (2f * (float)The.Sim.GameplayRandomGenerator.NextDouble("AircraftCrash") - 1f);
            aircraft.Vehicle.Roll += maxTiltChange * (2f * (float)The.Sim.GameplayRandomGenerator.NextDouble("AircraftCrash") - 1f);
        }
    }

    private static void DamageAircraft(Entity aircraft, float damage)
    {
        if (aircraft.Parts == null)
        {
            aircraft.DoDamage(damage * RandomDamageFactor());
            return;
        }

        if (aircraft.IsCompositeRoot)
        {
            aircraft.NonLivingEntity.DoIntegrityDamage(damage * RandomDamageFactor());
        }
        for (int i = aircraft.Parts.Count - 1; i >= 0; i--)
        {
            DamageAircraft(aircraft.Parts[i], damage);
        }
        aircraft.NonLivingEntity.ComputeConditionOfComposite();
    }
}
