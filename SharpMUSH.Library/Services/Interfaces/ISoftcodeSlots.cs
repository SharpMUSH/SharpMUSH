using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Library.Services.Interfaces;

/// <summary>
/// Runs softcode for a plugin that lets packages, or an object of the game, decide something: what fills one of the plugin's slots
/// that accepts attributes (<c>slots:</c> with <c>accepts: attribute</c>, package format 1.35), or one attribute of an object. Added in
/// plugin contract 4.4.0.
/// </summary>
/// <remarks>
/// Softcode runs as the object that holds it, with the enactor as <c>%#</c>. It reads each argument by its name, <c>%&lt;token&gt;</c>, and by
/// its place, <c>%0</c> on. What is asked for an
/// answer is evaluated as a function, at once: all of it together may use the time one queue entry may (<c>queue_entry_cpu_time</c>), or
/// what is left of that when softcode asked in the first place. What is told something runs as commands, each a queue entry of its own.
/// </remarks>
public interface ISoftcodeSlots
{
	/// <summary>The packages that fill <paramref name="slot"/> (<c>tabletop/check</c>), in the order they run: the administrator's.</summary>
	ValueTask<IReadOnlyList<string>> PackagesAsync(string slot, CancellationToken cancellationToken = default);

	/// <summary>
	/// Runs what fills <paramref name="slot"/>, one package after the other. A caller that stops reading stops the rest from running,
	/// as a check does after the first refusal.
	/// </summary>
	/// <param name="slot">The slot's full name, <c>tabletop/check</c>.</param>
	/// <param name="enactor">Whose doing it is: <c>%#</c>.</param>
	/// <param name="arguments">What the softcode is given.</param>
	/// <param name="package">Only this package's, when several fill the slot and the plugin has one chosen; null for all.</param>
	IAsyncEnumerable<SoftcodeSlotAnswer> RunAsync(string slot, AnySharpObject enactor, IReadOnlyList<SoftcodeArgument> arguments,
		string? package = null, CancellationToken cancellationToken = default);

	/// <summary>Runs <paramref name="attribute"/> of <paramref name="holder"/>, its own or its parents'.</summary>
	Task<SoftcodeAnswer> RunAttributeAsync(AnySharpObject holder, string attribute, AnySharpObject enactor,
		IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default);

	/// <summary>Queues what fills <paramref name="slot"/> as commands, one entry a package, and waits for none of them.</summary>
	/// <param name="slot">The slot's full name, <c>tabletop/event</c>.</param>
	/// <param name="enactor">Whose doing it is: <c>%#</c>.</param>
	/// <param name="arguments">What the softcode is given.</param>
	ValueTask QueueAsync(string slot, AnySharpObject enactor, IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default);

	/// <summary>Queues <paramref name="attribute"/> of <paramref name="holder"/> as commands, its own or its parents'; nothing when there is none.</summary>
	ValueTask QueueAttributeAsync(AnySharpObject holder, string attribute, AnySharpObject enactor,
		IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default);
}

/// <summary>Something a plugin gives softcode: <c>%&lt;name&gt;</c>, and <c>%0</c> on by its place among the others.</summary>
/// <param name="Name">Its name, which is no number.</param>
/// <param name="Value">What it is.</param>
public readonly record struct SoftcodeArgument(string Name, string Value);

/// <summary>What one package's softcode in a slot answered.</summary>
/// <param name="Package">The package's id.</param>
public sealed record SoftcodeSlotAnswer(string Package, SoftcodeAnswer Answer);

/// <summary>
/// What softcode answered: its text without colours or spaces around it, which is empty when it had nothing to say; that there is none to
/// run; or why it failed. An answer that begins with <c>#-</c> is a failure, as it is everywhere in softcode, and so is running out
/// of time.
/// </summary>
public union SoftcodeAnswer(string, NotFound, Error<string>);
