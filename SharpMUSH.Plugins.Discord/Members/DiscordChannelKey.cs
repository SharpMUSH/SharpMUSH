using Discord;
using MarkupString;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord.Links;

namespace SharpMUSH.Plugins.Discord.Members;

/// <summary>
/// The lock that decides who sees a linked channel on Discord: a member sees it while a character on their linked,
/// active game account passes.
/// </summary>
/// <param name="Lock">The lock, as typed in <c>@discord/restrict</c>.</param>
/// <param name="Holder">The object the lock is evaluated on, by objid; its attributes answer an evaluation lock.</param>
/// <param name="Applied">Whether the channel is hidden from everyone else now. While it is not, no game line is posted.</param>
/// <param name="Everyone">What <c>@everyone</c>'s View Channel was before the bot hid the channel; null until it has.</param>
/// <param name="BotAdded">Whether the bot gave itself View Channel, which it needs to stay in a hidden channel.</param>
/// <param name="Members">The Discord users the bot lets see the channel.</param>
/// <param name="Problem">Why the channel does not follow the lock now, or null while it does.</param>
public sealed record DiscordChannelKey(string Lock, string Holder, bool Applied = false, PermValue? Everyone = null,
	bool BotAdded = false, IReadOnlyList<ulong>? Members = null, string? Problem = null)
{
	public IReadOnlyList<ulong> Granted => Members ?? [];

	public bool SameLock(DiscordChannelKey other) => other.Lock == Lock && other.Holder == Holder;
}

/// <summary>Asks the game who passes a linked channel's lock.</summary>
public interface IDiscordKeyCheck
{
	/// <summary>Why the lock cannot be used, or null when it can.</summary>
	Task<string?> ProblemAsync(DiscordChannelKey key, CancellationToken cancellationToken);

	/// <summary>Whether the character passes the channel's lock; everyone passes a channel that has none.</summary>
	Task<bool> PassesAsync(DiscordChannelLink link, AnySharpObject character, CancellationToken cancellationToken);

	/// <summary>Whether the account is active and one of its characters passes.</summary>
	Task<bool> AccountPassesAsync(DiscordChannelLink link, string accountId, CancellationToken cancellationToken);

	/// <summary>The name of the thing that holds the lock, such as a package's object; not found when a player holds it.</summary>
	Task<Found<string>> SetByAsync(DiscordChannelKey key, CancellationToken cancellationToken);
}

/// <remarks>The host's services are resolved when first used: some are built after the plugin's.</remarks>
public sealed class DiscordKeyCheck(IServiceProvider services) : IDiscordKeyCheck
{
	public async Task<string?> ProblemAsync(DiscordChannelKey key, CancellationToken cancellationToken)
		=> await HolderAsync(key, cancellationToken) is not AnySharpObject holder
			? "The object that holds the lock is gone."
			: services.GetRequiredService<ILockService>().Validate(key.Lock, holder)
				? null
				: $"'{key.Lock}' is not a valid lock.";

	public async Task<bool> PassesAsync(DiscordChannelLink link, AnySharpObject character, CancellationToken cancellationToken)
	{
		if (link.Key is not { } key)
		{
			return true;
		}

		// A lock whose holder is gone lets nobody in.
		if (await HolderAsync(key, cancellationToken) is not AnySharpObject holder)
		{
			return false;
		}

		using var arguments = LockEvaluationArguments.Enter(new Dictionary<string, MString>
		{
			["0"] = MarkupText.Plain(link.FeedKey),
		});
		return await services.GetRequiredService<ILockService>().Evaluate(key.Lock, holder, character);
	}

	public async Task<bool> AccountPassesAsync(DiscordChannelLink link, string accountId, CancellationToken cancellationToken)
	{
		var accounts = services.GetRequiredService<IAccountService>();
		if (await accounts.GetByIdAsync(accountId, cancellationToken) is not { IsActive: true })
		{
			return false;
		}

		foreach (var character in await accounts.GetCharactersAsync(accountId, cancellationToken))
		{
			if (await PassesAsync(link, new AnySharpObject(character), cancellationToken))
			{
				return true;
			}
		}

		return false;
	}

	public async Task<Found<string>> SetByAsync(DiscordChannelKey key, CancellationToken cancellationToken)
		=> await HolderAsync(key, cancellationToken) is AnySharpObject and SharpThing thing ? thing.Object.Name : new NotFound();

	private async Task<AnyOptionalSharpObject> HolderAsync(DiscordChannelKey key, CancellationToken cancellationToken)
		=> DBRef.TryParse(key.Holder, out var parsed) && parsed is { } dbref
			? await services.GetRequiredService<IMediator>().Send(new GetObjectNodeQuery(dbref), cancellationToken)
			: new None();
}
