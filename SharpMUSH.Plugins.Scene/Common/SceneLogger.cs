using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.Scene.Common;

/// <summary>
/// The scene package's Scene Logger, and the pose-type catalogue it holds: one <c>TYPE`&lt;KEY&gt;</c>
/// attribute of JSON per type (<see cref="PoseTypes.Read"/>). The catalogue is read from the logger itself,
/// never its parents, and only attributes one level deep, so <c>TYPE`IC`FORMAT</c> is not a type.
/// </summary>
public static class SceneLogger
{
	private const string TypePrefix = "TYPE`";
	private const string DetailPrefix = "DETAIL`";
	private const string DetailSlot = "SLOT`DETAILS";
	private const string ActionPrefix = "ACTION`";
	private const string ActionSlot = "SLOT`POSE`ACTIONS";
	private const string FreeTimesPrefix = "FREETIMES`";
	private const string FreeTimesSlot = "SLOT`FREE`TIMES";

	/// <summary>The Scene Logger, or null when the scene package is not installed.</summary>
	public static async ValueTask<AnySharpObject?> FindAsync(IServiceProvider services)
	{
		if (services.GetService<IPackageRegistryService>() is not { } registry
			|| (await registry.GetPackageObjectsAsync("scene")).FirstOrDefault(o => o.Ref == "logger") is not { } record
			|| !DBRef.TryParse(record.Objid, out var parsed) || parsed is not { } reference)
			return null;

		var mediator = services.GetRequiredService<IMediator>();
		return await mediator.Send(new GetObjectNodeQuery(reference)) is AnySharpObject logger ? logger : null;
	}

	/// <summary>Every pose type the logger defines, in order, and the attributes that do not read as one.</summary>
	public static async ValueTask<PoseTypeCatalogue> CatalogueAsync(IServiceProvider services)
	{
		if (await FindAsync(services) is not { } logger) return PoseTypeCatalogue.Empty;

		var attributes = services.GetRequiredService<IAttributeService>();
		if (await attributes.GetAttributePatternAsync(logger, logger, TypePrefix + "*", false, IAttributeService.AttributePatternMode.Wildcard)
			is not SharpAttribute[] found)
			return PoseTypeCatalogue.Empty;

		var types = new List<PoseType>();
		var problems = new List<PoseTypeProblem>();
		foreach (var attribute in found)
		{
			var name = attribute.LongName;
			if (!name.StartsWith(TypePrefix, StringComparison.OrdinalIgnoreCase)) continue;
			var key = name[TypePrefix.Length..];
			if (key.Length == 0 || key.Contains('`')) continue;

			switch (PoseTypes.Read(key, attribute.Value.ToPlainText()))
			{
				case PoseType type:
					types.Add(type);
					break;
				case Error<string> error:
					problems.Add(new PoseTypeProblem(key.ToLowerInvariant(), error.Value));
					break;
			}
		}

		return new PoseTypeCatalogue(
			[.. types.OrderBy(t => t.Order).ThenBy(t => t.Key, StringComparer.Ordinal)],
			[.. problems.OrderBy(p => p.Key, StringComparer.Ordinal)]);
	}

	/// <summary>
	/// Every scene detail the logger defines, in order, and the attributes that do not read as one: the
	/// <c>DETAIL`&lt;KEY&gt;</c> attributes of the packages that fill the <c>scene/details</c> slot (listed in the
	/// logger's <c>SLOT`DETAILS</c>), then each <c>DETAIL`&lt;KEY&gt;</c> on the logger whose key none of them took. A
	/// contribution with leaves under it stands for its leaves, so one package can add several details.
	/// </summary>
	public static async ValueTask<SceneDetailCatalogue> DetailsAsync(IServiceProvider services)
	{
		if (await FindAsync(services) is not { } logger) return SceneDetailCatalogue.Empty;

		var entries = await SlotAttributesAsync(services, logger, DetailSlot, DetailPrefix);
		var details = new List<SceneDetail>();
		var problems = new List<SceneDetailProblem>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var attribute in entries)
		{
			var key = attribute.LongName?.Split('`')[^1] ?? string.Empty;
			if (key.Length == 0 || !seen.Add(key)) continue;

			switch (SceneDetails.Read(key, attribute.Value.ToPlainText()))
			{
				case SceneDetail detail:
					details.Add(detail);
					break;
				case Error<string> error:
					problems.Add(new SceneDetailProblem(key.ToLowerInvariant(), error.Value));
					break;
			}
		}

		return new SceneDetailCatalogue(
			[.. details.OrderBy(d => d.Order).ThenBy(d => d.Key, StringComparer.Ordinal)],
			[.. problems.OrderBy(p => p.Key, StringComparer.Ordinal)]);
	}

	/// <summary>
	/// Whether an owner may make a scene private: the scene package's <c>private-scenes</c> setting. True without the
	/// package or the setting.
	/// </summary>
	public static async ValueTask<bool> PrivateScenesAsync(IServiceProvider services) =>
		await FindAsync(services) is not { } logger
		|| await WordsAsync(services, logger, "DATA`CONFIG`PRIVATE-SCENES") is not ["0"];

	/// <summary>
	/// How out-of-character lines are written: the scene package's settings, each its default when the package or the
	/// setting is missing.
	/// </summary>
	public static async ValueTask<OocStyle> OocStyleAsync(IServiceProvider services) =>
		await FindAsync(services) is { } logger
			? new OocStyle(
				await TextAsync(services, logger, "DATA`CONFIG`OOC-MARK") ?? OocStyle.Default.Mark,
				await TextAsync(services, logger, "DATA`CONFIG`OOC-SCENE-MARK") ?? OocStyle.Default.SceneMark,
				await TextAsync(services, logger, "DATA`CONFIG`OOC-SAYS") is "1")
			: OocStyle.Default;

	/// <summary>
	/// The route that answers when players are free, for the portal's scheduling form: the first contribution to the scene
	/// package's <c>scene/free-times</c> slot that is a route on the HTTP handler. Null when no package fills the slot.
	/// </summary>
	public static async ValueTask<string?> FreeTimesRouteAsync(IServiceProvider services) =>
		await FindAsync(services) is { } logger
			? (await SlotAttributesAsync(services, logger, FreeTimesSlot, FreeTimesPrefix))
				.Select(attribute => attribute.Value.ToPlainText().Trim())
				.FirstOrDefault(PoseActions.IsRoute)
			: null;

	/// <summary>
	/// Every pose action the scene package's <c>scene/pose-actions</c> slot holds, in the slot's order, and the
	/// <c>ACTION`</c> attributes that do not read as one: the packages' <c>ACTION`&lt;KEY&gt;</c> attributes listed in the
	/// logger's <c>SLOT`POSE`ACTIONS</c>, then each <c>ACTION`&lt;KEY&gt;</c> set on the logger by hand whose key none of
	/// them took. A contribution with leaves under it stands for its leaves.
	/// </summary>
	public static async ValueTask<PoseActionCatalogue> PoseActionsAsync(IServiceProvider services)
	{
		if (await FindAsync(services) is not { } logger) return PoseActionCatalogue.Empty;

		var actions = new List<PoseAction>();
		var problems = new List<PoseActionProblem>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var attribute in await SlotAttributesAsync(services, logger, ActionSlot, ActionPrefix))
		{
			var key = attribute.LongName?.Split('`')[^1] ?? string.Empty;
			if (key.Length == 0 || !seen.Add(key)) continue;

			switch (PoseActions.Read(key, attribute.Value.ToPlainText()))
			{
				case PoseAction action:
					actions.Add(action);
					break;
				case Error<string> error:
					problems.Add(new PoseActionProblem(key.ToLowerInvariant(), error.Value));
					break;
			}
		}

		return new PoseActionCatalogue(actions, [.. problems.OrderBy(p => p.Key, StringComparer.Ordinal)]);
	}

	/// <summary>
	/// The attributes a list slot on the logger holds, in its order: each word of <paramref name="slot"/> (or the leaves
	/// under it), then each <paramref name="prefix"/><c>&lt;KEY&gt;</c> on the logger itself, one level deep, that is
	/// not one of the words. A package that attaches its contribution to the logger is in the slot already, so its
	/// attribute is not read twice, even when it is the root of several.
	/// </summary>
	private static async ValueTask<List<SharpAttribute>> SlotAttributesAsync(IServiceProvider services, AnySharpObject logger,
		string slot, string prefix)
	{
		var entries = new List<SharpAttribute>();
		var filled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var item in await WordsAsync(services, logger, slot, lower: false))
		{
			entries.AddRange(await SlotEntriesAsync(services, logger, item));
			if (DbRefAttribute.TryParse(item, out var filler) && filler is { } entry) filled.Add(string.Join("`", entry.Attribute));
		}

		if (await services.GetRequiredService<IAttributeService>().GetAttributePatternAsync(logger, logger, prefix + "*", false,
				IAttributeService.AttributePatternMode.Wildcard) is SharpAttribute[] own)
			entries.AddRange(own.Where(attribute => attribute.LongName is { } name && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
				&& name.IndexOf('`', prefix.Length) < 0 && !filled.Contains(name)));
		return entries;
	}

	/// <summary>
	/// One word of a slot list, <c>&lt;objid&gt;/&lt;attribute&gt;</c>: the attribute, or the leaves under it when it has
	/// any. Nothing when the object or the attribute is gone.
	/// </summary>
	private static async ValueTask<SharpAttribute[]> SlotEntriesAsync(IServiceProvider services, AnySharpObject reader, string item)
	{
		if (!DbRefAttribute.TryParse(item, out var parsed) || parsed is not { } reference) return [];
		if (await services.GetRequiredService<IMediator>().Send(new GetObjectNodeQuery(reference.DbRef)) is not AnySharpObject holder)
			return [];

		var attributes = services.GetRequiredService<IAttributeService>();
		var name = string.Join("`", reference.Attribute);
		if (await attributes.GetAttributePatternAsync(reader, holder, name + "`*", false, IAttributeService.AttributePatternMode.Wildcard)
			is SharpAttribute[] { Length: > 0 } leaves)
			return leaves;
		return await attributes.GetAttributeAsync(reader, holder, name, IAttributeService.AttributeMode.Read, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
			? [chain[^1]]
			: [];
	}

	/// <summary>
	/// The types <paramref name="reader"/> leaves out in <paramref name="context"/> (<see cref="PoseTypes.Reading"/> or
	/// <see cref="PoseTypes.Playing"/>), as the scene package's <c>FUN`HIDDEN</c> works it out: the ones in their
	/// <c>SCENE`HIDE`&lt;CONTEXT&gt;</c>, and the ones the catalogue starts hidden there that are not in their
	/// <c>SCENE`SHOW`&lt;CONTEXT&gt;</c>. A reader with no character gets the catalogue's.
	/// </summary>
	public static async ValueTask<IReadOnlyList<string>> HiddenForAsync(IServiceProvider services, PoseTypeCatalogue catalogue,
		DBRef? reader, string context)
	{
		var mediator = services.GetRequiredService<IMediator>();
		var character = reader is { } who && await mediator.Send(new GetObjectNodeQuery(who)) is AnySharpObject found ? found : null;
		var suffix = context.ToUpperInvariant();
		var hide = character is null ? [] : await WordsAsync(services, character, $"SCENE`HIDE`{suffix}");
		var show = character is null ? [] : await WordsAsync(services, character, $"SCENE`SHOW`{suffix}");
		// A hidden key whose type was removed is left out, as FUN`HIDDEN leaves it out of recall: those poses draw
		// as in character, and no Show menu lists the type to reveal them.
		var listed = catalogue.Types.Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return [.. hide.Where(listed.Contains).Union(catalogue.Types.Where(t => t.HiddenIn(context) && !show.Contains(t.Key)).Select(t => t.Key)).Distinct()];
	}

	private static async ValueTask<string[]> WordsAsync(IServiceProvider services, AnySharpObject character, string attribute,
		bool lower = true) =>
		await TextAsync(services, character, attribute) is { } text
			? (lower ? text.ToLowerInvariant() : text).Split(' ', StringSplitOptions.RemoveEmptyEntries)
			: [];

	/// <summary>An attribute's own text on <paramref name="holder"/>, or null when it has none.</summary>
	private static async ValueTask<string?> TextAsync(IServiceProvider services, AnySharpObject holder, string attribute) =>
		await services.GetRequiredService<IAttributeService>()
				.GetAttributeAsync(holder, holder, attribute, IAttributeService.AttributeMode.Read, parent: false)
			is SharpAttribute[] { Length: > 0 } chain
			? chain[^1].Value.ToPlainText()
			: null;
}
