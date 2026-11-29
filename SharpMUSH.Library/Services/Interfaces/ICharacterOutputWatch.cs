namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Copies what a character is told over a stretch of time, whatever command or queue entry told it. The portal's
/// debug capture guide keeps one open from start to finish, so output from queued actions is kept as well as
/// output from the command typed. Delivery to the character's connections is unaffected.
/// </summary>
public interface ICharacterOutputWatch
{
	/// <summary>
	/// Begins copying output sent to <paramref name="character"/> into <paramref name="transcript"/>, beside any
	/// other watch or capture. Dispose the returned scope to stop.
	/// </summary>
	IDisposable Watch(int character, CommandTranscript transcript);
}
