using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Palette;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Recent use on the context stack: after a line a player typed runs a <c>$</c>-command, or an
/// <c>@input</c> session takes a line, the system of each object that answered is pushed onto the
/// player's stack, so its palette entries rise. When that changes what is on top, or puts a system on the
/// stack that was not there, <see cref="SharpEvents.PlayerContext"/> is raised with cause <c>use</c>.
/// </summary>
public sealed class ContextUse
{
	private readonly IContextStack _stack;
	private readonly ISystemNames _systems;
	private readonly Lazy<IEventService>? _events;

	/// <summary>Records use without raising <see cref="SharpEvents.PlayerContext"/>.</summary>
	public ContextUse(IContextStack stack, ISystemNames systems) : this(stack, systems, null)
	{
	}

	/// <summary>Records use, raising <see cref="SharpEvents.PlayerContext"/> through <paramref name="events"/>.</summary>
	public ContextUse(IContextStack stack, ISystemNames systems, Lazy<IEventService>? events)
	{
		_stack = stack;
		_systems = systems;
		_events = events;
	}

	/// <summary>Pushes the systems of <paramref name="answered"/> for <paramref name="player"/>, when it is a player.</summary>
	public async ValueTask RecordAsync(AnySharpObject player, IEnumerable<DBRef> answered,
		CancellationToken cancellationToken = default)
	{
		if (!player.IsPlayer) return;
		var character = player.Object().DBRef;
		var before = _stack.Read(character);
		var pushed = new List<string>();
		foreach (var obj in answered)
		{
			var system = await _systems.SystemOfAsync(obj, cancellationToken);
			if (pushed.Contains(system, StringComparer.OrdinalIgnoreCase)) continue;
			pushed.Add(system);
			_stack.Push(character, system);
		}

		if (_events is null || pushed.Count == 0 || !Changed(before, pushed)) return;
		await _events.Value.TriggerEventAsync(SharpEvents.PlayerContext, character,
			character.ToString(), "use", string.Join(" ", pushed));
	}

	/// <summary>
	/// Whether pushing <paramref name="pushed"/> changed the stack beyond refreshing it: the newest push was not
	/// already on top, or one of them was not on the stack at all.
	/// </summary>
	private static bool Changed(IReadOnlyList<WeightedContext> before, List<string> pushed) =>
		before.Count == 0
		|| !string.Equals(before[0].Name, pushed[^1], StringComparison.OrdinalIgnoreCase)
		|| pushed.Any(name => !before.Any(context => string.Equals(context.Name, name, StringComparison.OrdinalIgnoreCase)));
}
