using System.Globalization;

namespace SharpMUSH.Configuration;

/// <summary>One reality level, from a <c>reality_level</c> line of RhostMUSH's <c>netrhost.conf</c> or TinyMUX's <c>netmux.conf</c>.</summary>
/// <param name="Name">The level's name.</param>
/// <param name="Value">Its bit mask: an object is on the level when its own mask has every one of these bits.</param>
/// <param name="DescriptionAttribute">The attribute that describes an object to viewers on the level.</param>
public sealed record RealityLevelDirective(string Name, uint Value, string DescriptionAttribute);

/// <summary>
/// The reality levels of a RhostMUSH or TinyMUX game and the masks an object without levels of its own has, by type,
/// from its configuration file. The database holds only each object's masks; this is what names their bits.
/// </summary>
/// <param name="Levels">The levels, in the order the file defines them.</param>
/// <param name="Defaults">
/// The masks the file gave an object of each type that has no levels of its own, keyed <c>room_rx</c>,
/// <c>player_tx</c> and so on. A type the file leaves out has RhostMUSH's default (<see cref="Default"/>).
/// </param>
public sealed record RealityDirectives(IReadOnlyList<RealityLevelDirective> Levels, IReadOnlyDictionary<string, uint> Defaults)
{
	public static readonly RealityDirectives None = new([], new Dictionary<string, uint>());

	/// <summary>
	/// The mask an object of <paramref name="type"/> (<c>room</c>, <c>player</c>, <c>exit</c>, <c>thing</c>) with
	/// no levels of its own receives (<c>rx</c>) or transmits (<c>tx</c>): the file's, or else the default both servers
	/// share, which is the first bit, and every bit for what a room transmits.
	/// </summary>
	public uint Default(string type, string direction)
		=> Defaults.TryGetValue($"{type}_{direction}", out var mask)
			? mask
			: type == "room" && direction == "tx" ? uint.MaxValue : 1;

	/// <summary>The directives a configuration file gives realities in: <c>reality_level</c> and <c>def_&lt;type&gt;_&lt;rx|tx&gt;</c>.</summary>
	public static bool IsDirective(string name)
		=> name.Equals("reality_level", StringComparison.OrdinalIgnoreCase) || DefaultKey(name) is not null;

	/// <summary>
	/// Reads the reality directives among <paramref name="lines"/>, each a directive name and its value. A level
	/// line with no usable mask takes the first bit, as in RhostMUSH. A repeated level name keeps the first.
	/// </summary>
	public static RealityDirectives Read(IEnumerable<(string Name, string Value)> lines)
	{
		var levels = new List<RealityLevelDirective>();
		var defaults = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
		foreach (var (name, value) in lines)
		{
			var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (name.Equals("reality_level", StringComparison.OrdinalIgnoreCase))
			{
				if (words.Length < 2 || levels.Any(level => level.Name.Equals(words[0], StringComparison.OrdinalIgnoreCase)))
				{
					continue;
				}

				levels.Add(new RealityLevelDirective(words[0], Mask(words[1]) is { } mask and not 0 ? mask : 1,
					words.Length > 2 ? words[2].ToUpperInvariant() : "DESC"));
			}
			else if (DefaultKey(name) is { } key && words.Length > 0 && Mask(words[0]) is { } mask)
			{
				defaults[key] = mask;
			}
		}

		return levels.Count == 0 && defaults.Count == 0 ? None : new RealityDirectives(levels, defaults);
	}

	private static string? DefaultKey(string name)
	{
		var parts = name.ToLowerInvariant().Split('_');
		return parts is ["def", "room" or "player" or "exit" or "thing", "rx" or "tx"] ? $"{parts[1]}_{parts[2]}" : null;
	}

	/// <summary>A mask written in decimal or as <c>0x</c> hexadecimal, as RhostMUSH takes both.</summary>
	internal static uint? Mask(string text)
		=> text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
			? uint.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : null
			: uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number
			: long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var signed) ? unchecked((uint)signed) : null;
}

/// <summary>
/// One RhostMUSH totem a <c>netrhost.conf</c> defines with <c>totem_add &lt;name&gt; &lt;slot&gt; &lt;value&gt;</c>: a
/// flag held as a bit of one of an object's ten totem words.
/// </summary>
/// <param name="Name">The totem's name.</param>
/// <param name="Slot">Which of the object's totem words holds it, 0-9.</param>
/// <param name="Value">Its bit in that word.</param>
public sealed record TotemDirective(string Name, int Slot, uint Value)
{
	/// <summary>Reads the <c>totem_add</c> lines among <paramref name="lines"/>, each a directive name and its value.</summary>
	public static IReadOnlyList<TotemDirective> Read(IEnumerable<(string Name, string Value)> lines)
		=> [.. lines
			.Where(line => line.Name.Equals("totem_add", StringComparison.OrdinalIgnoreCase))
			.Select(line => line.Value.Split([' ', '\t', '=', ','], StringSplitOptions.RemoveEmptyEntries))
			.Where(words => words.Length >= 3 && int.TryParse(words[1], CultureInfo.InvariantCulture, out var slot) && slot is >= 0 and < 10
				&& RealityDirectives.Mask(words[2]) is not (null or 0))
			.Select(words => new TotemDirective(words[0], int.Parse(words[1], CultureInfo.InvariantCulture), RealityDirectives.Mask(words[2]) ?? 0))];
}

/// <summary>One entry of an <c>atrperms</c> line: who may set and see attributes whose names start with a prefix.</summary>
/// <param name="Prefix">The start of the attribute names it covers, in upper case.</param>
/// <param name="Set">Who may set them, by RhostMUSH's level number: 0 and 1 are players, 2 to 7 are staff, 8 asks softcode.</param>
/// <param name="See">Who may see them, by the same numbers.</param>
public sealed record AttributePrefixDirective(string Prefix, int Set, int See)
{
	/// <summary>The lowest level number that leaves players out.</summary>
	private const int FirstStaffLevel = 2;

	/// <summary>The level only God holds.</summary>
	private const int GodLevel = 7;

	/// <summary>The level number that asks softcode instead of naming a level.</summary>
	private const int SoftcodeLevel = 8;

	/// <summary>Whether a player without a staff level may not set the attributes.</summary>
	public bool StaffSet => Set >= FirstStaffLevel;

	/// <summary>Whether a player without a staff level may not see the attributes.</summary>
	public bool StaffSee => See >= FirstStaffLevel;

	/// <summary>Whether only God may see the attributes.</summary>
	public bool GodSee => See == GodLevel;

	/// <summary>Whether softcode decided who may set or see the attributes.</summary>
	public bool AsksSoftcode => Set == SoftcodeLevel || See == SoftcodeLevel;
}

/// <summary>
/// The attributes a RhostMUSH game keeps from its players by the start of their names: <c>atrperms</c> lines, and the
/// rule that only wizards set and see a name starting with <c>_</c>, unless <c>hackattr_nowiz</c> and
/// <c>hackattr_see</c> turn it off.
/// </summary>
/// <param name="Prefixes">The entries that hold for the whole game, in the order RhostMUSH tries them: the first match decides.</param>
/// <param name="Scoped">Entries limited to one owner, object or player, as the file writes them.</param>
/// <param name="UnderscoreSet">Whether only wizards set a name starting with <c>_</c>.</param>
/// <param name="UnderscoreSee">Whether only wizards see one.</param>
public sealed record AttributePermissionDirectives(IReadOnlyList<AttributePrefixDirective> Prefixes, IReadOnlyList<string> Scoped,
	bool UnderscoreSet, bool UnderscoreSee)
{
	/// <summary>What RhostMUSH does when its file says nothing.</summary>
	public static readonly AttributePermissionDirectives Default = new([], [], true, true);

	/// <summary>The directives this record reads.</summary>
	public static bool IsDirective(string name)
		=> name.ToLowerInvariant() is "atrperms" or "hackattr_nowiz" or "hackattr_see";

	/// <summary>
	/// Reads the directives among <paramref name="lines"/>, each a directive name and its value. An <c>atrperms</c> value
	/// holds entries written <c>prefix:set:see</c>, separated by spaces. A prefix named again takes the new levels in its
	/// old place, <c>!prefix</c> takes it out, and a level that is not 0 to 8 is 1.
	/// </summary>
	public static AttributePermissionDirectives Read(IEnumerable<(string Name, string Value)> lines)
	{
		var prefixes = new List<AttributePrefixDirective>();
		var scoped = new List<string>();
		bool underscoreSet = true, underscoreSee = true;
		foreach (var (name, value) in lines)
		{
			switch (name.ToLowerInvariant())
			{
				case "hackattr_nowiz":
					underscoreSet = !IsOn(value);
					break;
				case "hackattr_see":
					underscoreSee = !IsOn(value);
					break;
				case "atrperms":
					foreach (var entry in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
						ReadEntry(entry.ToUpperInvariant(), prefixes, scoped);
					break;
			}
		}

		return new AttributePermissionDirectives(prefixes, scoped, underscoreSet, underscoreSee);
	}

	/// <summary>
	/// The first entry covering <paramref name="attribute"/>, joined with the rule for names starting with <c>_</c>.
	/// Null when players may set and see it.
	/// </summary>
	public AttributePrefixDirective? For(string attribute)
	{
		var entry = Prefixes.FirstOrDefault(prefix => attribute.StartsWith(prefix.Prefix, StringComparison.OrdinalIgnoreCase));
		if (attribute.StartsWith('_') && (UnderscoreSet || UnderscoreSee))
		{
			entry = new AttributePrefixDirective(entry?.Prefix ?? "_",
				Math.Max(entry?.Set ?? 0, UnderscoreSet ? WizardLevel : 0),
				Math.Max(entry?.See ?? 0, UnderscoreSee ? WizardLevel : 0));
		}

		return entry is { StaffSet: false, StaffSee: false } ? null : entry;
	}

	private const int WizardLevel = 5;

	private static void ReadEntry(string entry, List<AttributePrefixDirective> prefixes, List<string> scoped)
	{
		var fields = entry.Split(':', StringSplitOptions.RemoveEmptyEntries);
		if (fields.Length == 0)
		{
			return;
		}

		if (fields[0] is ['!', .. var removed])
		{
			prefixes.RemoveAll(prefix => prefix.Prefix == removed);
			scoped.RemoveAll(other => other.Split(':')[0] == removed);
			return;
		}

		if (fields.Skip(3).Any(field => Number(field) != -1))
		{
			scoped.Add(entry);
			return;
		}

		var directive = new AttributePrefixDirective(fields[0], Level(fields, 1), Level(fields, 2));
		var earlier = prefixes.FindIndex(prefix => prefix.Prefix == directive.Prefix);
		if (earlier < 0)
		{
			prefixes.Add(directive);
		}
		else
		{
			prefixes[earlier] = directive;
		}
	}

	private static int Level(string[] fields, int index)
		=> fields.Length <= index ? 0 : Number(fields[index]) is >= 0 and <= 8 and var level ? level : 1;

	private static int Number(string field)
		=> int.TryParse(field, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : 0;

	private static bool IsOn(string value) => value.Trim().ToLowerInvariant() is "1" or "yes" or "y" or "true" or "on";
}

/// <summary>One <c>hook_cmd</c> line: a command and the hooks TinyMUX or RhostMUSH turns on for it at startup.</summary>
/// <param name="Command">The command, as the file names it.</param>
/// <param name="Hooks">The hook types, lower-cased: <c>before</c>, <c>after</c>, <c>ignore</c>, <c>permit</c>, <c>igswitch</c>, <c>fail</c>.</param>
public sealed record HookCommandDirective(string Command, IReadOnlyList<string> Hooks);

/// <summary>
/// The command hooks of a TinyMUX or RhostMUSH game. Neither server keeps hooks in its database: <c>hook_cmd</c> lines
/// turn them on at startup, each running the attribute named for it (<c>B_&lt;command&gt;</c> for a before hook) on
/// the <c>hook_obj</c> object. <c>global_error_obj</c> names the object whose <c>VA</c> is shown in place of
/// <c>Huh?</c>.
/// </summary>
public sealed record HookDirectives(int? HookObject, IReadOnlyList<HookCommandDirective> Commands, int? GlobalErrorObject)
{
	public static readonly HookDirectives None = new(null, [], null);

	/// <summary>Whether the file named any hook at all.</summary>
	public bool Any => HookObject is not null || Commands.Count > 0 || GlobalErrorObject is not null;

	/// <summary>The directives this record reads.</summary>
	public static bool IsDirective(string name)
		=> name.Equals("hook_cmd", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("hook_obj", StringComparison.OrdinalIgnoreCase)
			|| name.Equals("global_error_obj", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Reads the hook directives among <paramref name="lines"/>, each a directive name and its value. The last
	/// <c>hook_obj</c> and <c>global_error_obj</c> win, as any repeated directive does; a <c>hook_cmd</c> naming a command
	/// again adds its hooks to the earlier line's, and a hook written <c>!before</c> takes that hook off. An object
	/// that is not a dbref (<c>#12</c> or <c>12</c>), or is negative, names none.
	/// </summary>
	public static HookDirectives Read(IEnumerable<(string Name, string Value)> lines)
	{
		int? hookObject = null, errorObject = null;
		var commands = new List<HookCommandDirective>();
		foreach (var (name, value) in lines)
		{
			if (name.Equals("hook_obj", StringComparison.OrdinalIgnoreCase))
			{
				hookObject = Dbref(value);
			}
			else if (name.Equals("global_error_obj", StringComparison.OrdinalIgnoreCase))
			{
				errorObject = Dbref(value);
			}
			else if (name.Equals("hook_cmd", StringComparison.OrdinalIgnoreCase))
			{
				var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				if (words.Length < 2)
				{
					continue;
				}

				var earlier = commands.FindIndex(command => command.Command.Equals(words[0], StringComparison.OrdinalIgnoreCase));
				var hooks = earlier < 0 ? [] : commands[earlier].Hooks.ToList();
				foreach (var word in words.Skip(1).Select(word => word.ToLowerInvariant()))
				{
					// TinyMUX's cf_hook: "!before" takes a hook off that an earlier line put on.
					if (word is ['!', _, ..])
					{
						hooks.Remove(word[1..]);
					}
					else if (!hooks.Contains(word))
					{
						hooks.Add(word);
					}
				}

				if (earlier < 0)
				{
					commands.Add(new HookCommandDirective(words[0], hooks));
				}
				else
				{
					commands[earlier] = commands[earlier] with { Hooks = hooks };
				}
			}
		}

		return new HookDirectives(hookObject, [.. commands.Where(command => command.Hooks.Count > 0)], errorObject);
	}

	private static int? Dbref(string value)
	{
		var text = value.Trim().TrimStart('#');
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var dbref) ? dbref : null;
	}
}
