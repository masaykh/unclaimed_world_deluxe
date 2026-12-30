using System;
using UWGame.Control.Commands;
using UWGame.SimSide.Entities;

namespace UWGame.SimSide.Commands;

/// <summary>NEW: break one aircraft part during a debug scenario, including in replays.</summary>
public sealed class BreakAircraftPart : DebugScenarioCommand
{
    public long AircraftID;
    public string PartKey;

    public BreakAircraftPart()
    {
    }

    public BreakAircraftPart(EntityID aircraftID, string partKey)
    {
        AircraftID = (long)aircraftID;
        PartKey = partKey;
    }

    protected override void ExecuteDebugScenarioCommand(bool giveClientFeedback)
    {
        Entity aircraft = Entity.FindByID((EntityID)AircraftID);
        if (aircraft?.Vehicle?.Aircraft == null || aircraft.PlaySiteLocation.Z <= 1f || aircraft.Parts == null)
        {
            throw new InvalidOperationException("Debug aircraft " + AircraftID + " is not airborne with parts.");
        }
        foreach (Entity part in aircraft.Parts)
        {
            if (part.EntityType.KeyName == PartKey && part.NonLivingEntity != null)
            {
                part.NonLivingEntity.DoConditionDamage(part.NonLivingEntity.Condition + 1f, null);
                return;
            }
        }
        throw new InvalidOperationException("Debug aircraft " + AircraftID + " has no part " + PartKey + ".");
    }
}
