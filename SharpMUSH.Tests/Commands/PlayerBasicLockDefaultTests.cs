using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Commands;

/// <summary><c>player_basic_lock</c>: the basic lock every new player is created with.</summary>
public class PlayerBasicLockDefaultTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<SharpPlayer> NewPlayerAsync(bool applyDefaults = true)
	{
		var created = await Mediator.Send(new CreatePlayerCommand(TestIsolationHelpers.GenerateUniqueName("BLock"), "password",
			new DBRef(0), new DBRef(0), 100, ApplyDefaultFlags: applyDefaults));
		return (await Mediator.Send(new GetObjectNodeQuery(created))).Expect<SharpPlayer>();
	}

	[Test]
	public async Task ANewPlayerIsBasicLockedToThemselves()
	{
		var player = await NewPlayerAsync();

		var basic = player.Object.Locks[nameof(LockType.Basic)];
		await Assert.That(basic.LockString).IsEqualTo($"=#{player.Object.DBRef.Number}:{player.Object.CreationTime}");
		await Assert.That(basic.Creator).IsEqualTo(player.Object.DBRef);
	}

	[Test]
	public async Task OnlyThePlayerPassesTheDefaultLock()
	{
		var player = await NewPlayerAsync();
		var other = await NewPlayerAsync();
		var locks = WebAppFactoryArg.Services.GetRequiredService<ILockService>();

		await Assert.That(await locks.Evaluate(LockType.Basic, player, player)).IsTrue();
		await Assert.That(await locks.Evaluate(LockType.Basic, player, other)).IsFalse();
	}

	[Test]
	public async Task AnImportedPlayerKeepsTheLocksItCameWith()
	{
		var player = await NewPlayerAsync(applyDefaults: false);

		await Assert.That(player.Object.Locks.ContainsKey(nameof(LockType.Basic))).IsFalse();
	}

	[Test]
	[Arguments("=me")]
	[Arguments("=me|#TRUE")]
	[Arguments("")]
	public async Task ALockOrNothingIsAccepted(string key)
	{
		var options = SharpMUSHOptions.Default() with { Flag = SharpMUSHOptions.Default().Flag with { PlayerBasicLock = key } };

		await Assert.That(new ValidateDefaultLocks().Validate(null, options).Succeeded).IsTrue();
	}

	[Test]
	[Arguments("=me&")]
	[Arguments("(=me")]
	[Arguments("me^")]
	public async Task TextThatIsNotALockIsRefused(string key)
	{
		var options = SharpMUSHOptions.Default() with { Flag = SharpMUSHOptions.Default().Flag with { PlayerBasicLock = key } };

		var result = new ValidateDefaultLocks().Validate(null, options);
		await Assert.That(result.Failed).IsTrue();
		await Assert.That(result.FailureMessage).Contains("player_basic_lock");
	}

	[Test]
	public async Task SettingTextThatIsNotALockIsRefusedByConfigSet()
	{
		var writer = WebAppFactoryArg.Services.GetRequiredService<IConfigOptionWriter>();

		var result = await writer.PreviewAsync(writer.PropertyFor("player_basic_lock")!, "=me&");

		await Assert.That(result is Error<string>).IsTrue();
	}

	[Test]
	[Arguments(new[] { "player_flags enter_ok" }, "=me")]
	[Arguments(new[] { "player_basic_lock" }, "")]
	[Arguments(new[] { "player_basic_lock =me|=#1" }, "=me|=#1")]
	public async Task MushCnfReadsTheLockAndAnEmptyLineTurnsItOff(string[] lines, string expected)
	{
		var path = Path.Combine(Path.GetTempPath(), $"sharpmush-cnf-{Guid.NewGuid():N}.cnf");
		await File.WriteAllLinesAsync(path, lines);
		try
		{
			await Assert.That(ReadPennMushConfig.Create(path).Flag.PlayerBasicLock).IsEqualTo(expected);
		}
		finally
		{
			File.Delete(path);
		}
	}
}
