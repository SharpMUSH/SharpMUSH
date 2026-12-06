using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// What a mortal learns about objects through functions, as PennMUSH answers it (parity scenario 69-mortal-reach).
/// </summary>
public class MortalReachParityTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IConnectionService ConnectionService => WebAppFactoryArg.Services.GetRequiredService<IConnectionService>();
	private IMUSHCodeParser Parser => WebAppFactoryArg.CommandParser;
	private IMediator Mediator => WebAppFactoryArg.Services.GetRequiredService<IMediator>();

	private async Task<string> AsGod(string expression)
		=> (await Parser.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task<string> As(TestIsolationHelpers.TestPlayer who, string expression)
		=> (await WebAppFactoryArg.CommandParserFor(who.DbRef, who.Handle)
			.EvaluateAsync(MarkupText.Plain(expression))).ToPlainText().Trim();

	private async Task Run(TestIsolationHelpers.TestPlayer who, string command)
		=> await WebAppFactoryArg.CommandParserFor(who.DbRef, who.Handle)
			.CommandParse(who.Handle, ConnectionService, MarkupText.Plain(command));

	/// <summary>Two mortals in a room of their own, each holding a thing.</summary>
	private async Task<(DBRef Room, TestIsolationHelpers.TestPlayer Owner, TestIsolationHelpers.TestPlayer Other)> Pair(string prefix)
	{
		var room = DBRef.Parse(await AsGod($"dig({TestIsolationHelpers.GenerateUniqueName(prefix + "Room")})"));
		var owner = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, prefix + "Own", room);
		var other = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(WebAppFactoryArg.Services, Mediator,
			ConnectionService, prefix + "Oth", room);
		await AsGod($"tel(#{owner.DbRef.Number},{room})");
		await AsGod($"tel(#{other.DbRef.Number},{room})");
		return (room, owner, other);
	}

	[Test]
	public async ValueTask VisibleAsksWhetherTheLookerCanExamine()
	{
		var (_, owner, other) = await Pair("Visible");
		var thing = await As(owner, $"create({TestIsolationHelpers.GenerateUniqueName("VisThing")})");

		await Assert.That(await As(other, $"visible(me,{thing})")).IsEqualTo("0");
		await Assert.That(await As(owner, $"visible(me,{thing})")).IsEqualTo("1");
	}

	[Test]
	public async ValueTask ConnAnswersWholeSeconds()
	{
		var (_, owner, other) = await Pair("Conn");

		await Assert.That(await As(other, $"conn(#{owner.DbRef.Number})")).Matches("^[0-9]+$");
	}

	[Test]
	public async ValueTask ObjectFunctionsAnswerDbrefsNotObjids()
	{
		var (room, owner, _) = await Pair("Refs");
		var thing = await As(owner, $"create({TestIsolationHelpers.GenerateUniqueName("RefThing")})");
		var number = DBRef.Parse(thing).Number;

		await Assert.That(await As(owner, "lcon(here)")).DoesNotContain(":");
		await Assert.That(await As(owner, "where(me)")).IsEqualTo($"#{room.Number}");
		await Assert.That(await As(owner, "room(me)")).IsEqualTo($"#{room.Number}");
		await Assert.That(await As(owner, $"rloc({thing},2)")).IsEqualTo($"#{room.Number}");
		await Assert.That(await As(owner, $"pmatch({owner.Name})")).IsEqualTo($"#{owner.DbRef.Number}");
		await Assert.That(await As(owner, "con(me)")).IsEqualTo($"#{number}");
	}

	[Test]
	public async ValueTask EntrancesListsWhatIsHomedHereThatYouMayExamine()
	{
		var (room, owner, other) = await Pair("Entr");
		var mine = await As(owner, $"create({TestIsolationHelpers.GenerateUniqueName("EntrMine")})");
		var theirs = await As(other, $"create({TestIsolationHelpers.GenerateUniqueName("EntrTheirs")})");
		await AsGod($"link({mine},{room})");
		await AsGod($"link({theirs},{room})");

		var seen = await As(owner, $"entrances(#{room.Number})");

		await Assert.That(seen.Split(' ')).Contains($"#{DBRef.Parse(mine).Number}");
		await Assert.That(seen.Split(' ')).DoesNotContain($"#{DBRef.Parse(theirs).Number}");
		await Assert.That(await AsGod($"entrances(#{room.Number})")).Contains($"#{DBRef.Parse(theirs).Number}");
	}

	[Test]
	public async ValueTask LsearchThatFindsNothingSaysSo()
	{
		var (_, owner, _) = await Pair("Lsearch");

		await Assert.That(await As(owner, "lsearch(me,name,NoSuchThingAnywhere*)")).IsEqualTo(string.Empty);
		await Assert.That(await As(owner, "nsearch(me,name,NoSuchThingAnywhere*)")).IsEqualTo("0");

		await Assert.That(WebAppFactoryArg.Notifications.Localized(nameof(ErrorMessages.Notifications.SearchNothingFound))
			.Count(call => call.Recipient?.Number == owner.DbRef.Number)).IsEqualTo(1);
	}

	[Test]
	public async ValueTask RnumSearchesTheExecutorsOwnLocation()
	{
		var (_, owner, other) = await Pair("Rnum");
		var name = TestIsolationHelpers.GenerateUniqueName("RnumThing");
		var thing = await As(owner, $"create({name})");
		await Run(owner, $"drop {name}");

		await Assert.That(await As(other, $"rnum(here,{name})")).IsEqualTo($"#{DBRef.Parse(thing).Number}");
	}

	[Test]
	public async ValueTask CpattrFromAnUnreadableAttributeIsRefused()
	{
		var (_, owner, other) = await Pair("Cpattr");
		var thing = await As(owner, $"create({TestIsolationHelpers.GenerateUniqueName("CpSecret")})");
		await As(owner, $"attrib_set({thing}/SECRET,hidden)");
		await Run(owner, $"drop {thing}");
		var mine = await As(other, $"create({TestIsolationHelpers.GenerateUniqueName("CpMine")})");

		await Run(other, $"@cpattr {thing}/SECRET={mine}/COPY");

		await Assert.That(WebAppFactoryArg.Notifications.Localized(nameof(ErrorMessages.Notifications.PermissionDeniedReadAttribute))
			.Any(call => call.Recipient?.Number == other.DbRef.Number)).IsTrue();
		await Assert.That(await As(other, $"get({mine}/COPY)")).IsEqualTo(string.Empty);
	}
}
