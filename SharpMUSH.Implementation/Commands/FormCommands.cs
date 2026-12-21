using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

/// <summary>
/// Sending forms made by <c>form()</c> and <c>formtrigger()</c>: <c>PUEBLOFORM</c>, the line a client that draws the
/// form sends, and <c>@fillform</c>, which asks for the answers one prompt at a time.
/// </summary>
public partial class Commands
{
	/// <summary>
	/// <c>PUEBLOFORM ?id=&lt;id&gt;&amp;f1=&lt;answer&gt;...</c>: a filled-in form, as a Pueblo client sends one and the
	/// portal does. The answers are checked here, whatever the client checked, before the form's command runs.
	/// </summary>
	[SharpCommand(Name = "PUEBLOFORM", Switches = [], Behavior = CB.SOCKET | CB.NoParse, MinArgs = 0, MaxArgs = 0,
		ParameterNames = ["answers"])]
	public async ValueTask<Option<CallState>> PuebloForm(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		if (CurrentConnection(parser) is not { } connection) return new None();
		await Forms.SendLineAsync(connection.Handle, Transport(parser, connection), SocketArgument(parser));
		return new None();
	}

	/// <summary><c>@fillform &lt;id&gt;</c>: fills in a form one question at a time, for a client that cannot draw it.</summary>
	[SharpCommand(Name = "@FILLFORM", Switches = [], Behavior = CB.Default | CB.NoParse, MinArgs = 1, MaxArgs = 1,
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
