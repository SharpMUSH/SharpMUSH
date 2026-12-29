using SharpMUSH.Library.Common;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// A connected player's <c>@hearformat</c>: how a line somebody says, poses or emits reads on that player's own
/// screen. Listeners, puppets and output captures hear the line as it was sent.
/// </summary>
public interface IHearFormatService
{
	/// <summary>
	/// <paramref name="line"/> as <paramref name="reader"/>'s HEARFORMAT writes it, <see cref="None"/> when they have
	/// none, or <see cref="Suppressed"/> when it evaluates to nothing and they are shown nothing.
	/// </summary>
	/// <param name="speaker">Who the line is from, or null when the line does not say who sent it.</param>
	ValueTask<FormattedLine> FormatAsync(DBRef reader, MString line, DBRef? speaker, INotifyService.NotificationType type);
}
