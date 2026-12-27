using System;
using System.Collections.Generic;

namespace UWGame.Control.Commands;

/// <summary>NEW: commands scheduled by a debug scenario, ordered by unpaused simulation time.</summary>
public sealed class DebugScenarioCommandQueue
{
    private readonly List<(TimeSpan Time, Func<Command> CreateCommand)> commands = new List<(TimeSpan, Func<Command>)>();

    public void Enqueue(TimeSpan time, Command command)
    {
        if (command == null)
        {
            throw new ArgumentNullException(nameof(command));
        }
        Enqueue(time, () => command);
    }

    // NEW: a later command can use an ID assigned by an earlier queued command.
    public void Enqueue(TimeSpan time, Func<Command> createCommand)
    {
        if (time < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }
        if (createCommand == null)
        {
            throw new ArgumentNullException(nameof(createCommand));
        }
        int index = 0;
        while (index < commands.Count && commands[index].Time <= time)
        {
            index++;
        }
        commands.Insert(index, (time, createCommand));
    }

    public bool TryDequeue(TimeSpan time, out Command command)
    {
        if (commands.Count == 0 || commands[0].Time > time)
        {
            command = null;
            return false;
        }
        command = commands[0].CreateCommand() ?? throw new InvalidOperationException("A debug scenario command factory returned null.");
        commands.RemoveAt(0);
        return true;
    }
}
