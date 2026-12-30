using Mediator;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Notifications;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Handlers.Database;

public class SetFeedKindCommandHandler(IFeedStore store) : ICommandHandler<SetFeedKindCommand>
{
	public async ValueTask<Unit> Handle(SetFeedKindCommand command, CancellationToken cancellationToken)
	{
		await store.SetFeedKindAsync(command.Kind, cancellationToken);
		return Unit.Value;
	}
}

public class DeleteFeedKindCommandHandler(IFeedStore store) : ICommandHandler<DeleteFeedKindCommand, bool>
{
	public ValueTask<bool> Handle(DeleteFeedKindCommand command, CancellationToken cancellationToken)
		=> store.DeleteFeedKindAsync(command.Kind, cancellationToken);
}

public class SetFeedCommandHandler(IFeedStore store) : ICommandHandler<SetFeedCommand>
{
	public async ValueTask<Unit> Handle(SetFeedCommand command, CancellationToken cancellationToken)
	{
		await store.SetFeedAsync(command.Feed, cancellationToken);
		return Unit.Value;
	}
}

public class DeleteFeedCommandHandler(IFeedStore store, IPublisher publisher) : ICommandHandler<DeleteFeedCommand, bool>
{
	public async ValueTask<bool> Handle(DeleteFeedCommand command, CancellationToken cancellationToken)
	{
		var members = await store.GetFeedMembersAsync(command.Kind, command.Key, cancellationToken);
		if (!await store.DeleteFeedAsync(command.Kind, command.Key, cancellationToken)) return false;

		foreach (var member in members)
		{
			await publisher.Publish(
				new FeedMembershipChangedNotification(member.Member, command.Kind, command.Key, FeedMembershipCauses.Delete),
				cancellationToken);
		}

		return true;
	}
}

public class RenameFeedCommandHandler(IFeedStore store, IPublisher publisher) : ICommandHandler<RenameFeedCommand, bool>
{
	public async ValueTask<bool> Handle(RenameFeedCommand command, CancellationToken cancellationToken)
	{
		var moved = await store.GetFeedMembersAsync(command.Kind, command.From, cancellationToken);
		if (!await store.RenameFeedAsync(command.Kind, command.From, command.To, cancellationToken)) return false;

		foreach (var member in moved)
		{
			await publisher.Publish(
				new FeedMembershipChangedNotification(member.Member, command.Kind, command.To, FeedMembershipCauses.Rename),
				cancellationToken);
		}

		return true;
	}
}

/// <summary>Writes a membership, and publishes a join or a change of gag. A moved last-seen mark is neither.</summary>
public class SetFeedMemberCommandHandler(IFeedStore store, IPublisher publisher) : ICommandHandler<SetFeedMemberCommand>
{
	public async ValueTask<Unit> Handle(SetFeedMemberCommand command, CancellationToken cancellationToken)
	{
		var (kind, key, member) = command;
		var cause = await store.GetFeedMemberAsync(kind, key, member.Member, cancellationToken) switch
		{
			SharpFeedMember before when before.Gag == member.Gag => null,
			SharpFeedMember => FeedMembershipCauses.Status,
			_ => FeedMembershipCauses.Join
		};
		await store.SetFeedMemberAsync(kind, key, member, cancellationToken);
		if (cause is not null)
		{
			await publisher.Publish(new FeedMembershipChangedNotification(member.Member, kind, key, cause), cancellationToken);
		}

		return Unit.Value;
	}
}

public class AdvanceFeedMemberCommandHandler(IFeedStore store)
	: ICommandHandler<AdvanceFeedMemberCommand, Found<SharpFeedMember>>
{
	public ValueTask<Found<SharpFeedMember>> Handle(AdvanceFeedMemberCommand command, CancellationToken cancellationToken)
		=> store.AdvanceFeedMemberAsync(command.Kind, command.Key, command.Member, command.LastSeen, cancellationToken);
}

public class RemoveFeedMemberCommandHandler(IFeedStore store, IPublisher publisher) : ICommandHandler<RemoveFeedMemberCommand, bool>
{
	public async ValueTask<bool> Handle(RemoveFeedMemberCommand command, CancellationToken cancellationToken)
	{
		if (!await store.RemoveFeedMemberAsync(command.Kind, command.Key, command.Member, cancellationToken)) return false;

		await publisher.Publish(
			new FeedMembershipChangedNotification(command.Member, command.Kind, command.Key, FeedMembershipCauses.Leave),
			cancellationToken);
		return true;
	}
}

public class AppendFeedMessageCommandHandler(IFeedStore store) : ICommandHandler<AppendFeedMessageCommand>
{
	public async ValueTask<Unit> Handle(AppendFeedMessageCommand command, CancellationToken cancellationToken)
	{
		await store.AppendFeedMessageAsync(command.Message, command.Limits, cancellationToken);
		return Unit.Value;
	}
}

public class PurgeFeedCommandHandler(IFeedStore store) : ICommandHandler<PurgeFeedCommand, int>
{
	public ValueTask<int> Handle(PurgeFeedCommand command, CancellationToken cancellationToken)
		=> store.PurgeFeedAsync(command.Kind, command.Key, command.Before, cancellationToken);
}

public class DeleteFeedMessageCommandHandler(IFeedStore store) : ICommandHandler<DeleteFeedMessageCommand, bool>
{
	public ValueTask<bool> Handle(DeleteFeedMessageCommand command, CancellationToken cancellationToken)
		=> store.DeleteFeedMessageAsync(command.Id, cancellationToken);
}

public class AddFeedTapCommandHandler(IFeedStore store) : ICommandHandler<AddFeedTapCommand>
{
	public async ValueTask<Unit> Handle(AddFeedTapCommand command, CancellationToken cancellationToken)
	{
		await store.AddFeedTapAsync(command.Tap, cancellationToken);
		return Unit.Value;
	}
}

public class RemoveFeedTapCommandHandler(IFeedStore store) : ICommandHandler<RemoveFeedTapCommand, bool>
{
	public ValueTask<bool> Handle(RemoveFeedTapCommand command, CancellationToken cancellationToken)
		=> store.RemoveFeedTapAsync(command.Tap, cancellationToken);
}

public class GetFeedKindsQueryHandler(IFeedStore store) : IQueryHandler<GetFeedKindsQuery, IReadOnlyList<SharpFeedKind>>
{
	public ValueTask<IReadOnlyList<SharpFeedKind>> Handle(GetFeedKindsQuery query, CancellationToken cancellationToken)
		=> store.GetFeedKindsAsync(cancellationToken);
}

public class GetFeedKindQueryHandler(IFeedStore store) : IQueryHandler<GetFeedKindQuery, Found<SharpFeedKind>>
{
	public ValueTask<Found<SharpFeedKind>> Handle(GetFeedKindQuery query, CancellationToken cancellationToken)
		=> store.GetFeedKindAsync(query.Kind, cancellationToken);
}

public class GetFeedsQueryHandler(IFeedStore store) : IQueryHandler<GetFeedsQuery, IReadOnlyList<SharpFeed>>
{
	public ValueTask<IReadOnlyList<SharpFeed>> Handle(GetFeedsQuery query, CancellationToken cancellationToken)
		=> store.GetFeedsAsync(query.Kind, cancellationToken);
}

public class GetFeedQueryHandler(IFeedStore store) : IQueryHandler<GetFeedQuery, Found<SharpFeed>>
{
	public ValueTask<Found<SharpFeed>> Handle(GetFeedQuery query, CancellationToken cancellationToken)
		=> store.GetFeedAsync(query.Kind, query.Key, cancellationToken);
}

public class GetFeedMembersQueryHandler(IFeedStore store)
	: IQueryHandler<GetFeedMembersQuery, IReadOnlyList<SharpFeedMember>>
{
	public ValueTask<IReadOnlyList<SharpFeedMember>> Handle(GetFeedMembersQuery query, CancellationToken cancellationToken)
		=> store.GetFeedMembersAsync(query.Kind, query.Key, cancellationToken);
}

public class GetFeedMemberQueryHandler(IFeedStore store) : IQueryHandler<GetFeedMemberQuery, Found<SharpFeedMember>>
{
	public ValueTask<Found<SharpFeedMember>> Handle(GetFeedMemberQuery query, CancellationToken cancellationToken)
		=> store.GetFeedMemberAsync(query.Kind, query.Key, query.Member, cancellationToken);
}

public class CountFeedMembersQueryHandler(IFeedStore store) : IQueryHandler<CountFeedMembersQuery, int>
{
	public ValueTask<int> Handle(CountFeedMembersQuery query, CancellationToken cancellationToken)
		=> store.CountFeedMembersAsync(query.Kind, query.Key, cancellationToken);
}

public class GetMemberFeedsQueryHandler(IFeedStore store)
	: IQueryHandler<GetMemberFeedsQuery, IReadOnlyList<(string Kind, string Key)>>
{
	public ValueTask<IReadOnlyList<(string Kind, string Key)>> Handle(GetMemberFeedsQuery query,
		CancellationToken cancellationToken)
		=> store.GetMemberFeedsAsync(query.Member, query.Kind, cancellationToken);
}

public class GetFeedMessagesQueryHandler(IFeedStore store)
	: IQueryHandler<GetFeedMessagesQuery, IReadOnlyList<SharpFeedMessage>>
{
	public ValueTask<IReadOnlyList<SharpFeedMessage>> Handle(GetFeedMessagesQuery query, CancellationToken cancellationToken)
		=> store.GetFeedMessagesAsync(query.Kind, query.Key, query.Count, query.AfterId, cancellationToken);
}

public class GetFeedMessageIdsQueryHandler(IFeedStore store) : IQueryHandler<GetFeedMessageIdsQuery, IReadOnlyList<long>>
{
	public ValueTask<IReadOnlyList<long>> Handle(GetFeedMessageIdsQuery query, CancellationToken cancellationToken)
		=> store.GetFeedMessageIdsAsync(query.Kind, query.Key, query.Count, query.AfterId, cancellationToken);
}

public class CountFeedMessagesQueryHandler(IFeedStore store) : IQueryHandler<CountFeedMessagesQuery, int>
{
	public ValueTask<int> Handle(CountFeedMessagesQuery query, CancellationToken cancellationToken)
		=> store.CountFeedMessagesAsync(query.Kind, query.Key, query.AfterId, cancellationToken);
}

public class GetFeedMessageQueryHandler(IFeedStore store) : IQueryHandler<GetFeedMessageQuery, Found<SharpFeedMessage>>
{
	public ValueTask<Found<SharpFeedMessage>> Handle(GetFeedMessageQuery query, CancellationToken cancellationToken)
		=> store.GetFeedMessageAsync(query.Id, cancellationToken);
}

public class GetFeedUsageQueryHandler(IFeedStore store) : IQueryHandler<GetFeedUsageQuery, IReadOnlyList<SharpFeedUsage>>
{
	public ValueTask<IReadOnlyList<SharpFeedUsage>> Handle(GetFeedUsageQuery query, CancellationToken cancellationToken)
		=> store.GetFeedUsageAsync(cancellationToken);
}

public class GetFeedTapsQueryHandler(IFeedStore store) : IQueryHandler<GetFeedTapsQuery, IReadOnlyList<SharpFeedTap>>
{
	public ValueTask<IReadOnlyList<SharpFeedTap>> Handle(GetFeedTapsQuery query, CancellationToken cancellationToken)
		=> store.GetFeedTapsAsync(query.Kind, cancellationToken);
}
