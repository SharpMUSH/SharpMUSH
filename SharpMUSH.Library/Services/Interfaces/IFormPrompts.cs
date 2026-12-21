using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.Models.InputSessions;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>Opens the input session that fills a form in one prompt at a time (<c>@fillform</c>).</summary>
public interface IFormInputSessions
{
	/// <summary>
	/// Opens, or moves on, the session on <paramref name="handle"/> that asks for <paramref name="fill"/>'s next answer
	/// with <paramref name="prompt"/>. Returns the error, or null.
	/// </summary>
	ValueTask<string?> StartFormAsync(long handle, string? transportSessionId, DBRef character, MString prompt, FormFill fill,
		TimeSpan timeout);
}

/// <summary>What a line typed into a form's input session does (<c>@fillform</c>).</summary>
public interface IFormPromptHandler
{
	/// <summary>Takes <paramref name="input"/> as the answer <paramref name="fill"/> asks for, or the session's timeout.</summary>
	ValueTask<CallState?> StepAsync(IMUSHCodeParser parser, InputSession session, FormFill fill, MString input, bool timeout);
}
