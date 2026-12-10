using System.Text.Json;
using System.Text.RegularExpressions;
using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Plugins.Scene.Models;

/// <summary>
/// A button a package puts on every pose of a scene's story in the portal, such as the highlights package's
/// favourite star: an <c>ACTION`&lt;KEY&gt;</c> attribute of JSON filling the scene package's <c>scene/pose-actions</c>
/// slot. The package keeps its own state and answers two routes of its own on the HTTP handler: <see cref="State"/>
/// says, for one scene, whether the viewer may use the action and which poses have it on, and <see cref="Toggle"/>
/// turns it on or off for one pose.
/// </summary>
/// <param name="Key">The action's key, lower case: the last part of its attribute's name.</param>
/// <param name="Label">What the button says when the action is off, for screen readers and as its tooltip.</param>
/// <param name="OnLabel">What it says when the action is on.</param>
/// <param name="Icon">A Material icon name (<c>star</c>) for the button when the action is on, drawn filled.</param>
/// <param name="OffIcon">The icon when the action is off (<c>star_border</c>); empty to draw <see cref="Icon"/> outlined.</param>
/// <param name="State">The package's route that answers a scene's state, relative to the site, under <c>http/</c>.</param>
/// <param name="Toggle">The package's route that turns the action on or off for a pose, under <c>http/</c>.</param>
public sealed record PoseAction(string Key, string Label, string OnLabel, string Icon, string OffIcon, string State, string Toggle);

/// <summary>An <c>ACTION`</c> attribute the catalogue left out, and why.</summary>
public sealed record PoseActionProblem(string Key, string Reason);

/// <summary>Every pose action that reads, in the slot's order, and the ones that do not.</summary>
public sealed record PoseActionCatalogue(IReadOnlyList<PoseAction> Actions, IReadOnlyList<PoseActionProblem> Problems)
{
	/// <summary>No pose actions and no problems.</summary>
	public static readonly PoseActionCatalogue Empty = new([], []);
}

/// <summary>Reading a pose action's JSON.</summary>
public static partial class PoseActions
{
	/// <summary>The fields an action's JSON may have.</summary>
	public const string Fields = "label, on_label, icon, off_icon, state, toggle";

	[GeneratedRegex("^[a-z][a-z0-9_-]{0,31}$")]
	private static partial Regex KeyPattern();

	[GeneratedRegex("^[a-z][a-z0-9_-]{0,63}$")]
	private static partial Regex IconPattern();

	/// <summary>A route on the game's own HTTP handler: <c>http/</c>, then path characters only.</summary>
	[GeneratedRegex("^http/[A-Za-z0-9_./-]{1,200}$")]
	private static partial Regex RoutePattern();

	/// <summary>Whether <paramref name="route"/> is a path on the game's HTTP handler that can't climb out of it.</summary>
	public static bool IsRoute(string route) => RoutePattern().IsMatch(route) && !route.Split('/').Any(part => part is "" or "." or "..");

	/// <summary>The action <paramref name="json"/> defines for <paramref name="key"/>, or why it does not read.</summary>
	public static Result<PoseAction> Read(string key, string json)
	{
		var normal = (key ?? "").Trim().ToLowerInvariant();
		if (!KeyPattern().IsMatch(normal))
			return new Error<string>("A pose action's key is 1 to 32 letters, digits, - and _, starting with a letter.");

		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(json);
		}
		catch (JsonException exception)
		{
			return new Error<string>($"not JSON: {exception.Message}");
		}

		using (document)
		{
			if (document.RootElement.ValueKind != JsonValueKind.Object) return new Error<string>("not a JSON object");

			string? label = null, onLabel = null, icon = null, offIcon = null, state = null, toggle = null;
			foreach (var property in document.RootElement.EnumerateObject())
			{
				if (property.Value.ValueKind != JsonValueKind.String)
					return new Error<string>($"{property.Name} must be text");
				var text = property.Value.GetString()!.Trim();
				switch (property.Name)
				{
					case "label": label = text; break;
					case "on_label": onLabel = text; break;
					case "icon": icon = text; break;
					case "off_icon": offIcon = text; break;
					case "state": state = text; break;
					case "toggle": toggle = text; break;
					default: return new Error<string>($"'{property.Name}' is not a field; the fields are {Fields}");
				}
			}

			return (label, icon, state, toggle) switch
			{
				({ Length: 0 } or null, _, _, _) => new Error<string>("label is required"),
				(_, { } given, _, _) when !IconPattern().IsMatch(given) => new Error<string>("icon must be a Material icon name, such as star"),
				_ when offIcon is { } off && !IconPattern().IsMatch(off) => new Error<string>("off_icon must be a Material icon name, such as star_border"),
				(_, _, null, _) or (_, _, _, null) => new Error<string>("state and toggle are required"),
				(_, _, { } from, { } to) when !IsRoute(from) || !IsRoute(to)
					=> new Error<string>("state and toggle must be routes on the game's HTTP handler, such as http/highlights/scene"),
				_ => new PoseAction(normal, label!, onLabel is { Length: > 0 } on ? on : label!, icon ?? "", offIcon ?? "", state!, toggle!),
			};
		}
	}
}
