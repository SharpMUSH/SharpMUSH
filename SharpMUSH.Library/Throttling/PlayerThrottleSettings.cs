using Mediator;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Library.Throttling;

/// <summary>
/// The limits staff set on one player with <c>@throttle</c>, kept in an attribute only the engine writes. The text is
/// <c>name=value</c> pairs separated by spaces; a limit not named is the player's roles' or the game's.
/// </summary>
public static class PlayerThrottleSettings
{
	public const string AttributeName = "THROTTLE";

	/// <summary>Its flags, as the world's attribute entry seeds them: <c>internal</c>, so softcode never sees or sets it.</summary>
	public static readonly IReadOnlyList<string> AttributeFlags = ["no_command", "no_clone", "internal"];

	/// <summary>Reads the stored text, leaving out whatever does not read.</summary>
	public static IReadOnlyDictionary<ThrottleLimit, uint> Parse(string? text)
	{
		var settings = new Dictionary<ThrottleLimit, uint>();
		foreach (var pair in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			var equals = pair.IndexOf('=');
			if (equals > 0
				&& ThrottleLimits.TryParseName(pair[..equals], out var limit)
				&& ThrottleLimits.TryParseValue(limit, pair[(equals + 1)..], out var value))
			{
				settings[limit] = value;
			}
		}

		return settings;
	}

	public static string Format(IReadOnlyDictionary<ThrottleLimit, uint> settings)
		=> string.Join(' ', ThrottleLimits.All.Where(settings.ContainsKey)
			.Select(limit => $"{ThrottleLimits.NameOf(limit)}={ThrottleLimits.Format(settings[limit])}"));

	public static async ValueTask<IReadOnlyDictionary<ThrottleLimit, uint>> ReadAsync(IMediator mediator, DBRef player,
		CancellationToken cancellationToken)
	{
		var stored = await mediator.CreateStream(new GetAttributeQuery(player, [AttributeName]), cancellationToken)
			.LastOrDefaultAsync(cancellationToken);
		// Only the engine's own copy counts, as for LiveWire.
		return Parse(stored is not null && stored.IsInternal() ? stored.Value.ToPlainText() : null);
	}

	/// <summary>Stores <paramref name="settings"/> on <paramref name="player"/>, or clears the attribute when there are none.</summary>
	public static async ValueTask WriteAsync(IMediator mediator, SharpPlayer player,
		IReadOnlyDictionary<ThrottleLimit, uint> settings, CancellationToken cancellationToken)
	{
		// Cleared first, so the value is written with the world entry's flags even over a copy someone set by hand.
		var dbref = player.Object.DBRef;
		await mediator.Send(new ClearAttributeCommand(dbref, [AttributeName]), cancellationToken);
		if (settings.Count > 0)
			await mediator.Send(new SetAttributeCommand(dbref, [AttributeName], MarkupText.Plain(Format(settings)), player), cancellationToken);
	}
}
