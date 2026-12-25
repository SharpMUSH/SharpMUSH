using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

public class AccountService(
	IAccountStore database,
	IObjectStore objects,
	IPasswordService passwordService,
	IAccountSessionStore accountSessionStore,
	IBanEnforcer? banEnforcer = null,
	IAccountClaimsInvalidator? claimsInvalidator = null,
	Lazy<IEventService>? events = null) : IAccountService
{

	public async ValueTask<AccountSignIn> AuthenticateAsync(string usernameOrEmail, string password, CancellationToken ct = default)
	{
		var account = usernameOrEmail.Contains('@')
			? await database.GetAccountByEmailAsync(usernameOrEmail, ct)
			: await database.GetAccountByUsernameAsync(usernameOrEmail, ct);

		// Character-like login: a character name resolves to its owning account,
		// authenticated by that character's password only.
		SharpPlayer? namedCharacter = null;
		if (account is null)
		{
			namedCharacter = await objects.GetPlayerByNameOrAliasAsync(usernameOrEmail, ct)
				.FirstOrDefaultAsync(ct);
			if (namedCharacter is not null)
				account = await database.GetAccountForCharacterAsync(
					new DBRef(namedCharacter.Object.Key, namedCharacter.Object.CreationTime), ct);
		}

		// A deleted account answers as if it were not there.
		if (account is null || account.Status is AccountStatus.Deleted)
			return new NotFound();

		if (!await PasswordMatchesAsync(account, namedCharacter, password, ct))
			return new NotFound();

		// Only someone who knows the password learns that the account is banned, and until when.
		return account.IsActive
			? account
			: await UnavailableAsync(account, ct);
	}

	public async ValueTask<AccountUnavailable> UnavailableAsync(SharpAccount account, CancellationToken ct = default)
		=> new(account, await database.GetAccountBanAsync(account.Id!, ct));

	private async ValueTask<bool> PasswordMatchesAsync(SharpAccount account, SharpPlayer? namedCharacter, string password,
		CancellationToken ct)
	{
		// A character-name identifier authenticates only via that specific character's own
		// password: the owning account's password (or any *other* linked character's password)
		// must not be accepted through this identifier.
		if (namedCharacter is not null)
			return account.AllowCharacterPasswordAccountLogin && await CharacterPasswordMatchesAsync(namedCharacter, password);

		// Empty stored hashes never match at the account level: God's PennMUSH-default empty
		// character password stays a telnet-connect special case, and the pre-generated
		// (unclaimed) admin account stays unlobbable until first-run setup claims it.
		if (!string.IsNullOrEmpty(account.PasswordHash)
			&& passwordService.PasswordIsValid(password, account.PasswordHash))
			return true;

		if (!account.AllowCharacterPasswordAccountLogin)
			return false;

		var characters = await database.GetCharactersForAccountAsync(account.Id!, ct);
		return await characters.ToAsyncEnumerable().AnyAsync(async (character, _) => await CharacterPasswordMatchesAsync(character, password));
	}

	private async ValueTask<bool> CharacterPasswordMatchesAsync(SharpPlayer character, string password)
	{
		if (string.IsNullOrEmpty(character.PasswordHash))
			return false;

		if (!passwordService.PasswordIsValid(password, character.PasswordHash))
			return false;

		if (passwordService.NeedsRehash(character.PasswordHash))
			await passwordService.RehashPasswordAsync(character, password);

		return true;
	}

	public ValueTask<bool> HasAnyAccountAsync(CancellationToken ct = default)
		=> database.HasAnyAccountAsync(ct);

	public async ValueTask<Result<SharpAccount>> CreateAccountAsync(string username, string? email, string password, CancellationToken ct = default)
	{
		if (SystemAccount.IsReserved(username))
			return new Error<string>($"Username '{username}' is reserved.");

		if (!AccountPasswordRule.Accepts(password))
			return new Error<string>(AccountPasswordRule.Requirement);

		if (await database.GetAccountByUsernameAsync(username, ct) is not null)
			return new Error<string>($"Username '{username}' is already taken.");

		if (string.IsNullOrWhiteSpace(email))
			email = null;

		if (email is not null && await database.GetAccountByEmailAsync(email, ct) is not null)
			return new Error<string>($"Email '{email}' is already registered.");

		return await database.CreateAccountAsync(username, email, passwordService.HashPassword(password), ct);
	}

	public async ValueTask<bool> UsernameExistsAsync(string username, CancellationToken ct = default)
		=> await database.GetAccountByUsernameAsync(username, ct) is not null;

	public async ValueTask<bool> EmailExistsAsync(string email, CancellationToken ct = default)
		=> await database.GetAccountByEmailAsync(email, ct) is not null;

	public ValueTask ForcePasswordChangeAsync(string accountId, CancellationToken ct = default)
		=> database.UpdateAccountMustChangePasswordAsync(accountId, true, ct);

	public async ValueTask<Result<Success>> ChangePasswordAsync(string accountId, string oldPassword, string newPassword, CancellationToken ct = default)
	{
		var account = await database.GetAccountByIdAsync(accountId, ct);
		if (account is null)
			return new Error<string>("Account not found.");

		if (string.IsNullOrEmpty(account.PasswordHash) || !passwordService.PasswordIsValid(oldPassword, account.PasswordHash))
			return new Error<string>("Current password is incorrect.");

		if (!AccountPasswordRule.Accepts(newPassword))
			return new Error<string>(AccountPasswordRule.Requirement);

		var newHash = passwordService.HashPassword(newPassword);
		await database.UpdateAccountPasswordAsync(accountId, newHash, ct);
		await database.UpdateAccountMustChangePasswordAsync(accountId, false, ct);
		return new Success();
	}

	public async ValueTask<Result<Success>> ChangeEmailAsync(string accountId, string? newEmail, string currentPassword, CancellationToken ct = default)
	{
		var account = await database.GetAccountByIdAsync(accountId, ct);
		if (account is null)
			return new Error<string>("Account not found.");

		if (string.IsNullOrEmpty(account.PasswordHash) || !passwordService.PasswordIsValid(currentPassword, account.PasswordHash))
			return new Error<string>("Current password is incorrect.");

		if (string.IsNullOrWhiteSpace(newEmail))
			newEmail = null;

		if (newEmail is not null && await database.GetAccountByEmailAsync(newEmail, ct) is not null)
			return new Error<string>($"Email '{newEmail}' is already registered.");

		await database.UpdateAccountEmailAsync(accountId, newEmail, ct);
		return new Success();
	}

	public async ValueTask<Result<Success>> ChangeUsernameAsync(string accountId, string newUsername, CancellationToken ct = default)
	{
		// Usernames are matched case-insensitively, so a change of case alone ("admin" -> "Admin")
		// finds the account being renamed. That is not a collision.
		if (await database.GetAccountByUsernameAsync(newUsername, ct) is { } existing && existing.Id != accountId)
			return new Error<string>($"Username '{newUsername}' is already taken.");

		await database.UpdateAccountUsernameAsync(accountId, newUsername, ct);
		return new Success();
	}

	public ValueTask<IReadOnlyList<SharpPlayer>> GetCharactersAsync(string accountId, CancellationToken ct = default)
		=> database.GetCharactersForAccountAsync(accountId, ct);

	/// <remarks>
	/// The account's cached role and permission scopes are derived from its characters, so linking
	/// one makes them stale. Invalidating here rather than at each caller is what makes a brand-new
	/// player's first character take effect immediately instead of on the cache's next expiry:
	/// every route to a link — the REST endpoints, the connect screen's CREATE command, bootstrap/setup — goes
	/// through this method, so none of them can forget.
	/// </remarks>
	public async ValueTask LinkCharacterAsync(string accountId, DBRef characterRef, CancellationToken ct = default)
	{
		if (await database.LinkCharacterToAccountAsync(accountId, characterRef, ct) is Linked)
			await RaiseLinkAsync(accountId, characterRef, ct);
		if (claimsInvalidator is not null)
			await claimsInvalidator.InvalidateAsync(accountId, ct);
	}

	public async ValueTask<CharacterClaim> ClaimCharacterAsync(string accountId, string characterName, string password,
		CancellationToken ct = default)
	{
		var character = await objects.GetPlayerByNameOrAliasAsync(characterName, ct).FirstOrDefaultAsync(ct);
		if (character is null)
			return new NotFound();

		if (await CharacterPasswordMatchesAsync(character, password))
			return await AttachCharacterAsync(accountId, character, ct) switch
			{
				SharpPlayer linked => linked,
				LinkedElsewhere elsewhere => elsewhere,
			};

		// The password of the account that holds the character moves it here: whoever holds that account
		// already holds the character.
		return await database.GetAccountForCharacterAsync(character.Object.DBRef, ct) is { } holder
			&& holder.Id != accountId
			&& !string.IsNullOrEmpty(holder.PasswordHash)
			&& passwordService.PasswordIsValid(password, holder.PasswordHash)
				? await MoveCharacterAsync(holder, accountId, character, ct)
				: new NotFound();
	}

	private async ValueTask<CharacterClaim> MoveCharacterAsync(SharpAccount holder, string accountId, SharpPlayer character,
		CancellationToken ct)
	{
		// God never leaves its account, so its holder's password cannot carry it elsewhere.
		if (await UnlinkCharacterAsync(holder.Id!, character.Object.DBRef, ct) is not Success)
			return new LinkedElsewhere(character, holder);

		return await AttachCharacterAsync(accountId, character, ct) switch
		{
			SharpPlayer linked => linked,
			LinkedElsewhere elsewhere => elsewhere,
		};
	}

	public async ValueTask<CharacterLink> AttachCharacterAsync(string accountId, SharpPlayer character, CancellationToken ct = default)
	{
		// The store checks for another holder inside the write, so two claims racing for one character
		// cannot both land.
		var written = await database.LinkCharacterToAccountAsync(accountId, character.Object.DBRef, ct);
		if (written is SharpAccount holder)
			return new LinkedElsewhere(character, holder);

		if (written is Linked)
			await RaiseLinkAsync(accountId, character.Object.DBRef, ct);

		if (claimsInvalidator is not null)
			await claimsInvalidator.InvalidateAsync(accountId, ct);
		return character;
	}

	/// <remarks>
	/// The security-relevant direction: unlinking the last character drops the account back to Guest,
	/// and leaving Player scopes cached would keep granting them after the entitlement is gone.
	/// </remarks>
	public async ValueTask<Result<Success>> UnlinkCharacterAsync(string accountId, DBRef characterRef, CancellationToken ct = default)
	{
		if (characterRef.Number == 1)
			return new Error<string>("God cannot be unlinked from its account.");

		if (await database.UnlinkCharacterFromAccountAsync(accountId, characterRef, ct))
			await RaiseUnlinkAsync(accountId, characterRef, ct);
		if (claimsInvalidator is not null)
			await claimsInvalidator.InvalidateAsync(accountId, ct);
		return new Success();
	}

	public ValueTask<SharpAccount?> GetAccountForCharacterAsync(DBRef characterRef, CancellationToken ct = default)
		=> database.GetAccountForCharacterAsync(characterRef, ct);

	/// <summary>
	/// <c>PLAYER`LINK</c> / <c>PLAYER`UNLINK</c>, raised here because every route to a link (commands, the portal,
	/// claims, setup) passes through this service. The objid is read back so a caller holding a bare dbref still
	/// hands softcode a full one.
	/// </summary>
	private async ValueTask RaiseLinkAsync(string accountId, DBRef characterRef, CancellationToken ct)
	{
		if (events is not null)
			await events.Value.TriggerEventAsync(SharpEvents.PlayerLink, null, await ObjidAsync(characterRef, ct), AccountHolders.RefOf(accountId));
	}

	private async ValueTask RaiseUnlinkAsync(string accountId, DBRef characterRef, CancellationToken ct)
	{
		if (events is not null)
			await events.Value.TriggerEventAsync(SharpEvents.PlayerUnlink, null, await ObjidAsync(characterRef, ct), AccountHolders.RefOf(accountId));
	}

	private async ValueTask<string> ObjidAsync(DBRef characterRef, CancellationToken ct)
		=> (await objects.GetBaseObjectNodeAsync(characterRef, ct) is { } found ? found.DBRef : characterRef).ToString();

	public async ValueTask<bool> IsGodsAccountAsync(string accountId, CancellationToken ct = default)
		=> await database.GetAccountForCharacterAsync(new DBRef(1), ct) is { } holder && holder.Id == accountId;

	public ValueTask<SharpAccount?> GetByIdAsync(string accountId, CancellationToken ct = default)
		=> database.GetAccountByIdAsync(accountId, ct);

	public ValueTask<SharpAccount?> GetByUsernameAsync(string username, CancellationToken ct = default)
		=> database.GetAccountByUsernameAsync(username, ct);

	public ValueTask<SharpAccount?> GetByEmailAsync(string email, CancellationToken ct = default)
		=> database.GetAccountByEmailAsync(email, ct);

	public async ValueTask<Result<Success>> SetAccountStatusAsync(string accountId, AccountStatus status, CancellationToken ct = default)
	{
		var account = await database.GetAccountByIdAsync(accountId, ct);
		if (account is null)
			return new Error<string>("Account not found.");

		if (SystemAccount.IsReserved(account.Username))
			return new Error<string>("The system account's status cannot be changed.");

		if (status is not AccountStatus.Active && await IsGodsAccountAsync(accountId, ct))
			return new Error<string>("God's account cannot be disabled, closed or deleted.");

		await database.UpdateAccountStatusAsync(accountId, status, ct);
		await StatusChangedAsync(accountId, status, ct);
		return new Success();
	}

	public async ValueTask<Result<Success>> BanAsync(AccountBan ban, CancellationToken ct = default)
	{
		var account = await database.GetAccountByIdAsync(ban.AccountId, ct);
		if (account is null)
			return new Error<string>("Account not found.");

		if (SystemAccount.IsReserved(account.Username))
			return new Error<string>("The system account cannot be banned.");

		if (await IsGodsAccountAsync(ban.AccountId, ct))
			return new Error<string>("God's account cannot be banned.");

		if (!await database.BanAccountAsync(ban, ct))
			return new Error<string>("Account not found.");

		await StatusChangedAsync(ban.AccountId, AccountStatus.Disabled, ct);
		return new Success();
	}

	public async ValueTask<Found<None>> LiftBanAsync(string accountId, CancellationToken ct = default)
	{
		if (!await database.LiftAccountBanAsync(accountId, cancellationToken: ct))
			return new NotFound();

		await StatusChangedAsync(accountId, AccountStatus.Active, ct);
		return new None();
	}

	public async ValueTask<IReadOnlyList<AccountBan>> LiftExpiredBansAsync(DateTimeOffset now, CancellationToken ct = default)
	{
		var lifted = new List<AccountBan>();
		foreach (var ban in (await database.GetAccountBansAsync(ct)).Where(ban => ban.HasExpired(now)))
		{
			// The store checks the expiry again inside its write, so a ban renewed since the read stays.
			if (!await database.LiftAccountBanAsync(ban.AccountId, now, ct)) continue;
			await StatusChangedAsync(ban.AccountId, AccountStatus.Active, ct);
			lifted.Add(ban);
		}

		return lifted;
	}

	public ValueTask<AccountBan?> GetBanAsync(string accountId, CancellationToken ct = default)
		=> database.GetAccountBanAsync(accountId, ct);

	public ValueTask<IReadOnlyList<AccountBan>> GetBansAsync(CancellationToken ct = default)
		=> database.GetAccountBansAsync(ct);

	/// <summary>What follows a status change that is already stored.</summary>
	private async ValueTask StatusChangedAsync(string accountId, AccountStatus status, CancellationToken ct)
	{
		// Only an active account's roles reach its characters.
		if (claimsInvalidator is not null)
			await claimsInvalidator.InvalidateAsync(accountId, ct);

		if (status is AccountStatus.Active)
			return;

		// Status is persisted first because it is the durable gate: every authenticated request
		// re-reads the account and rejects a non-Active one, so a token stops working at its next
		// request even if the revoke below fails. Revocation and ban enforcement are attempted
		// independently — a failure in the first must not skip the second, which is what drops live
		// connections that never re-authenticate.
		try
		{
			await accountSessionStore.RevokeAllForAccountAsync(accountId, ct);
		}
		finally
		{
			if (banEnforcer is not null)
			{
				await banEnforcer.EnforceAccountBanAsync(accountId, ct);
			}
		}
	}

	public ValueTask<Result<Success>> DisableAccountAsync(string accountId, CancellationToken ct = default)
		=> SetAccountStatusAsync(accountId, AccountStatus.Disabled, ct);

	public ValueTask<Result<Success>> CloseAccountAsync(string accountId, CancellationToken ct = default)
		=> SetAccountStatusAsync(accountId, AccountStatus.Closed, ct);

	public ValueTask<Result<Success>> MarkAccountDeletedAsync(string accountId, CancellationToken ct = default)
		=> SetAccountStatusAsync(accountId, AccountStatus.Deleted, ct);

	public async ValueTask<SharpAccount> GetOrCreateSystemAccountAsync(CancellationToken ct = default)
		=> await database.GetAccountByUsernameAsync(SystemAccount.Username, ct)
			?? await CreateUnclaimedAccountAsync(SystemAccount.Username, ct);

	public async ValueTask<Result<Success>> SetPasswordAsync(string accountId, string newPassword, bool mustChangePassword, CancellationToken ct = default)
	{
		var account = await database.GetAccountByIdAsync(accountId, ct);
		if (account is null)
			return new Error<string>("Account not found.");

		if (!AccountPasswordRule.Accepts(newPassword))
			return new Error<string>(AccountPasswordRule.Requirement);

		var newHash = passwordService.HashPassword(newPassword);
		await database.UpdateAccountPasswordAsync(accountId, newHash, ct);
		await database.UpdateAccountMustChangePasswordAsync(accountId, mustChangePassword, ct);
		return new Success();
	}

	public ValueTask<SharpAccount> CreateUnclaimedAccountAsync(string username, CancellationToken ct = default)
		=> database.CreateAccountAsync(username, null, string.Empty, ct);

	public ValueTask<Result<Success>> EnableAccountAsync(string accountId, CancellationToken ct = default)
		=> SetAccountStatusAsync(accountId, AccountStatus.Active, ct);

	public ValueTask<IReadOnlyList<SharpAccount>> GetAllAccountsAsync(CancellationToken ct = default)
		=> database.GetAllAccountsAsync(ct);
}
