using System.Globalization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.World.Storage;

namespace SharpMUSH.Plugins.World.Common;

/// <summary>A place on a stored map: its column, row and level.</summary>
public readonly record struct WorldPosition(int X, int Y, int Z)
{
	public override string ToString() => FormattableString.Invariant($"{X},{Y},{Z}");

	/// <summary><c>x,y</c> or <c>x,y,z</c>, each a whole number within reach; null otherwise.</summary>
	public static WorldPosition? Parse(string text)
	{
		var parts = text.Split(',', StringSplitOptions.TrimEntries);
		if (parts.Length is < 2 or > 3) return null;
		var numbers = new int[3];
		for (var i = 0; i < parts.Length; i++)
		{
			if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numbers[i])) return null;
		}
		return WorldGrid.InReach(numbers[0], numbers[1], numbers[2]) ? new WorldPosition(numbers[0], numbers[1], numbers[2]) : null;
	}

	/// <summary>The place one step to <paramref name="side"/>.</summary>
	public WorldPosition Toward(WorldSide side)
	{
		var (dx, dy, dz) = WorldGrid.Step(side);
		return new WorldPosition(X + dx, Y + dy, Z + dz);
	}
}

/// <summary>The places from one corner to another on one level; a place on its own is both.</summary>
public readonly record struct WorldBox(WorldPosition From, WorldPosition To)
{
	public static implicit operator WorldBox(WorldPosition place) => new(place, place);

	/// <summary>How many places it covers.</summary>
	public long Count => (Math.Abs((long)To.X - From.X) + 1) * (Math.Abs((long)To.Y - From.Y) + 1);

	/// <summary>Its places, from the lower left.</summary>
	public IEnumerable<WorldPosition> Places
	{
		get
		{
			var (right, top) = (Math.Max(From.X, To.X), Math.Max(From.Y, To.Y));
			for (var y = Math.Min(From.Y, To.Y); y <= top; y++)
			{
				for (var x = Math.Min(From.X, To.X); x <= right; x++) yield return new WorldPosition(x, y, From.Z);
			}
		}
	}
}

/// <summary>Finds the map an argument names, as the executor sees it.</summary>
public static class WorldMaps
{
	/// <summary>The object <paramref name="name"/> names, telling the executor when nothing does.</summary>
	public static async ValueTask<AnySharpObject?> LocateAsync(IMUSHCodeParser parser, AnySharpObject executor, string name)
	{
		var locate = parser.ServiceProvider.GetRequiredService<ILocateService>();
		return await locate.LocateAndNotifyIfInvalid(parser, executor, executor, name, LocateFlags.All) is AnySharpObject found
			? found
			: null;
	}

	public static ValueTask<AnySharpObject> ExecutorAsync(IMUSHCodeParser parser) =>
		parser.CurrentState.KnownExecutorObject(parser.ServiceProvider.GetRequiredService<IMediator>());
}
