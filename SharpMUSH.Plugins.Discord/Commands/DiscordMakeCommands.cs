using System.Collections.Immutable;
using System.Globalization;
using MarkupString;
using MarkupString.Layout;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord.Links;
using SharpMUSH.Plugins.Discord.Members;

namespace SharpMUSH.Plugins.Discord.Commands;

/// <summary>
/// <c>@discord/category</c>, <c>/create</c> and <c>/delete</c>: the bot making Discord channels in one category staff
/// choose, and deleting the ones it made.
/// </summary>
/// <remarks>
/// Making a channel waits on Discord, so its id comes later. An object that ran <c>/create</c> and has the attribute
/// <see cref="CreatedAttribute"/> gets it run once for each request, with the id or why there is none, and the name asked for.
/// </remarks>
internal static class DiscordMakeCommands
{
	/// <summary>Run on the object that asked for a channel: <c>%0</c> its id, or <c>#-1</c> and why there is none, in capitals; <c>%1</c> the name asked for.</summary>
	public const string CreatedAttribute = "DISCORD`CREATED";

	private static MString Notice(string text, NoticeKind kind) => DiscordCommandModule.Notice(text, kind);

	public static async ValueTask<Option<CallState>> CategoryAsync(IMUSHCodeParser parser, AnySharpObject executor, string argument)
	{
		var services = parser.ServiceProvider;
		var notify = services.GetRequiredService<INotifyService>();
		var settings = services.GetRequiredService<IDiscordSettingsStore>();
		var channels = services.GetRequiredService<IDiscordChannels>();
		if (argument.Length == 0)
		{
			await notify.Notify(executor, Listing(parser.HouseLook(), channels.Categories(), settings.Get().Category));
			return new CallState(settings.Get().Category?.ToString(CultureInfo.InvariantCulture) ?? "");
		}

		if (argument.Equals("off", StringComparison.OrdinalIgnoreCase))
		{
			await settings.SaveAsync(settings.Get() with { Category = null }, CancellationToken.None);
			await notify.Notify(executor, Notice("The bot creates no more channels. Those it created stay linked.", NoticeKind.Ok));
			return CallState.Empty;
		}

		if (!ulong.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
		{
			await notify.Notify(executor, Notice("@discord/category takes a category's id, or off. @discord/category alone lists them.", NoticeKind.Warn));
			return new CallState("#-1 INVALID CATEGORY ID");
		}

		switch (channels.Category(id))
		{
			case DiscordCategory category:
				await settings.SaveAsync(settings.Get() with { Category = id }, CancellationToken.None);
				await notify.Notify(executor, category.Problem is { } problem
					? Notice($"New channels go in {category.Name}, but the bot cannot create one yet: {problem}", NoticeKind.Warn)
					: Notice($"New channels go in {category.Name} on {category.GuildName}.", NoticeKind.Ok));
				return new CallState(argument);
			case Error<string> error:
				await notify.Notify(executor, Notice(error.Value, NoticeKind.Error));
				return new CallState("#-1 NO SUCH CATEGORY");
			default:
				return CallState.Empty;
		}
	}

	private static MString Listing(LayoutTheme look, IReadOnlyList<DiscordCategory> categories, ulong? chosen)
		=> ServerLayout.Build(ServerLayout.Panel(MarkupText.Plain("Discord categories"),
			ServerLayout.Body(MarkupText.Plain(chosen is null
				? "The bot creates no channels yet. @discord/category <id> chooses where it creates them."
				: "@discord/create creates channels in the chosen category. @discord/category off stops that.")),
			categories.Count == 0
				? ServerLayout.Body(MarkupText.Plain("The bot sees no categories, or is not connected."))
				: ServerLayout.Listing(
					[
						new TableColumn(MarkupText.Plain("Category")) { Wrap = false },
						new TableColumn(MarkupText.Plain("Server")) { Priority = 2 },
						new TableColumn(MarkupText.Plain("Id")) { Wrap = false },
						new TableColumn(MarkupText.Plain("State")) { Min = 10 },
					],
					categories.Select(category => ImmutableArray.Create(category.Name, category.GuildName,
						category.CategoryId.ToString(CultureInfo.InvariantCulture),
						(category.CategoryId == chosen ? "chosen" : "") + (category.Problem is { } problem
							? (category.CategoryId == chosen ? "; " : "") + problem
							: "")).AsEnumerable()))), 78, look);

	public static async ValueTask<Option<CallState>> CreateAsync(IMUSHCodeParser parser, AnySharpObject executor, string name, string lockText)
	{
		var services = parser.ServiceProvider;
		var notify = services.GetRequiredService<INotifyService>();
		var enactor = parser.CurrentState.Enactor ?? executor.Object().DBRef;
		if (name.Length is 0 or > 100)
		{
			return await RefusedAsync("@discord/create takes a name of 1 to 100 characters.", "#-1 INVALID NAME");
		}

		if (services.GetRequiredService<IDiscordSettingsStore>().Get().Category is not { } category)
		{
			return await RefusedAsync("Choose the category new channels go in first: @discord/category lists them.", "#-1 NO CATEGORY");
		}

		var objid = executor.Object().DBRef.ToString();
		var key = lockText.Length > 0 ? new DiscordChannelKey(lockText, objid) : null;
		if (key is not null && await services.GetRequiredService<IDiscordKeyCheck>().ProblemAsync(key, ExecutionBudget.CurrentToken) is { } wrong)
		{
			return await RefusedAsync(wrong, DiscordCommandModule.BadLock);
		}

		var relay = services.GetRequiredService<DiscordRelay>();
		var gate = services.GetRequiredService<IDiscordChannelGate>();
		var feeds = services.GetRequiredService<IFeedService>();
		var logger = services.GetRequiredService<ILogger<DiscordRelay>>();
		// As for linking: the answer comes outside this command's queue entry.
		using (ExecutionContext.SuppressFlow())
		{
			_ = Task.Run(() => DiscordCommandModule.AnswerAsync(notify, executor, logger, async cancellationToken =>
			{
				string? answer = null;
				try
				{
					switch (await relay.MakeAsync(category, name, objid, new SecretAuthor(objid, executor.Object().Name), key, cancellationToken))
					{
						case DiscordChannelLink link:
							// The channel exists from here on, whatever becomes of its permissions.
							answer = link.FeedKey;
							return await DiscordCommandModule.LinkedAsync(feeds, link, await gate.GateAsync(link.ChannelId, cancellationToken));
						case Error<string> error:
							answer = Failure(error.Value);
							return Notice(error.Value, NoticeKind.Error);
						default:
							return MarkupText.Empty;
					}
				}
				finally
				{
					await TellAsync(services, executor, enactor, answer ?? "#-1 THE CHANNEL COULD NOT BE CREATED", name);
				}
			}));
		}

		return CallState.Empty;

		async ValueTask<Option<CallState>> RefusedAsync(string reason, string result)
		{
			await notify.Notify(executor, Notice(reason, NoticeKind.Warn));
			await TellAsync(services, executor, enactor, Failure(reason), name);
			return new CallState(result);
		}
	}

	/// <summary>A reason as softcode errors are written: <c>#-1</c>, then capitals without a full stop.</summary>
	private static string Failure(string reason) => $"#-1 {reason.TrimEnd('.').ToUpperInvariant()}";

	/// <summary>Queues <see cref="CreatedAttribute"/> on the object that asked, when it has one.</summary>
	internal static async ValueTask TellAsync(IServiceProvider services, AnySharpObject executor, DBRef enactor, string result, string name)
	{
		if (await services.GetRequiredService<IAttributeService>().GetAttributeAsync(executor, executor, CreatedAttribute,
			IAttributeService.AttributeMode.Execute) is not SharpAttribute[] chain)
		{
			return;
		}

		var state = ParserState.RootFor(executor.Object().DBRef).ForAttributeArguments(ArgumentList.From(new Dictionary<string, CallState>
		{
			["0"] = new(result),
			["1"] = new(name),
		})) with
		{
			Enactor = enactor,
			CurrentEvaluation = new DBAttribute(executor.Object().DBRef, CreatedAttribute),
		};
		await services.GetRequiredService<ITaskScheduler>().AdmitCommandList(MarkupText.Plain(chain.Last().Value.ToPlainText()), state);
	}

	public static async ValueTask<MString> DeleteAsync(DiscordRelay relay, ulong channelId, string name, CancellationToken cancellationToken)
		=> await relay.DeleteAsync(channelId, name, cancellationToken) switch
		{
			DiscordChannelLink link => Notice($"Deleted #{link.ChannelName} on Discord. Its feed discord/{link.FeedKey} stays, with its lines.", NoticeKind.Ok),
			Error<string> error => Notice(error.Value, NoticeKind.Warn),
			_ => Notice("That channel is not linked.", NoticeKind.Warn),
		};
}
