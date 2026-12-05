using System.Collections.Generic;

namespace UWGame.Control.Commands;

/// <summary>
/// receives commands, saves them in a queue, executes them, logs the result...
/// </summary>
public class CommandInvoker
{
	private List<Command> commands = new List<Command>();

	public void Execute(Command command)
	{
		command.Execute();
	}

	public void Store(Command command)
	{
		commands.Add(command);
	}
}
