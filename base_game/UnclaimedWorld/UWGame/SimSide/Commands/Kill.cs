using System;
using UWGame.Control.Commands;
using UWGame.SimSide.Entities;

namespace UWGame.SimSide.Commands;

/// <summary>NEW: immediately kill a living entity in a debug scenario.</summary>
public sealed class Kill : DebugScenarioCommand
{
    public long EntityID;

    public Kill()
    {
    }

    public Kill(EntityID entityID)
    {
        EntityID = (long)entityID;
    }

    protected override void ExecuteDebugScenarioCommand(bool giveClientFeedback)
    {
        Entity entity = Entity.FindByID((EntityID)EntityID);
        if (entity == null || entity.IsDead || entity.EntityType.BiologicalType == null)
        {
            throw new InvalidOperationException("Debug Kill target " + EntityID + " is not a living entity.");
        }
        entity.Kill(null);
    }
}
