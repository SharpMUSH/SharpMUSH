using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Library;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Handlers.Database;

public class CreatePlayerCommandHandler(
	IObjectStore database,
	IFlagAndPowerStore flags,
	IBooleanExpressionParser booleanParser,
	ILockService lockService,
	IOptionsWrapper<SharpMUSH.Configuration.Options.SharpMUSHOptions> configuration,
	ILogger<CreatePlayerCommandHandler> logger)
	: ICommandHandler<CreatePlayerCommand, DBRef>
{
	public async ValueTask<DBRef> Handle(CreatePlayerCommand request, CancellationToken cancellationToken)
	{
		var created = await database.CreatePlayerAsync(request.Name, request.Password, request.Location, request.Home,
			request.Quota, request.Salt, request.CreationTime, request.ModifiedTime, request.RequestedDbref, cancellationToken);

		if (request.ApplyDefaultFlags)
		{
			var options = configuration.CurrentValue.Flag;
			await DefaultObjectFlags.ApplyAsync(flags, database, created, options.PlayerFlags, cancellationToken: cancellationToken);
			await ApplyDefaultBasicLockAsync(created, options.PlayerBasicLock, cancellationToken);
		}

		return created;
	}

	/// <summary>
	/// Locks the new player with <c>player_basic_lock</c>, its names read with the player as <c>me</c>, and the
	/// player as the lock's creator, as if they had typed <c>@lock me=&lt;key&gt;</c> themselves.
	/// </summary>
	private async ValueTask ApplyDefaultBasicLockAsync(DBRef created, string key, CancellationToken cancellationToken)
	{
		if (key.Length == 0
				|| await database.GetObjectNodeAsync(created, cancellationToken) is not AnySharpObject player)
		{
			return;
		}

		// The option is validated as a lock when it is set, but a name in it can still find nothing from here.
		// Then the player is locked to themselves rather than left open.
		if (await booleanParser.BindAsync(key, player, cancellationToken) is not string bound)
		{
			logger.LogWarning("player_basic_lock {Key} names nothing found for new player {Player}; locked to the player instead",
				key, created);
			bound = $"={player.Object().DBRef}";
		}

		var name = nameof(LockType.Basic);
		await database.SetLockAsync(player.Object(), name,
			new SharpLockData(bound, lockService.SystemLocks.GetValueOrDefault(name), created), cancellationToken);
	}
}
