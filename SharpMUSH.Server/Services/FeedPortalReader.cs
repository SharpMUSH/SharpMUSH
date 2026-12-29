using System.Text.Json;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>A feed kind the portal serves, and the object whose attributes shape it.</summary>
public sealed record PortalFeedKind(string Name, AnySharpObject Owner);

/// <summary>
/// Reads a feed (<c>help @feed</c>) for the portal, as one of its members: its lines, who is listening, and how far
/// the member has read. The kind's own softcode decides what each reader is shown
/// (<see cref="FeedPortalTieIns"/>), so a name the system hides from its players is hidden here.
/// </summary>
/// <remarks>
/// A line is shaped as the kind's owner with the speaker as enactor, under the queue-entry time limit, as a push of it
/// is. A line whose softcode fails, or returns nothing the portal can read, is left out: what is stored
/// about it may name someone the system does not.
/// </remarks>
public sealed class FeedPortalReader(
	IMediator mediator,
	IAttributeService attributeService,
	IMUSHCodeParser parser,
	IOptionsWrapper<SharpMUSHOptions> options,
	ILogger<FeedPortalReader> logger)
{
	/// <summary>The most lines one recall returns.</summary>
	public const int RecallLimit = CommLimits.PageRecallMaxLines;

	/// <summary>The kind called <paramref name="name"/>, or nothing when there is none or the portal does not serve it.</summary>
	public async ValueTask<Found<PortalFeedKind>> KindAsync(string name, CancellationToken ct)
		=> await mediator.Send(new GetFeedKindQuery(name.ToLowerInvariant()), ct) is SharpFeedKind kind
			&& await mediator.Send(new GetObjectNodeQuery(kind.Owner), ct) is AnySharpObject owner
			&& await HasAsync(owner, kind.Name, FeedPortalTieIns.Message)
				? new PortalFeedKind(kind.Name, owner)
				: new NotFound();

	/// <summary>Where <paramref name="reader"/> has read up to on each feed of a kind the portal serves.</summary>
	public async ValueTask<IReadOnlyList<ChannelReadMarker>> MarkersAsync(DBRef reader, CancellationToken ct)
	{
		var markers = new List<ChannelReadMarker>();
		foreach (var feeds in (await mediator.Send(new GetMemberFeedsQuery(reader, null), ct)).GroupBy(feed => feed.Kind))
		{
			if (await KindAsync(feeds.Key, ct) is not PortalFeedKind kind) continue;
			foreach (var (_, key) in feeds)
			{
				if (await mediator.Send(new GetFeedMemberQuery(kind.Name, key, reader), ct) is SharpFeedMember member)
				{
					markers.Add(Marker(kind, key, member));
				}
			}
		}

		return markers;
	}

	/// <summary>Moves a member's last-seen mark on to <paramref name="id"/>; never back, and never past the feed's newest line.</summary>
	public async ValueTask<ChannelReadMarker> MarkAsync(PortalFeedKind kind, string key, SharpFeedMember member, long id,
		CancellationToken ct)
	{
		var newest = await mediator.Send(new GetFeedQuery(kind.Name, key), ct) is SharpFeed feed ? feed.LastId : 0;
		var seen = Math.Min(id, newest);
		if (seen <= member.LastSeen) return Marker(kind, key, member);

		var moved = member with { LastSeen = seen };
		await mediator.Send(new SetFeedMemberCommand(kind.Name, key, moved), ct);
		return Marker(kind, key, moved);
	}

	/// <summary>A line's id is the microsecond it was sent, so the mark's time comes from it.</summary>
	private static ChannelReadMarker Marker(PortalFeedKind kind, string key, SharpFeedMember member) =>
		new(CommFeedKey.For($"{kind.Name}/{key}"), member.LastSeen,
			DateTimeOffset.UnixEpoch.AddTicks(member.LastSeen * TimeSpan.TicksPerMicrosecond));

	/// <summary>
	/// The feed's newest <paramref name="lines"/> lines, and every line after <paramref name="after"/> when that reaches
	/// further back, at most <see cref="RecallLimit"/>, oldest first, each as <paramref name="reader"/> is shown it.
	/// </summary>
	public async ValueTask<IReadOnlyList<ChannelRecallLine>> RecallAsync(PortalFeedKind kind, string key, DBRef reader,
		int lines, long? after, CancellationToken ct)
	{
		var held = await mediator.Send(new GetFeedMessagesQuery(kind.Name, key, after is null ? lines : RecallLimit), ct);
		var recalled = new List<ChannelRecallLine>();
		foreach (var line in held.Where((line, index) => index >= held.Count - lines || line.Id > after))
		{
			if (await ShapeAsync(kind, line, reader, ct) is ChannelRecallLine shaped) recalled.Add(shaped);
		}

		return recalled;
	}

	/// <summary>Who is listening, as the kind's <c>WHO</c> lists them for <paramref name="reader"/>; nobody without one.</summary>
	public async ValueTask<ChannelWhoList> WhoAsync(PortalFeedKind kind, string key, DBRef reader, CancellationToken ct)
	{
		var members = new List<ChannelWhoMember>();
		if (await HasAsync(kind.Owner, kind.Name, FeedPortalTieIns.Who)
			&& await EvaluateAsync(kind, FeedPortalTieIns.Who, reader,
				CallbackArguments.Of(("key", key), ("recipient", reader.ToString())), ct) is MString answer)
		{
			foreach (var word in answer.ToPlainText().Split(' ', StringSplitOptions.RemoveEmptyEntries))
			{
				if (DBRef.TryParse(word, out var dbref) && dbref is { } listed
					&& await mediator.Send(new GetObjectNodeQuery(listed), ct) is AnySharpObject member)
				{
					members.Add(new ChannelWhoMember(member.Object().Name, member.Object().DBRef.ToString()));
				}
			}
		}

		return new ChannelWhoList(CommFeedKey.For($"{kind.Name}/{key}"), members);
	}

	private async ValueTask<bool> HasAsync(AnySharpObject owner, string kind, string part)
		=> await attributeService.GetAttributeAsync(owner, owner, IFeedService.TieIn(kind, part),
			IAttributeService.AttributeMode.Execute) is SharpAttribute[];

	private async ValueTask<Found<ChannelRecallLine>> ShapeAsync(PortalFeedKind kind, SharpFeedMessage line, DBRef reader,
		CancellationToken ct)
	{
		var arguments = CallbackArguments.Of(
			("id", line.Id.ToString()),
			("key", line.Key),
			("recipient", reader.ToString()),
			("speaker", line.Speaker.ToString()),
			("style", line.Style),
			("text", new CallState(line.Text)),
			("name", line.DisplayName),
			("picture", line.ExternalIdentity?.Picture ?? line.Picture),
			("time", line.At.ToUnixTimeMilliseconds().ToString()));
		return await EvaluateAsync(kind, FeedPortalTieIns.Message, line.Speaker, arguments, ct) is MString answer
			? Read(answer.ToPlainText(), line)
			: new NotFound();
	}

	/// <summary>The line in a <c>comm.message</c> object. The feed, the id and the time are the stored line's own.</summary>
	private static Found<ChannelRecallLine> Read(string json, SharpFeedMessage line)
	{
		try
		{
			using var document = JsonDocument.Parse(json);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object) return new NotFound();

			return new ChannelRecallLine(line.Id, CommFeedKey.For(line.Feed), Text(root, "from") ?? string.Empty,
				Text(root, "fromObjid"), Text(root, "text") ?? string.Empty, Text(root, "style") ?? line.Style,
				line.At.ToUnixTimeMilliseconds(), Text(root, "markup"), Text(root, "picture"));
		}
		catch (JsonException)
		{
			return new NotFound();
		}
	}

	private static string? Text(JsonElement root, string property) =>
		root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
		&& value.GetString() is { Length: > 0 } text
			? text
			: null;

	private async ValueTask<Found<MString>> EvaluateAsync(PortalFeedKind kind, string part, DBRef enactor,
		Dictionary<string, CallState> arguments, CancellationToken ct)
	{
		var attribute = IFeedService.TieIn(kind.Name, part);
		var owner = kind.Owner.Object().DBRef;
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
		using var budget = ExecutionBudget.FromMilliseconds(options.CurrentValue.Limit.QueueEntryCpuTime, linked.Token);
		using var scope = budget.Enter();
		try
		{
			var context = parser.FromState(ParserState.RootFor(owner) with
			{
				Enactor = enactor,
				Caller = owner,
				ExecutionBudget = budget
			});
			var answer = await attributeService.EvaluateAttributeFunctionAsync(context, kind.Owner, kind.Owner, attribute, arguments);
			budget.ThrowIfExceeded();
			return answer;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			logger.LogWarning("{Attribute} on {Owner} ran out of time", attribute, owner);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			logger.LogWarning(ex, "{Attribute} on {Owner} failed", attribute, owner);
		}

		return new NotFound();
	}
}
