using System.Collections.Generic;
using Microsoft.Xna.Framework;
using UWGame.SimSide.AI.Goals;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Body;
using UWGame.SimSide.Entities.Locomotors;

namespace UWGame.SimSide.Vehicles;

/// <summary>
/// BASE: an aircraft whose pilot collapses or dies in the air falls, instead of hovering where he
/// went down forever (issue #26). Only the pilot's flight goals (GoalTakeoff, GoalFlyToPosition,
/// GoalLand) ever moved an aircraft, and his goals end when he collapses or dies.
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
    /// <summary>Gravity for a falling aircraft, px/s². Arrows use 10; from cruise height that is a five-second fall.</summary>
    public const double FallGravity = 60.0;

    /// <summary>Condition damage at the reference impact, before the independent random multiplier.</summary>
    public const float AircraftDamageAtReferenceSpeed = 0.5f;

    /// <summary>Fraction of a body part's hit points lost at the reference impact, before random variation.</summary>
    public const float InjuryFractionAtReferenceSpeed = 0.6f;

    /// <summary>The speed of a fall from about 120 px at <see cref="FallGravity"/>.</summary>
    public const float ReferenceImpactSpeed = 120f;

    // BASE: the model scale is 13.75 game units per metre (docs/modding.md). A half-metre
    // stopping distance is an assumed crush/ground deformation, not a measured aircraft property.
    private const float UnitsPerMetre = 13.75f;
    private const float StandardGravity = 9.81f;
    private const float StoppingDistanceMetres = 0.5f;
    private const float EjectionThresholdG = 8f;

    // NEW: common slide physics; friction and yaw response belong to the aircraft type.
    public const float MinimumSlideSpeed = 10f;
    public const float GroundGravity = StandardGravity * UnitsPerMetre;
    public const float SlideYawReferenceSpeed = 100f;
    public const float SuddenSlideStopRate = 0.15f;
    public const float SuddenStopYaw = 0.55f;

    // NEW: visual estimates, not measured soil physics; impact scales with vertical energy,
    // sliding with frictional work per second. Terrain moisture suppresses both.
    public static float ImpactDustIntensity(float verticalSpeed, float dustFactor)
    {
        return MathHelper.Clamp(Severity(verticalSpeed), 0f, 1f) * MathHelper.Clamp(dustFactor, 0f, 1f);
    }

    public static float SlidingDustIntensity(float speed, float friction, float dustFactor)
    {
        return MathHelper.Clamp(speed * friction / (0.5f * ReferenceImpactSpeed), 0f, 1f)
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
        locomotor.BallisticLocomotor.Drop(velocity, FallGravity);
        return true;
    }

    /// <summary>Approximate average vertical deceleration in standard g, assuming a half-metre stop.</summary>
    public static float ImpactGForce(float impactSpeed)
    {
        float speedMetresPerSecond = MathHelper.Max(impactSpeed, 0f) / UnitsPerMetre;
        return speedMetresPerSecond * speedMetresPerSecond / (2f * StoppingDistanceMetres * StandardGravity);
    }

    /// <summary>Impact energy relative to the reference fall, capped at twice.</summary>
    public static float Severity(float impactSpeed)
    {
        return MathHelper.Clamp(ImpactGForce(impactSpeed) / ImpactGForce(ReferenceImpactSpeed), 0f, 2f);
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
        float ejectionChance = MathHelper.Clamp((gForce - EjectionThresholdG) / 25f, 0f, 0.8f);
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
                        part.DoDamage(InjuryFractionAtReferenceSpeed * severity * RandomDamageFactor() * part.MaxHitpoints);
                    }
                }
            }
            else if (contained.Body == null && contained.Item != null)
            {
                contained.DoDamage(AircraftDamageAtReferenceSpeed * severity * RandomDamageFactor());
            }
        }

        // Entity.DoDamage applies the same amount to every part; roll separately for each leaf.
        DamageAircraft(aircraft, AircraftDamageAtReferenceSpeed * severity);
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
