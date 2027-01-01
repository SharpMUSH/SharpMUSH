using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Maps;

/// <summary>The signs that softcode packages put on the rooms of a map, for the player reading it (the slot <c>engine/map-mark</c>).</summary>
public sealed class MapMarkService(IPackageRegistryService registry, IMediator mediator, MapSoftcode softcode, ILogger<MapMarkService> logger)
{
	/// <summary>The slot a softcode package's attribute fills to put signs on rooms.</summary>
	public static readonly string MarkSlot = PackageSlotNames.Full(PackageSlotNames.Engine, "map-mark");

	/// <summary>The most signs one package puts on a map; any more are left out.</summary>
	public const int MaxMarks = 500;

	/// <summary>The most signs packages put on one room; any more are left out.</summary>
	public const int MaxPerRoom = 4;

	private const int MaxIcon = 40;
	private const int MaxLink = 200;

	private static readonly JsonDocumentOptions Json = new() { MaxDepth = 4, AllowDuplicateProperties = false };

	private readonly PackageSlotFillers _fillers = new(registry, mediator, MarkSlot);

	/// <summary>
	/// What packages mark rooms with on map <paramref name="number"/> for <paramref name="viewer"/>, by room. Nothing says that the rooms are on
	/// the map, or that the viewer may see them.
	/// </summary>
	public async Task<IReadOnlyDictionary<int, IReadOnlyList<MapMarkDto>>> ReadAsync(AnySharpObject viewer, int number, CancellationToken ct)
	{
		var marks = new List<(int Room, MapMarkDto Mark)>();
		foreach (var (package, holder, attribute) in await _fillers.ListAsync(ct))
		{
			if (await softcode.EvaluateAsync(holder, viewer, attribute, $"#{number}") is not string { Length: > 0 } given) continue;
			switch (Read(given, package))
			{
				case IReadOnlyList<(int, MapMarkDto)> read: marks.AddRange(read); break;
				case Error<string> error: logger.LogDebug("{Package} marks no room of map #{Map}: {Problem}", package, number, error.Value); break;
			}
		}

		return marks.GroupBy(entry => entry.Room, entry => entry.Mark).ToDictionary(room => room.Key, room => (IReadOnlyList<MapMarkDto>)[.. room.Take(MaxPerRoom)]);
	}

	/// <summary>The signs in <paramref name="text"/>, a JSON object or a list of them. One without a room and a label is left out.</summary>
	public static Result<IReadOnlyList<(int Room, MapMarkDto Mark)>> Read(string text, string package)
	{
		JsonNode? node;
		try
		{
			node = JsonNode.Parse(text, documentOptions: Json);
		}
		catch (JsonException)
		{
			return new Error<string>("The signs are not JSON.");
		}

		IEnumerable<JsonNode?> given = node switch
		{
			JsonArray list => list,
			_ => [node],
		};
		return new Result<IReadOnlyList<(int Room, MapMarkDto Mark)>>([.. given.OfType<JsonObject>().Select(mark => One(mark, package)).OfType<(int, MapMarkDto)>().Take(MaxMarks)]);
	}

	private static (int Room, MapMarkDto Mark)? One(JsonObject given, string package)
	{
		if (Text(given, "room", MaxLink) is not ['#', .. var id] || !int.TryParse(id.Split(':')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var room)
			|| Text(given, "label", int.MaxValue) is not { } label) return null;
		return (room, new(label.Length > MapMarkDto.MaxLabel ? label[..MapMarkDto.MaxLabel] : label)
		{
			Icon = Text(given, "icon", MaxIcon),
			Tone = Text(given, "tone", MaxIcon),
			Link = Text(given, "link", MaxLink) is { } link && IsPath(link) ? link : null,
			Package = package,
		});
	}

	/// <summary>Whether <paramref name="link"/> stays in the portal: a path, never another site.</summary>
	private static bool IsPath(string link) => link is ['/'] || link is ['/', not ('/' or '\\'), ..] && !link.Any(letter => char.IsControl(letter) || letter == '\\');

	private static string? Text(JsonObject given, string name, int most) =>
		given[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Trim() is { Length: > 0 } trimmed && trimmed.Length <= most ? trimmed : null;
}
