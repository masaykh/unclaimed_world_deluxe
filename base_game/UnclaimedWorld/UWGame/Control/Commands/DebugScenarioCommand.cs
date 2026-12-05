using System;
using UWGame.SimSide;

namespace UWGame.Control.Commands;

/// <summary>NEW: a command that may only execute in a new debug scenario.</summary>
public abstract class DebugScenarioCommand : Command
{
    public sealed override void Execute(bool giveClientFeedback = true)
    {
        Sim sim = The.Sim;
        if (sim == null || sim.startGameMode != Sim.StartGameMode.DebugNewGame ||
            sim.StartGameParams?.StartDebugScenarioParams == null)
        {
            throw new InvalidOperationException("This command can only execute in a debug scenario.");
        }
        ExecuteDebugScenarioCommand(giveClientFeedback);
    }

    protected abstract void ExecuteDebugScenarioCommand(bool giveClientFeedback);
}
