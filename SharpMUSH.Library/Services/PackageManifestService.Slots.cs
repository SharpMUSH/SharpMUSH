using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>Reads the <c>slots:</c> and <c>contributes:</c> blocks (format 1.28).</summary>
public partial class PackageManifestService
{
	/// <summary>The first format with <c>slots:</c> and <c>contributes:</c>; below it both blocks are ignored.</summary>
	public static PackageFormatVersion SlotsFormat { get; } = new(1, 28);

	private const int MaxSlotNameLength = 64;

	private static readonly IReadOnlySet<string> KnownSlotKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"name", "kind", "accepts", "since", "object", "attribute", "interface", "description", "limit"
	};

	private static readonly IReadOnlySet<string> KnownContributionKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"slot", "object", "attribute", "type", "after", "before"
	};

	/// <summary>A C# type's full name: identifiers joined by dots, with <c>+</c> before a nested type.</summary>
	[GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*([.+][A-Za-z_][A-Za-z0-9_]*)*$")]
	private static partial Regex TypeNameRegex();

	/// <summary>A slot's name within its host: lower-case words joined by dots, such as <c>card</c> or <c>scene.pose</c>.</summary>
	[GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z][a-z0-9-]*)*$")]
	private static partial Regex SlotNameRegex();

	/// <summary>
	/// The slots a package declares: each with its <c>name</c>, <c>kind</c>, the version it arrived in (<c>since</c>), a
	/// <c>description</c>, and for a list slot an optional <c>limit</c>. A softcode package's slot accepts attributes and
	/// names the <c>object</c> and <c>attribute</c> the package manager writes its contributions into; a plugin's accepts
	/// types and names the <c>interface</c> they implement.
	/// </summary>
	private static IReadOnlyList<PackageSlotSpec> ReadSlots(Dictionary<string, object?> doc, PackageKind kind,
		PackageFormatVersion format, PackageVersion? version, IReadOnlyList<PackageObjectSpec> objects,
		List<PackageManifestIssue> issues)
	{
		if (BlockEntries(doc, "slots", kind is PackageKind.Softcode or PackageKind.Plugin,
			"Only a softcode package or a plugin declares slots.",
			"'slots' must be a list of slots, each with a name, kind, since and description.",
			format, issues) is not { } entries)
		{
			return [];
		}

		var objectsByRef = objects.ToDictionary(o => o.Ref, StringComparer.Ordinal);
		var slots = new List<PackageSlotSpec>();
		for (var index = 0; index < entries.Count; index++)
		{
			var path = $"slots[{index}]";
			if (entries[index] is not Dictionary<object, object> map)
			{
				issues.Add(PackageManifestIssue.Error(path, "A slot must be a mapping with a name, kind, since and description."));
				continue;
			}

			if (ReadSlot(Normalize(map), path, kind, version, objectsByRef, issues) is not PackageSlotSpec slot)
			{
				continue;
			}

			if (slots.Any(s => s.Name == slot.Name))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.name", $"The slot '{slot.Name}' is declared twice."));
				continue;
			}

			if (slot.Attribute is not null
				&& slots.FirstOrDefault(s => s.Ref == slot.Ref && s.Attribute == slot.Attribute) is { } sharing)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.attribute",
					$"The slot '{sharing.Name}' already keeps its contributions in {slot.Attribute} on '{slot.Ref}'."));
				continue;
			}

			slots.Add(slot);
		}

		return slots;
	}

	private static Found<PackageSlotSpec> ReadSlot(Dictionary<string, object?> entry, string path, PackageKind kind,
		PackageVersion? version, Dictionary<string, PackageObjectSpec> objectsByRef, List<PackageManifestIssue> issues)
	{
		WarnUnknownKeys(entry, KnownSlotKeys, path, issues);
		var ok = true;

		var name = (entry.GetValueOrDefault("name") as string)?.Trim();
		if (string.IsNullOrEmpty(name) || name.Length > MaxSlotNameLength || !SlotNameRegex().IsMatch(name))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.name",
				"A slot needs a name of lower-case letters, digits and hyphens, words joined by dots, such as card or scene.pose."));
			ok = false;
		}

		PackageSlotKind? slotKind = (entry.GetValueOrDefault("kind") as string)?.Trim() switch
		{
			"exclusive" => PackageSlotKind.Exclusive,
			"list" => PackageSlotKind.List,
			"pipeline" => PackageSlotKind.Pipeline,
			"listener" => PackageSlotKind.Listener,
			"feed" => PackageSlotKind.Feed,
			_ => null
		};
		if (slotKind is null)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.kind", "A slot's kind is exclusive, list, pipeline, listener or feed."));
			ok = false;
		}

		var accepts = kind == PackageKind.Plugin ? PackageSlotForm.Type : PackageSlotForm.Attribute;
		var acceptsValue = entry.GetValueOrDefault("accepts");
		if (acceptsValue is not null
			&& (acceptsValue as string)?.Trim() != (accepts == PackageSlotForm.Type ? "type" : "attribute"))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.accepts", accepts == PackageSlotForm.Type
				? "A plugin's slot accepts type: C# classes that implement its interface."
				: "A softcode package's slot accepts attribute: attributes on the contributors' objects."));
			ok = false;
		}

		var since = ReadSince(entry, path, version, issues);
		ok &= since is not null;

		string? reference = null, attribute = null, contract = null;
		if (accepts == PackageSlotForm.Attribute)
		{
			(reference, attribute) = ReadSlotStore(entry, path, objectsByRef, issues, ref ok);
		}
		else
		{
			contract = ReadTypeName(entry, "interface", path,
				"A plugin's slot needs the full name of the interface a contribution implements, such as SharpMUSH.Plugins.Scene.ISceneServiceBehavior.",
				issues, ref ok);
			RefuseKeys(entry, path, ["object", "attribute"], "A plugin's slot names an interface, not an attribute; remove '{0}'.", issues, ref ok);
		}

		var description = (entry.GetValueOrDefault("description") as string)?.Trim();
		if (string.IsNullOrEmpty(description))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.description",
				"A slot needs a description of what a contribution receives and returns, such as \"%0 is the card, %1 the scene.\""));
			ok = false;
		}

		var limit = ReadLimit(entry, path, slotKind, issues, ref ok);

		if (!ok)
		{
			return new NotFound();
		}

		return new PackageSlotSpec(name!, slotKind!.Value, accepts, since!, description!, reference, attribute, contract, limit);
	}

	/// <summary>An attribute slot's <c>object</c> and <c>attribute</c>: where the package manager keeps the contributions.</summary>
	private static (string? Ref, string? Attribute) ReadSlotStore(Dictionary<string, object?> entry, string path,
		Dictionary<string, PackageObjectSpec> objectsByRef, List<PackageManifestIssue> issues, ref bool ok)
	{
		RefuseKeys(entry, path, ["interface"], "A softcode package's slot keeps its contributions in an attribute; remove '{0}'.", issues, ref ok);

		var reference = (entry.GetValueOrDefault("object") as string)?.Trim();
		var holder = reference is null ? null : objectsByRef.GetValueOrDefault(reference);
		if (holder is null)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.object",
				string.IsNullOrEmpty(reference)
					? "A slot needs the object that keeps its contributions: a ref under 'objects'."
					: $"'{reference}' does not match any object ref in this package."));
			ok = false;
		}

		var attribute = ReadHookAttribute(entry, path, "A slot needs the attribute that keeps its contributions, such as SLOT`CARD.", issues);
		if (attribute is null)
		{
			ok = false;
		}
		else if (PackageRefIndirection.IsReservedAttribute(attribute))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attribute",
				$"{attribute} is kept by the server for the package's refs; a slot keeps its contributions elsewhere, such as SLOT`CARD."));
			ok = false;
		}
		else if (attribute.Equals(LiveWire.AttributeName, StringComparison.OrdinalIgnoreCase))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attribute",
				$"{attribute} is the engine's; a slot keeps its contributions elsewhere, such as SLOT`CARD."));
			ok = false;
		}
		else if (holder is not null && holder.Attributes.Keys.Any(key => key.Equals(attribute, StringComparison.OrdinalIgnoreCase)))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attribute",
				$"The package manager writes {attribute} on '{reference}'; the object must not set it."));
			ok = false;
		}

		return (reference, attribute);
	}

	/// <summary>A slot's <c>since</c>: a version no later than the package's own.</summary>
	private static PackageVersion? ReadSince(Dictionary<string, object?> entry, string path, PackageVersion? version,
		List<PackageManifestIssue> issues)
	{
		var text = entry.GetValueOrDefault("since")?.ToString()?.Trim();
		if (string.IsNullOrEmpty(text) || !PackageVersion.TryParse(text, out var since))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.since",
				string.IsNullOrEmpty(text)
					? "A slot needs the package version that first had it, such as since: 1.30.0."
					: $"'{text}' is not a valid version."));
			return null;
		}

		if (version is not null && since.CompareTo(version) > 0)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.since",
				$"'since' is {since}, later than this package's version {version}."));
			return null;
		}

		return since;
	}

	private static int? ReadLimit(Dictionary<string, object?> entry, string path, PackageSlotKind? slotKind,
		List<PackageManifestIssue> issues, ref bool ok)
	{
		if (entry.GetValueOrDefault("limit") is not { } value)
		{
			return null;
		}

		if (slotKind is not PackageSlotKind.List)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.limit", "Only a list slot has a limit."));
			ok = false;
			return null;
		}

		if (!int.TryParse(value.ToString(), out var limit) || limit < 1)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.limit", "'limit' is a whole number, 1 or more."));
			ok = false;
			return null;
		}

		return limit;
	}

	/// <summary>
	/// What a package puts in slots: each entry names the <c>slot</c> by its full name and what fills it, a softcode
	/// package's <c>object</c> and <c>attribute</c> or a plugin's <c>type</c>, with optional <c>after</c> and
	/// <c>before</c> lists of the package ids it is ordered against.
	/// </summary>
	private static IReadOnlyList<PackageContributionSpec> ReadContributions(Dictionary<string, object?> doc, string? packageName,
		PackageKind kind, PackageFormatVersion format, IReadOnlyList<PackageObjectSpec> objects,
		IReadOnlyList<PackageSlotSpec> ownSlots, List<PackageManifestIssue> issues)
	{
		if (BlockEntries(doc, "contributes",
			kind is PackageKind.Softcode or PackageKind.Plugin,
			"Only a softcode package or a plugin contributes to slots.",
			"'contributes' must be a list of contributions, each naming a slot.", format, issues) is not { } entries)
		{
			return [];
		}

		var objectsByRef = objects.ToDictionary(o => o.Ref, StringComparer.Ordinal);
		var contributions = new List<PackageContributionSpec>();
		for (var index = 0; index < entries.Count; index++)
		{
			var path = $"contributes[{index}]";
			if (entries[index] is not Dictionary<object, object> map)
			{
				issues.Add(PackageManifestIssue.Error(path, "A contribution must be a mapping that names a slot."));
				continue;
			}

			if (ReadContribution(Normalize(map), path, packageName, kind, objectsByRef, ownSlots, issues)
				is not PackageContributionSpec contribution)
			{
				continue;
			}

			if (contributions.Any(c => c.Slot == contribution.Slot))
			{
				issues.Add(PackageManifestIssue.Error($"{path}.slot",
					$"The package contributes to '{contribution.Slot}' twice; a package has one contribution per slot."));
				continue;
			}

			contributions.Add(contribution);
		}

		return contributions;
	}

	private static Found<PackageContributionSpec> ReadContribution(Dictionary<string, object?> entry, string path,
		string? packageName, PackageKind kind, Dictionary<string, PackageObjectSpec> objectsByRef,
		IReadOnlyList<PackageSlotSpec> ownSlots, List<PackageManifestIssue> issues)
	{
		WarnUnknownKeys(entry, KnownContributionKeys, path, issues);

		if (ReadSlotReference(entry, path, packageName, ownSlots, issues) is not { } slot)
		{
			return new NotFound();
		}

		var ok = true;
		var after = ReadOrderingList(entry, "after", path, packageName, issues, ref ok);
		var before = ReadOrderingList(entry, "before", path, packageName, issues, ref ok);
		foreach (var both in after.Intersect(before))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.before", $"'{both}' is listed in both 'after' and 'before'."));
			ok = false;
		}

		var form = kind == PackageKind.Plugin ? PackageSlotForm.Type : PackageSlotForm.Attribute;
		if (form == PackageSlotForm.Attribute && slot.StartsWith(PackageSlotNames.Engine + ".", StringComparison.Ordinal))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.slot", "The engine's slots take a plugin's types."));
			return new NotFound();
		}

		if (form == PackageSlotForm.Type)
		{
			RefuseKeys(entry, path, ["object", "attribute"], "A plugin fills a slot with a type, not an attribute; remove '{0}'.", issues, ref ok);
			var typeName = ReadTypeName(entry, "type", path,
				"A plugin's contribution needs the full name of its class, such as SceneBehavior.UntitledSceneBehavior.", issues, ref ok);
			return ok ? new PackageContributionSpec(slot, form, after, before, TypeName: typeName) : new NotFound();
		}

		RefuseKeys(entry, path, ["type"], "A softcode package fills a slot with an attribute, not a type; remove '{0}'.", issues, ref ok);
		var (reference, attribute) = ReadContributionAttribute(entry, path, objectsByRef, issues, ref ok);
		return ok ? new PackageContributionSpec(slot, form, after, before, reference, attribute) : new NotFound();
	}

	private static (string? Ref, string? Attribute) ReadContributionAttribute(Dictionary<string, object?> entry, string path,
		Dictionary<string, PackageObjectSpec> objectsByRef, List<PackageManifestIssue> issues, ref bool ok)
	{
		var reference = (entry.GetValueOrDefault("object") as string)?.Trim();
		var holder = reference is null ? null : objectsByRef.GetValueOrDefault(reference);
		if (holder is null)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.object",
				string.IsNullOrEmpty(reference)
					? "A contribution needs the object its attribute is on: a ref under 'objects'."
					: $"'{reference}' does not match any object ref in this package."));
			ok = false;
		}

		var attribute = ReadHookAttribute(entry, path, "A contribution needs the attribute that runs in the slot, such as TRANSFORM`SAFETY.", issues);
		if (attribute is null)
		{
			ok = false;
		}
		else if (holder is { IsAttach: false }
			&& !holder.Attributes.Keys.Any(key => key.Equals(attribute, StringComparison.OrdinalIgnoreCase)))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attribute", $"The object '{reference}' sets no attribute {attribute}."));
			ok = false;
		}

		return (reference, attribute);
	}

	private static string? ReadTypeName(Dictionary<string, object?> entry, string key, string path, string message,
		List<PackageManifestIssue> issues, ref bool ok)
	{
		var text = (entry.GetValueOrDefault(key) as string)?.Trim();
		if (text is not null && TypeNameRegex().IsMatch(text))
		{
			return text;
		}

		issues.Add(PackageManifestIssue.Error($"{path}.{key}", message));
		ok = false;
		return null;
	}

	private static void RefuseKeys(Dictionary<string, object?> entry, string path, string[] keys, string message,
		List<PackageManifestIssue> issues, ref bool ok)
	{
		foreach (var key in keys.Where(entry.ContainsKey))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.{key}", string.Format(message, key)));
			ok = false;
		}
	}

	/// <summary>
	/// A contribution's <c>slot</c>: <c>&lt;package&gt;.&lt;name&gt;</c> or <c>engine.&lt;name&gt;</c>; a slot of the
	/// package's own must be one it declares.
	/// </summary>
	private static string? ReadSlotReference(Dictionary<string, object?> entry, string path, string? packageName,
		IReadOnlyList<PackageSlotSpec> ownSlots, List<PackageManifestIssue> issues)
	{
		var text = (entry.GetValueOrDefault("slot") as string)?.Trim();
		var dot = text?.IndexOf('.') ?? -1;
		if (text is null || dot <= 0 || dot == text.Length - 1)
		{
			issues.Add(PackageManifestIssue.Error($"{path}.slot",
				"A contribution names its slot in full: the package id, a dot and the slot, such as scene.card or engine.command."));
			return null;
		}

		var host = text[..dot];
		var rest = text[(dot + 1)..];
		if (!PackageSlugRegex().IsMatch(host) || host.Length > MaxPackageIdLength || !SlotNameRegex().IsMatch(rest))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.slot", $"'{text}' is not a slot name, such as scene.card."));
			return null;
		}

		if (host == packageName && ownSlots.All(s => s.Name != rest))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.slot", $"This package declares no slot '{rest}' under 'slots'."));
			return null;
		}

		return text;
	}

	/// <summary>An <c>after</c> or <c>before</c> list: package ids, never the package's own.</summary>
	private static IReadOnlyList<string> ReadOrderingList(Dictionary<string, object?> entry, string key, string path,
		string? packageName, List<PackageManifestIssue> issues, ref bool ok)
	{
		IReadOnlyList<object> items = entry.GetValueOrDefault(key) switch
		{
			null => [],
			List<object> list => list,
			{ } single => [single]
		};

		var ids = new List<string>();
		foreach (var item in items)
		{
			var id = (item as string)?.Trim();
			if (id is null || !PackageSlugRegex().IsMatch(id) || id.Length > MaxPackageIdLength)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.{key}", $"'{key}' is a list of package ids, such as [scene-availability]."));
				ok = false;
				continue;
			}

			if (id == packageName)
			{
				issues.Add(PackageManifestIssue.Error($"{path}.{key}", "A contribution cannot be ordered against its own package."));
				ok = false;
				continue;
			}

			if (!ids.Contains(id))
			{
				ids.Add(id);
			}
		}

		return ids;
	}

	/// <summary>
	/// The list under <paramref name="key"/>, or null when it is absent, the format is too old (a warning), the package
	/// kind may not have it, or it is not a list (errors).
	/// </summary>
	private static List<object>? BlockEntries(Dictionary<string, object?> doc, string key, bool kindAllowed,
		string kindMessage, string shapeMessage, PackageFormatVersion format, List<PackageManifestIssue> issues)
	{
		if (!doc.TryGetValue(key, out var node) || node is null)
		{
			return null;
		}

		if (format.Major == SlotsFormat.Major && format.Minor < SlotsFormat.Minor)
		{
			issues.Add(PackageManifestIssue.Warning(key,
				$"'{key}' needs format {SlotsFormat} or later and is ignored; set format: \"{SlotsFormat}\"."));
			return null;
		}

		if (!kindAllowed)
		{
			issues.Add(PackageManifestIssue.Error(key, kindMessage));
			return null;
		}

		if (node is not List<object> entries)
		{
			issues.Add(PackageManifestIssue.Error(key, shapeMessage));
			return null;
		}

		return entries;
	}

	/// <summary>An attribute name, upper case, with no leading or trailing backtick; null and an error when it is not one.</summary>
	private static string? ReadHookAttribute(Dictionary<string, object?> entry, string path, string message,
		List<PackageManifestIssue> issues)
	{
		var attribute = (entry.GetValueOrDefault("attribute") as string)?.Trim().ToUpperInvariant();
		if (string.IsNullOrEmpty(attribute) || !AttributeNameRegex().IsMatch(attribute)
			|| attribute.StartsWith('`') || attribute.EndsWith('`'))
		{
			issues.Add(PackageManifestIssue.Error($"{path}.attribute", message));
			return null;
		}

		return attribute;
	}

	private static void WarnUnknownKeys(Dictionary<string, object?> entry, IReadOnlySet<string> known, string path,
		List<PackageManifestIssue> issues)
	{
		foreach (var key in entry.Keys.Where(k => !known.Contains(k)))
		{
			issues.Add(PackageManifestIssue.Warning($"{path}.{key}", $"Unknown key '{key}' is ignored."));
		}
	}
}
