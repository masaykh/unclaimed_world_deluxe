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

    /// <summary>Condition taken from each part of the aircraft at <see cref="ReferenceImpactSpeed"/>.</summary>
    public const float AircraftDamageAtReferenceSpeed = 0.5f;

    /// <summary>
    /// Each living occupant takes this fraction of one random body part's full hit points, at
    /// <see cref="ReferenceImpactSpeed"/>. A vital part brought low enough collapses him the usual way.
    /// </summary>
    public const float InjuryFractionAtReferenceSpeed = 0.6f;

    /// <summary>The speed of a fall from about 120 px at <see cref="FallGravity"/>; damage scales linearly with it, capped at twice.</summary>
    public const float ReferenceImpactSpeed = 120f;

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
        if (locomotor == null || locomotor.CurrentMoveMode == Locomotor.Mode.Ballistic)
        {
            return false;
        }
        if (locomotor.BallisticLocomotor == null)
        {
            if (aircraft.EntityType.LocomotorType?.BallisticLocomotorType == null)
            {
                return false; // an aircraft type that defines no fall (a mod's) stays where it is, as before
            }
            // A skimmer saved before its type had a BallisticLocomotorType was loaded without one
            // (Locomotor saves whichever it holds), so it is made here, once.
            locomotor.BallisticLocomotor = new BallisticLocomotor(locomotor);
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

    /// <summary>How hard a fall at <paramref name="impactSpeed"/> hits, 0 to 2.</summary>
    public static float Severity(float impactSpeed)
    {
        return MathHelper.Clamp(impactSpeed / ReferenceImpactSpeed, 0f, 2f);
    }

    /// <summary>The aircraft has hit the ground at <paramref name="impactSpeed"/> px/s.</summary>
    public static void Impact(Entity aircraft, float impactSpeed)
    {
        float severity = Severity(impactSpeed);
        if (severity <= 0f)
        {
            return;
        }
        // The occupants first: damaging the aircraft can destroy it, and that ejects them.
        List<Entity> occupants = new List<Entity>();
        aircraft.Contains?.IterateContained(e => occupants.Add(e));
        foreach (Entity occupant in occupants)
        {
            if (occupant.IsDead || occupant.Body == null)
            {
                continue;
            }
            BodyPart part = occupant.Body.GetRandomBodyPartToHit(BodyPart.AttackDirection.Front);
            if (part != null)
            {
                part.DoDamage(InjuryFractionAtReferenceSpeed * severity * part.MaxHitpoints);
            }
        }
        aircraft.DoDamage(AircraftDamageAtReferenceSpeed * severity);
    }
}
