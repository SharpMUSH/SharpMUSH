using System.Globalization;
using System.Text.RegularExpressions;
using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>
/// The time of day in a room, which <c>timeofday()</c> gives: the room's own <c>ICTIME</c>, else what the package that fills
/// the slot <c>engine/time-of-day</c> gives, else the real time in the server's time zone.
/// </summary>
public sealed partial class TimeOfDayService(IPackageRegistryService registry, IMediator mediator, IAttributeService attributes, TimeProvider clock)
{
	/// <summary>The slot a package's attribute fills to say what time of day it is in the game.</summary>
	public static readonly string Slot = PackageSlotNames.Full(PackageSlotNames.Engine, "time-of-day");

	/// <summary>The attribute that gives a room, or the rooms it is the parent of, a time of day of its own.</summary>
	public const string RoomAttribute = "ICTIME";

	/// <summary>Set while the slot's attribute runs: a <c>timeofday()</c> in it does not run it again.</summary>
	private static readonly AsyncLocal<bool> Asking = new();

	/// <summary>The time of day in <paramref name="room"/> at <paramref name="instant"/>, or now when that is null.</summary>
	public async ValueTask<TimeOnly> InAsync(IMUSHCodeParser parser, AnySharpObject room, DateTimeOffset? instant)
	{
		var at = instant ?? clock.GetUtcNow();
		return await OwnAsync(room) ?? await GivenAsync(parser, room, at)
			?? TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, clock.LocalTimeZone).DateTime);
	}

	/// <summary><paramref name="text"/> as a time of day, from <c>0:00</c> to <c>23:59</c>, or null when it is not one.</summary>
	public static TimeOnly? Read(string text)
		=> Clock().Match(text.Trim()) is { Success: true } match
			? new TimeOnly(int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture))
			: null;

	private async ValueTask<TimeOnly?> OwnAsync(AnySharpObject room)
		=> await attributes.GetAttributeAsync(room, room, RoomAttribute, IAttributeService.AttributeMode.Read) is SharpAttribute[] own
			? Read(own[^1].Value.ToPlainText())
			: null;

	private async ValueTask<TimeOnly?> GivenAsync(IMUSHCodeParser parser, AnySharpObject room, DateTimeOffset at)
	{
		if (Asking.Value || await FillerAsync() is not var (holder, attribute)) return null;
		Asking.Value = true;
		try
		{
			var given = await attributes.EvaluateAttributeFunctionAsync(parser, holder, holder, attribute, new()
			{
				["0"] = new CallState(room.Object().DBRef.ToString()),
				["1"] = new CallState(at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
			});
			return Read(given.ToPlainText());
		}
		finally
		{
			Asking.Value = false;
		}
	}

	/// <summary>The object and attribute that fill the slot; null when no package does, or its object is gone.</summary>
	private async ValueTask<(AnySharpObject Holder, string Attribute)?> FillerAsync()
	{
		var installed = await registry.GetInstalledPackagesAsync();
		var fillers = installed.SelectMany(package => (package.Contributions ?? []).Where(contribution => contribution.Slot == Slot)
			.Select(contribution => (package.Id, contribution))).ToList();
		if (fillers.Count == 0) return null;
		foreach (var (_, at, attribute) in await PackageSlotListing.PlacedAsync(registry, installed, fillers))
		{
			if (await mediator.Send(new GetObjectNodeQuery(at)) is AnySharpObject holder) return (holder, attribute);
		}

		return null;
	}

	[GeneratedRegex(@"^([01]?[0-9]|2[0-3]):([0-5][0-9])\z", RegexOptions.CultureInvariant)]
	private static partial Regex Clock();
}
