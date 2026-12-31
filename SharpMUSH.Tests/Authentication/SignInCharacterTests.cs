using System.Collections.Immutable;
using NSubstitute;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;

namespace SharpMUSH.Tests.Authentication;

/// <summary>
/// <see cref="SignInCharacter"/>: the character an account signs in as when the tab names none, the one it starred on the
/// account page (portal.signin).
/// </summary>
public class SignInCharacterTests
{
	private static readonly PreferenceGroup Group = BuiltInPreferences.Find(new PreferenceGroupRef("portal", SignInPreferences.GroupName))!;
	private static readonly DBRef Holder = new(90);

	private static SharpPlayer Player(int key, long created)
	{
		var obj = new SharpObject
		{
			Key = key,
			CreationTime = created,
			Name = $"C{key}",
			Type = "Player",
			Locks = ImmutableDictionary<string, SharpLockData>.Empty,
			Owner = new(async ct => { await ValueTask.CompletedTask; return null!; }),
			Grants = new(_ => Task.FromResult(ObjectGrants.None)),
			Powers = new(() => AsyncEnumerable.Empty<SharpPower>()),
			Attributes = new(() => AsyncEnumerable.Empty<SharpAttribute>()),
			LazyAttributes = new(() => AsyncEnumerable.Empty<LazySharpAttribute>()),
			AllAttributes = new(() => AsyncEnumerable.Empty<SharpAttribute>()),
			LazyAllAttributes = new(() => AsyncEnumerable.Empty<LazySharpAttribute>()),
			Flags = new(() => AsyncEnumerable.Empty<SharpObjectFlag>()),
			Parent = new(async ct => { await ValueTask.CompletedTask; return new None(); }),
			Zone = new(async ct => { await ValueTask.CompletedTask; return new None(); }),
			Children = new(() => AsyncEnumerable.Empty<SharpObject>()),
		};

		return new SharpPlayer
		{
			Object = obj,
			Aliases = [],
			Location = new(async ct => { await ValueTask.CompletedTask; return null!; }),
			Home = new(async ct => { await ValueTask.CompletedTask; return null!; }),
			PasswordHash = string.Empty,
			PasswordSalt = null,
			Quota = 20,
		};
	}

	private static readonly SharpPlayer Ash = Player(5, 100);
	private static readonly SharpPlayer Brin = Player(6, 200);
	private static readonly IReadOnlyList<SharpPlayer> Both = [Ash, Brin];

	/// <summary>A preference service holding the starred <paramref name="character"/> for the account.</summary>
	private static (SignInCharacter Chooser, IPreferenceService Preferences) With(string character, string unlisted = "")
	{
		var preferences = Substitute.For<IPreferenceService>();
		preferences.FindGroupAsync(Group.Id, Arg.Any<CancellationToken>()).Returns(new ValueTask<Found<PreferenceGroup>>(Group));
		preferences.HolderAsync(Group, "acct", null, Arg.Any<CancellationToken>()).Returns(new ValueTask<Result<DBRef>>(Holder));
		IReadOnlyList<PreferenceReading> readings =
		[
			new(Group.Spec.Keys.Single(k => k.Key == SignInPreferences.Character), character, character.Length > 0),
			new(Group.Spec.Keys.Single(k => k.Key == SignInPreferences.Unlisted), unlisted, unlisted.Length > 0),
		];
		preferences.ReadAsync(Group, Holder, Arg.Any<CancellationToken>()).Returns(new ValueTask<IReadOnlyList<PreferenceReading>>(readings));
		return (new SignInCharacter(preferences), preferences);
	}

	[Test]
	public async Task With_no_choice_there_is_none_and_the_caller_takes_the_first()
	{
		await Assert.That(await With("").Chooser.PreferredAsync("acct", Both)).IsNull();
	}

	[Test]
	public async Task The_starred_character_is_signed_in_as()
	{
		await Assert.That(await With("#6:200").Chooser.PreferredAsync("acct", Both)).IsEqualTo(Brin);
	}

	[Test]
	public async Task The_unlisted_characters_are_read_and_what_is_no_objid_is_passed_over()
	{
		await Assert.That(await With("").Chooser.UnlistedAsync("acct")).IsEmpty();
		await Assert.That(await With("", "#6:200  gone #7:300").Chooser.UnlistedAsync("acct"))
			.IsEquivalentTo(new[] { Brin.Object.DBRef, new DBRef(7, 300) });
	}

	[Test]
	public async Task A_character_the_account_no_longer_owns_is_passed_over()
	{
		await Assert.That(await With("#6:999").Chooser.PreferredAsync("acct", Both)).IsNull()
			.Because("a recycled dbref with another creation time is somebody else");
		await Assert.That(await With("#7:300").Chooser.PreferredAsync("acct", Both)).IsNull();
	}
}
