using System;
using System.Collections.Generic;

namespace UWGame.Control.Commands;

/// <summary>NEW: commands scheduled by a debug scenario, ordered by unpaused simulation time.</summary>
public sealed class DebugScenarioCommandQueue
{
    private readonly List<(TimeSpan Time, Command Command)> commands = new List<(TimeSpan, Command)>();

    public void Enqueue(TimeSpan time, Command command)
    {
        if (time < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }
        if (command == null)
        {
            throw new ArgumentNullException(nameof(command));
        }
        int index = 0;
        while (index < commands.Count && commands[index].Time <= time)
        {
            index++;
        }
        commands.Insert(index, (time, command));
    }

    public bool TryDequeue(TimeSpan time, out Command command)
    {
        if (commands.Count == 0 || commands[0].Time > time)
        {
            command = null;
            return false;
        }
        command = commands[0].Command;
        commands.RemoveAt(0);
        return true;
    }
}
