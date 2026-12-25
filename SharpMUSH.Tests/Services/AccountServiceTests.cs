using NSubstitute;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// Unit tests for <see cref="AccountService"/> using NSubstitute mocks for
/// <see cref="ISharpDatabase"/> and <see cref="IPasswordService"/>.
/// </summary>
public class AccountServiceTests
{
	private static (AccountService Service, ISharpDatabase Db, IPasswordService Passwords, IAccountSessionStore Sessions) Build()
	{
		var (service, db, pw, sessions, _) = BuildWithBanEnforcer(banEnforcer: null);
		return (service, db, pw, sessions);
	}

	/// <summary>
	/// Builds an <see cref="AccountService"/> with an explicit (possibly null) <see cref="IBanEnforcer"/>.
	/// Passing <c>null</c> exercises the optional-dependency path (e.g. a Library-only host without
	/// a Server); passing a substitute lets tests assert the wiring in <c>DisableAccountAsync</c>.
	/// </summary>
	private static (AccountService Service, ISharpDatabase Db, IPasswordService Passwords, IAccountSessionStore Sessions, IBanEnforcer? BanEnforcer)
		BuildWithBanEnforcer(IBanEnforcer? banEnforcer)
	{
		var db = Substitute.For<ISharpDatabase>();
		var pw = Substitute.For<IPasswordService>();
		var sessions = Substitute.For<IAccountSessionStore>();

		// Default no-match/empty results for the login-matrix lookups the login flow now always
		// touches on a password mismatch; individual tests override these where they matter.
		db.GetPlayerByNameOrAliasAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Enumerable.Empty<SharpPlayer>().ToAsyncEnumerable());
		db.GetCharactersForAccountAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(new List<SharpPlayer>());

		return (new AccountService(db, db, pw, sessions, banEnforcer), db, pw, sessions, banEnforcer);
	}

	private static SharpAccount MakeAccount(string id = "accounts/1", string username = "TestUser",
		string? email = null, AccountStatus status = AccountStatus.Active)
		=> new()
		{
			Id = id,
			Username = username,
			Email = email,
			PasswordHash = "hash",
			CreatedAt = 1_000_000,
			Status = status
		};

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task CharacterPasswordAccountFallbackRespectsExplicitAccountPolicy(bool allowed)
	{
		var (svc, db, pw, _) = Build();
		var account = MakeAccount();
		account.PasswordHash = null;
		account.AllowCharacterPasswordAccountLogin = allowed;
		var player = CharacterForLogin();
		db.GetAccountByUsernameAsync("TestUser", Arg.Any<CancellationToken>()).Returns(account);
		db.GetCharactersForAccountAsync(account.Id!, Arg.Any<CancellationToken>()).Returns(new[] { player });
		pw.PasswordIsValid("character-password", "character-hash").Returns(true);

		await Assert.That(await svc.AuthenticateAsync("TestUser", "character-password") is SharpAccount).IsEqualTo(allowed);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task NamedCharacterAccountFallbackRespectsExplicitAccountPolicy(bool allowed)
	{
		var (svc, db, pw, _) = Build();
		var account = MakeAccount();
		account.AllowCharacterPasswordAccountLogin = allowed;
		var player = CharacterForLogin();
		db.GetPlayerByNameOrAliasAsync("Character", Arg.Any<CancellationToken>()).Returns(new[] { player }.ToAsyncEnumerable());
		db.GetAccountForCharacterAsync(player.Object.DBRef, Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("character-password", "character-hash").Returns(true);

		await Assert.That(await svc.AuthenticateAsync("Character", "character-password") is SharpAccount).IsEqualTo(allowed);
	}

	private static SharpPlayer CharacterForLogin() => new()
	{
		Object = new SharpObject
		{
			Key = 10, CreationTime = 1000, Name = "Character", Type = "PLAYER", Locks = SharpObject.EmptyLocks,
			Owner = null!, Grants = null!, Powers = null!, Attributes = null!, LazyAttributes = null!,
			AllAttributes = null!, LazyAllAttributes = null!, Flags = null!, Parent = null!, Zone = null!, Children = null!
		},
		Location = null!, Home = null!, PasswordHash = "character-hash", Quota = 0
	};

	[Test]
	public async ValueTask CreateAccount_NewDisplayName_CreatesAndReturnsAccount()
	{
		var (svc, db, pw, _) = Build();

		db.GetAccountByUsernameAsync("Alice", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);
		db.GetAccountByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var created = MakeAccount(username: "Alice");
		db.CreateAccountAsync(Arg.Any<string>(), Arg.Is<string?>(x => x == null), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(created);
		pw.HashPassword(Arg.Any<string>()).Returns("real-hash");

		var result = await svc.CreateAccountAsync("Alice", null, "password123");

		await Assert.That(result.Expect<SharpAccount>().Username).IsEqualTo("Alice");
		await db.Received(1).CreateAccountAsync("Alice", null, "real-hash", Arg.Any<CancellationToken>());
		await db.DidNotReceive().UpdateAccountPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		pw.Received(1).HashPassword("password123");
	}

	[Test]
	public async ValueTask CreateAccount_DuplicateDisplayName_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("Alice", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(username: "Alice"));

		var result = await svc.CreateAccountAsync("Alice", null, "password");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("already taken");
	}

	[Test]
	public async ValueTask CreateAccount_DuplicateEmail_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("NewUser", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);
		db.GetAccountByEmailAsync("used@example.com", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(email: "used@example.com"));

		var result = await svc.CreateAccountAsync("NewUser", "used@example.com", "password");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("already registered");
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("   ")]
	public async ValueTask CreateAccount_NoEmail_SkipsEmailCheck(string? email)
	{
		var (svc, db, pw, _) = Build();

		db.GetAccountByUsernameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var created = MakeAccount();
		db.CreateAccountAsync(Arg.Any<string>(), Arg.Is<string?>(x => x == null), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(created);
		pw.HashPassword(Arg.Any<string>()).Returns("hash");

		var result = await svc.CreateAccountAsync("Bob", email, "password");

		await Assert.That(result.Value).IsTypeOf<SharpAccount>();
		await db.DidNotReceive().GetAccountByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask AuthenticateAsync_ValidDisplayNameAndPassword_ReturnsAccount()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByUsernameAsync("TestUser", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("correct", "hash").Returns(true);

		var result = (await svc.AuthenticateAsync("TestUser", "correct")).Expect<SharpAccount>();

		await Assert.That(result.Username).IsEqualTo("TestUser");
	}

	[Test]
	public async ValueTask AuthenticateAsync_ValidEmail_LooksUpByEmail()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount(email: "user@test.com");
		db.GetAccountByEmailAsync("user@test.com", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("correct", "hash").Returns(true);

		(await svc.AuthenticateAsync("user@test.com", "correct")).Expect<SharpAccount>();
		await db.Received(1).GetAccountByEmailAsync("user@test.com", Arg.Any<CancellationToken>());
		await db.DidNotReceive().GetAccountByUsernameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask AuthenticateAsync_WrongPassword_IsNotFound()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByUsernameAsync("TestUser", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("wrong", "hash").Returns(false);

		(await svc.AuthenticateAsync("TestUser", "wrong")).Expect<NotFound>();
	}

	[Test]
	public async ValueTask AuthenticateAsync_AccountNotFound_IsNotFound()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("Ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		(await svc.AuthenticateAsync("Ghost", "pass")).Expect<NotFound>();
	}

	[Test]
	public async ValueTask AuthenticateAsync_DisabledAccount_IsRefused()
	{
		var (svc, db, pw, _) = Build();

		var disabled = MakeAccount(status: AccountStatus.Disabled);
		db.GetAccountByUsernameAsync("TestUser", Arg.Any<CancellationToken>()).Returns(disabled);
		pw.PasswordIsValid(Arg.Any<string>(), Arg.Any<string>()).Returns(true);

		(await svc.AuthenticateAsync("TestUser", "correct")).Expect<AccountUnavailable>();
	}

	[Test]
	public async ValueTask ChangePassword_CorrectOldPassword_UpdatesHash()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("oldpass", "hash").Returns(true);
		pw.HashPassword("new-password").Returns("new-hash");

		var result = await svc.ChangePasswordAsync("accounts/1", "oldpass", "new-password");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountPasswordAsync("accounts/1", "new-hash", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask ChangePassword_WrongOldPassword_ReturnsError()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("wrong", "hash").Returns(false);

		var result = await svc.ChangePasswordAsync("accounts/1", "wrong", "newpass");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("incorrect");
	}

	[Test]
	public async ValueTask ChangePassword_AccountNotFound_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByIdAsync("accounts/ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.ChangePasswordAsync("accounts/ghost", "old", "new");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("not found");
	}

	[Test]
	public async ValueTask ChangeEmail_ValidPassword_NewEmailSet()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("pass", "hash").Returns(true);
		db.GetAccountByEmailAsync("new@test.com", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.ChangeEmailAsync("accounts/1", "new@test.com", "pass");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountEmailAsync("accounts/1", "new@test.com", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask ChangeEmail_DuplicateEmail_ReturnsError()
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount();
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("pass", "hash").Returns(true);
		db.GetAccountByEmailAsync("taken@test.com", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(id: "accounts/99", email: "taken@test.com"));

		var result = await svc.ChangeEmailAsync("accounts/1", "taken@test.com", "pass");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("already registered");
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("   ")]
	public async ValueTask ChangeEmail_NoEmail_ClearsEmail(string? newEmail)
	{
		var (svc, db, pw, _) = Build();

		var account = MakeAccount(email: "old@test.com");
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(account);
		pw.PasswordIsValid("pass", "hash").Returns(true);

		var result = await svc.ChangeEmailAsync("accounts/1", newEmail, "pass");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountEmailAsync("accounts/1", null, Arg.Any<CancellationToken>());
		await db.DidNotReceive().GetAccountByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask ChangeDisplayName_Unique_UpdatesName()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("NewName", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.ChangeUsernameAsync("accounts/1", "NewName");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountUsernameAsync("accounts/1", "NewName", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask ChangeDisplayName_AlreadyTaken_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("Taken", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(id: "accounts/99", username: "Taken"));

		var result = await svc.ChangeUsernameAsync("accounts/1", "Taken");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("already taken");
	}

	[Test]
	public async ValueTask ChangeDisplayName_CaseOnlyChangeOfOwnName_UpdatesName()
	{
		var (svc, db, _, _) = Build();

		// The lookup is case-insensitive, so "Admin" finds the account currently named "admin".
		db.GetAccountByUsernameAsync("Admin", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(id: "accounts/1", username: "admin"));

		var result = await svc.ChangeUsernameAsync("accounts/1", "Admin");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountUsernameAsync("accounts/1", "Admin", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask DisplayNameExists_WhenPresent_ReturnsTrue()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("Alice", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(username: "Alice"));

		var result = await svc.UsernameExistsAsync("Alice");

		await Assert.That(result).IsTrue();
	}

	[Test]
	public async ValueTask DisplayNameExists_WhenAbsent_ReturnsFalse()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByUsernameAsync("Ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.UsernameExistsAsync("Ghost");

		await Assert.That(result).IsFalse();
	}

	[Test]
	public async ValueTask EmailExists_WhenPresent_ReturnsTrue()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByEmailAsync("a@b.com", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(email: "a@b.com"));

		var result = await svc.EmailExistsAsync("a@b.com");

		await Assert.That(result).IsTrue();
	}

	[Test]
	public async ValueTask EmailExists_WhenAbsent_ReturnsFalse()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByEmailAsync("nope@b.com", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.EmailExistsAsync("nope@b.com");

		await Assert.That(result).IsFalse();
	}

	[Test]
	public async ValueTask DisableAccountAsync_AccountNotFound_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByIdAsync("accounts/ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.DisableAccountAsync("accounts/ghost");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("not found");
	}

	[Test]
	public async ValueTask DisableAccountAsync_AccountFound_DisablesAndRevokesSessions()
	{
		var (svc, db, _, sessions) = Build();

		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(MakeAccount());

		var result = await svc.DisableAccountAsync("accounts/1");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountStatusAsync("accounts/1", AccountStatus.Disabled, Arg.Any<CancellationToken>());
		await sessions.Received(1).RevokeAllForAccountAsync("accounts/1", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask DisableAccountAsync_NoBanEnforcerWired_StillDisablesAndRevokesSessions()
	{
		// Library-only hosts (no SharpMUSH.Server) never wire IBanEnforcer; DisableAccountAsync must
		// still work, using RevokeAllForAccountAsync alone as the floor.
		var (svc, db, _, sessions, _) = BuildWithBanEnforcer(banEnforcer: null);
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(MakeAccount());

		var result = await svc.DisableAccountAsync("accounts/1");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountStatusAsync("accounts/1", AccountStatus.Disabled, Arg.Any<CancellationToken>());
		await sessions.Received(1).RevokeAllForAccountAsync("accounts/1", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask DisableAccountAsync_BanEnforcerWired_InvokesEnforceAccountBanAsync()
	{
		var banEnforcer = Substitute.For<IBanEnforcer>();
		var (svc, db, _, sessions, _) = BuildWithBanEnforcer(banEnforcer);
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(MakeAccount());

		var result = await svc.DisableAccountAsync("accounts/1");

		await Assert.That(result.Value).IsTypeOf<Success>();
		// The session revoke floor still runs...
		await sessions.Received(1).RevokeAllForAccountAsync("accounts/1", Arg.Any<CancellationToken>());
		// ...and the wired enforcer is additionally invoked with the same account id.
		await banEnforcer.Received(1).EnforceAccountBanAsync("accounts/1", Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask DisableAccountAsync_AccountNotFound_DoesNotInvokeBanEnforcer()
	{
		var banEnforcer = Substitute.For<IBanEnforcer>();
		var (svc, db, _, _, _) = BuildWithBanEnforcer(banEnforcer);
		db.GetAccountByIdAsync("accounts/ghost", Arg.Any<CancellationToken>()).Returns((SharpAccount?)null);

		var result = await svc.DisableAccountAsync("accounts/ghost");

		await Assert.That(result.Value).IsTypeOf<Error<string>>();
		await banEnforcer.DidNotReceive().EnforceAccountBanAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask EnableAccountAsync_AccountNotFound_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByIdAsync("accounts/ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.EnableAccountAsync("accounts/ghost");

		await Assert.That(result.Expect<Error<string>>().Value).Contains("not found");
	}

	[Test]
	public async ValueTask EnableAccountAsync_AccountFound_ClearsDisabledFlag()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>())
			.Returns(MakeAccount(status: AccountStatus.Disabled));

		var result = await svc.EnableAccountAsync("accounts/1");

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountStatusAsync("accounts/1", AccountStatus.Active, Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask SetPasswordAsync_AccountNotFound_ReturnsError()
	{
		var (svc, db, _, _) = Build();

		db.GetAccountByIdAsync("accounts/ghost", Arg.Any<CancellationToken>())
			.Returns((SharpAccount?)null);

		var result = await svc.SetPasswordAsync("accounts/ghost", "newpass", false);

		await Assert.That(result.Expect<Error<string>>().Value).Contains("not found");
	}

	[Test]
	public async ValueTask SetPasswordAsync_AccountFound_SetsHashAndMustChangeFlag()
	{
		var (svc, db, pw, _) = Build();

		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(MakeAccount());
		pw.HashPassword("new-password").Returns("new-hash");

		var result = await svc.SetPasswordAsync("accounts/1", "new-password", true);

		await Assert.That(result.Value).IsTypeOf<Success>();
		await db.Received(1).UpdateAccountPasswordAsync("accounts/1", "new-hash", Arg.Any<CancellationToken>());
		await db.Received(1).UpdateAccountMustChangePasswordAsync("accounts/1", true, Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask CreateUnclaimedAccountAsync_CreatesAccountWithEmptyHash()
	{
		var (svc, db, _, _) = Build();

		var created = MakeAccount(username: "unclaimed-admin");
		db.CreateAccountAsync("unclaimed-admin", null, string.Empty, Arg.Any<CancellationToken>())
			.Returns(created);

		var result = await svc.CreateUnclaimedAccountAsync("unclaimed-admin");

		await Assert.That(result.Username).IsEqualTo("unclaimed-admin");
		await db.Received(1).CreateAccountAsync("unclaimed-admin", null, string.Empty, Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask GetAllAccountsAsync_ForwardsToDatabase()
	{
		var (svc, db, _, _) = Build();

		var accounts = new List<SharpAccount> { MakeAccount() };
		db.GetAllAccountsAsync(Arg.Any<CancellationToken>()).Returns(accounts);

		var result = await svc.GetAllAccountsAsync();

		await Assert.That(result.Count).IsEqualTo(1);
		await db.Received(1).GetAllAccountsAsync(Arg.Any<CancellationToken>());
	}

	[Test]
	public async ValueTask EveryWayToSetAnAccountPassword_RefusesOneUnderTheRule()
	{
		var (svc, db, pw, _) = Build();
		db.GetAccountByIdAsync("accounts/1", Arg.Any<CancellationToken>()).Returns(MakeAccount());
		db.GetAccountByUsernameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((SharpAccount?)null);
		pw.PasswordIsValid("oldpass", "hash").Returns(true);

		var created = await svc.CreateAccountAsync("Short", null, "short");
		var changed = await svc.ChangePasswordAsync("accounts/1", "oldpass", "short");
		var set = await svc.SetPasswordAsync("accounts/1", "short", false);

		await Assert.That(created.Expect<Error<string>>().Value).IsEqualTo(AccountPasswordRule.Requirement);
		await Assert.That(changed.Expect<Error<string>>().Value).IsEqualTo(AccountPasswordRule.Requirement);
		await Assert.That(set.Expect<Error<string>>().Value).IsEqualTo(AccountPasswordRule.Requirement);
		await db.DidNotReceive().UpdateAccountPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await db.DidNotReceive().CreateAccountAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}
}
