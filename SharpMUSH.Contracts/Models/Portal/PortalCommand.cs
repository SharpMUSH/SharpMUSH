namespace SharpMUSH.Library.Models.Portal;

/// <summary>
/// A command the web portal runs as the account session's character (<c>POST api/commands</c>).
/// </summary>
/// <param name="Command">
/// One line, run as if the character typed it: not split on semicolons, and a <c>$</c>-command it
/// matches runs in place.
/// </param>
/// <param name="Result">
/// Optional. An expression evaluated as the character right after the command, in the same queue
/// entry, so nothing else in the game runs between the two. Its value is the structured answer, for
/// a caller that needs to learn what the command made — <c>scenefocus(me)</c> after <c>+scene/create</c>.
/// <c>%&gt;</c> in it is the command's output, as for the next command of a list: <c>%&gt;</c> after <c>@dig</c>
/// is the new room.
/// </param>
/// <param name="Character">
/// Optional. The objid (<c>#N:creation</c>) of the character the caller means to act as. The command
/// runs only while the session is still bound to that character, and is refused with 409 otherwise,
/// so a flow of several requests stays with the character it started as.
/// </param>
public record PortalCommandRequest(string Command, string? Result = null, string? Character = null);

/// <summary>What a portal command answered.</summary>
/// <param name="Output">
/// Every line the character was told while the command ran, as plain text, in order. Work the command
/// queued for later (<c>@wait</c>, <c>@trigger</c>) is not part of it, nor is a page or channel line, which the
/// portal's comm feed carries.
/// </param>
/// <param name="Result">The value of <see cref="PortalCommandRequest.Result"/>, or null when none was asked for.</param>
/// <param name="Truncated">True when output past the length limit was left out of <see cref="Output"/>.</param>
public record PortalCommandResponse(IReadOnlyList<string> Output, string? Result, bool Truncated);

/// <summary>
/// An expression the web portal evaluates as the account session's character (<c>POST api/commands/eval</c>),
/// the Softcode Editor's console.
/// </summary>
/// <param name="Expression">
/// The code to evaluate, as a function body: <c>u()</c> would evaluate it the same way were it stored in an
/// attribute. It may span lines.
/// </param>
/// <param name="Arguments">
/// Optional. <c>%0</c> to <c>%9</c>, in order. Each is evaluated as the character first, as <c>u()</c>
/// evaluates its arguments in its caller.
/// </param>
/// <param name="Object">
/// Optional. The dbref number of an object the character controls, to evaluate as: <c>%!</c> and <c>me</c>
/// are that object, while <c>%#</c> and <c>%@</c> stay the character, as when the character calls
/// <c>u()</c> on one of the object's attributes. Without it the expression runs as the character.
/// </param>
/// <param name="Character">Optional. The objid of the character the caller means to act as; see <see cref="PortalCommandRequest.Character"/>.</param>
public record PortalEvalRequest(string Expression, IReadOnlyList<string>? Arguments = null, int? Object = null, string? Character = null);

/// <summary>One command of a <see cref="PortalCommandBatchRequest"/>.</summary>
/// <param name="Command">One line, as in <see cref="PortalCommandRequest.Command"/>.</param>
/// <param name="Result">An expression evaluated right after it, as in <see cref="PortalCommandRequest.Result"/>.</param>
/// <param name="Expect">
/// The value <paramref name="Result"/> must have; the batch stops after the first command where it does not. An objid counts as its
/// dbref, and <c>#-1</c> is any error. Null means that it must be a dbref or objid.
/// </param>
/// <param name="Keep">
/// Optional. A name, such as <c>new:1</c>: later commands and expressions of the batch that hold <c>{new:1}</c> get this command's result there.
/// </param>
public sealed partial record PortalCommandStep(string Command, string Result, string? Expect, string? Keep = null)
{
	/// <summary>Whether <paramref name="read"/>, the value of <see cref="Result"/>, is as expected.</summary>
	public bool Worked(string? read)
	{
		var value = read?.Trim() ?? "";
		return Expect switch
		{
			null => IsDbref(value),
			"#-1" => value.StartsWith("#-1", StringComparison.Ordinal),
			{ } expect => (IsDbref(value) ? value.Split(':')[0] : value) == expect,
		};
	}

	/// <summary>Whether <paramref name="value"/> is a dbref or an objid (<c>#84:1793148715366</c>).</summary>
	public static bool IsDbref(string? value) => value is not null && Dbref().IsMatch(value.Trim());

	/// <summary><paramref name="text"/> with the results in <paramref name="kept"/> in place of their names in braces.</summary>
	public static string Resolve(string text, IReadOnlyDictionary<string, string> kept) => kept.Count == 0
		? text
		: Name().Replace(text, match => kept.GetValueOrDefault(match.Groups[1].Value) ?? match.Value);

	[System.Text.RegularExpressions.GeneratedRegex(@"^#\d+(:\d+)?$")]
	private static partial System.Text.RegularExpressions.Regex Dbref();

	[System.Text.RegularExpressions.GeneratedRegex(@"\{([a-z]+:\d+)\}")]
	private static partial System.Text.RegularExpressions.Regex Name();
}

/// <summary>
/// Commands the web portal runs one after another as the account session's character (<c>POST api/commands/batch</c>), so that a long plan
/// does not wait for the network between any two. Each is a queue entry of its own.
/// </summary>
/// <param name="Character">Optional. The objid of the character the caller means to act as; see <see cref="PortalCommandRequest.Character"/>.</param>
/// <param name="Id">
/// Optional. A name of the caller's own for this batch, such as a GUID. Sending the same batch again under it, after an answer that never
/// arrived, runs only the commands that have not run, and answers for all of them. The server remembers it for ten minutes, until it restarts.
/// </param>
public sealed record PortalCommandBatchRequest(IReadOnlyList<PortalCommandStep> Steps, string? Character = null, string? Id = null)
{
	/// <summary>The longest <see cref="Id"/>.</summary>
	public const int MaxIdLength = 64;

	/// <summary>The most commands one request may hold.</summary>
	public const int MaxSteps = 100;
}

/// <summary>What the commands of a batch answered.</summary>
/// <param name="Answers">The answer of each command that ran, in order. The last one may not be as expected; no command after it ran.</param>
/// <param name="Refused">Why the next command was not run, when the game refused it before it ran; null otherwise.</param>
/// <param name="Busy">The refusal is for sending too much too fast: the same command may be sent again a little later.</param>
public sealed record PortalCommandBatchResponse(IReadOnlyList<PortalCommandResponse> Answers, string? Refused = null, bool Busy = false);
