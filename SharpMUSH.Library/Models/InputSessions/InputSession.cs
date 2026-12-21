using System.Text.RegularExpressions;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Models.InputSessions;

/// <summary>A generation-bound capture, carrying full identities rather than reusable object numbers.</summary>
/// <param name="Routes">
/// What each line runs, tried in order; the first is the exit, which ends the session before its
/// attribute runs, and is also what runs at the timeout.
/// </param>
/// <param name="Caller">The %@ of the code that ran <c>@input/start</c>, which every callback keeps.</param>
public sealed record InputSession(
	Guid Id,
	IConnectionService.ConnectionData Connection,
	string? TransportSessionId,
	DBRef Character,
	DBRef Executor,
	DBRef Owner,
	DBRef Caller,
	IReadOnlyList<InputRoute> Routes,
	DateTimeOffset ExpiresAt)
{
	/// <summary>The route whose match ends the session.</summary>
	public InputRoute Exit => Routes[0];

	/// <summary>How the session's patterns match, which for <see cref="InputMatch.Program"/> is how the session behaves.</summary>
	public InputMatch Match { get; init; }

	/// <summary>
	/// The q-registers the session started with, which a <see cref="InputMatch.Program"/> hands to the attribute
	/// it runs; empty for every other session, whose callback starts with none.
	/// </summary>
	public IReadOnlyDictionary<string, MString> Registers { get; init; } = new Dictionary<string, MString>();

	/// <summary>
	/// The form this session fills in, one answer per line (<c>@fillform</c>), or null for a session whose lines run its
	/// routes. A form session has only its exit route, <c>@input/cancel</c>.
	/// </summary>
	public Models.Forms.FormFill? Form { get; init; }
}

/// <summary>
/// How a session's patterns match a line: exactly (trimmed, any case), as wildcards, or as regexps. A
/// <see cref="Program"/> session is TinyMUX's and RhostMUSH's <c>@program</c>: its one route takes any line, a
/// line that starts with <c>|</c> runs as an ordinary command without it, and it ends quietly at its timeout
/// instead of running its attribute.
/// </summary>
public enum InputMatch { Exact, Wild, Regex, Program }

/// <summary>A pattern as <c>@input/start</c> was given it, and the attribute a matching line runs.</summary>
public readonly record struct InputRouteSpec(string Pattern, DBRef Target, string Attribute);

/// <summary>
/// One pattern of a session and the attribute a line it matches runs, on <paramref name="Target"/>,
/// owned by <paramref name="TargetOwner"/> when the session started. <paramref name="Matcher"/> is the
/// compiled wildcard or regexp (<paramref name="IsRegex"/> says which, for numbering its captures); it is
/// null for an exact pattern and for <c>*</c>, which takes any line.
/// </summary>
public sealed record InputRoute(string Pattern, Regex? Matcher, bool IsRegex, DBRef Target, DBRef TargetOwner, string Attribute)
{
	public bool IsAny => Pattern == "*";
}
