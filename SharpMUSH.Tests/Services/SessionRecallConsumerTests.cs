using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Abstractions;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Server.Consumers;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// The engine decides whether a tab may recall what its ended session missed, by the same account rule as the login
/// it stands in for.
/// </summary>
public class SessionRecallConsumerTests
{
	private const string Character = "#7:0";

	private static async Task<bool> AuthorizeAsync(string sessionAccount, SharpAccount? owner)
	{
		var objects = new TestObjectFactory();
		var found = objects.CreatePlayer(7, "Alice");
		var mediator = Substitute.For<IMediator>();
		mediator.Send(Arg.Any<GetObjectNodeQuery>(), Arg.Any<CancellationToken>())
			.Returns(_ => ValueTask.FromResult<AnyOptionalSharpObject>(found));
		var accounts = Substitute.For<IAccountService>();
		accounts.GetAccountForCharacterAsync(Arg.Any<DBRef>(), Arg.Any<CancellationToken>()).Returns(owner);
		var options = Substitute.For<IOptionsWrapper<SharpMUSHOptions>>();
		options.CurrentValue.Returns(SharpMUSHOptions.Default());
		var bus = Substitute.For<IMessageBus>();
		SessionRecallResponseMessage? answer = null;
		await bus.Publish(Arg.Do<SessionRecallResponseMessage>(m => answer = m), Arg.Any<CancellationToken>());

		await new SessionRecallConsumer(accounts, mediator, options, bus, NullLogger<SessionRecallConsumer>.Instance)
			.HandleAsync(new SessionRecallRequestMessage(Guid.NewGuid(), "session", Character, sessionAccount, "127.0.0.1",
				"localhost", false));

		await Assert.That(answer).IsNotNull();
		await Assert.That(answer!.Retryable).IsFalse();
		return answer.Accepted;
	}

	private static SharpAccount Account(string id, AccountStatus status = AccountStatus.Active)
		=> new() { Id = id, Username = id, PasswordHash = "", Status = status };

	[Test]
	public async Task A_tab_signed_in_with_a_login_token_may_recall_while_its_account_may_sign_in()
	{
		await Assert.That(await AuthorizeAsync("", Account("account-1"))).IsTrue();
		await Assert.That(await AuthorizeAsync("", Account("account-1", AccountStatus.Disabled))).IsFalse();
	}

	[Test]
	public async Task A_session_bound_through_an_account_recalls_only_while_the_character_is_still_that_account_s()
	{
		await Assert.That(await AuthorizeAsync("account-1", Account("account-1"))).IsTrue();
		await Assert.That(await AuthorizeAsync("account-1", Account("account-2"))).IsFalse();
		await Assert.That(await AuthorizeAsync("account-1", null)).IsFalse();
	}
}
