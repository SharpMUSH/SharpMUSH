using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// Refuses a default lock option that is not a lock, so <c>@config/set</c>, the configuration page and startup turn
/// it away instead of every new player being created without the lock. Here rather than in
/// <c>ValidateSharpOptions</c> because the lock grammar is this project's, which the configuration project cannot see.
/// </summary>
public sealed class ValidateDefaultLocks : IValidateOptions<SharpMUSHOptions>
{
	public ValidateOptionsResult Validate(string? name, SharpMUSHOptions options)
		=> options.Flag.PlayerBasicLock is var key && (key.Length == 0 || BooleanExpressionParser.IsWellFormed(key))
			? ValidateOptionsResult.Success
			: ValidateOptionsResult.Fail(
				$"player_basic_lock is '{key}', which is not a lock. Give one as @lock takes it, such as =me, or leave it empty for none.");
}
