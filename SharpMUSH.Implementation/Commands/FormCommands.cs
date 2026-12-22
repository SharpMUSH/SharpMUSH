using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

/// <summary>
/// Filling in forms made by <c>form()</c> and <c>formtrigger()</c>: <c>@fill</c> asks for the answers one prompt at a
/// time. The web portal draws the form and sends it as a frame of its own (<c>FormService.SendAsync</c>).
/// </summary>
public partial class Commands
{
	/// <summary><c>@fill &lt;id&gt;</c>: fills in a form one question at a time, for a client that cannot draw it.</summary>
	[SharpCommand(Name = "@FILL", Switches = [], Behavior = CB.Default | CB.NoParse, MinArgs = 1, MaxArgs = 1,
		ParameterNames = ["id"])]
	public async ValueTask<Option<CallState>> FormFill(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (CurrentConnection(parser) is not { } connection)
		{
			var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
			await NotifyService.Notify(executor, "Only a connected player can fill in a form.");
			return new None();
		}
		await Forms.FillAsync(connection.Handle, Transport(parser, connection), SocketArgument(parser));
		return new None();
	}

	private static string? Transport(IMUSHCodeParser parser, Library.Services.Interfaces.IConnectionService.ConnectionData connection)
		=> parser.CurrentState.ConnectionSessionId ?? connection.Metadata.GetValueOrDefault("SessionId");
}
