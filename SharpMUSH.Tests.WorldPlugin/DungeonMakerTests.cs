using System.Text;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.WorldPlugin;

/// <summary>Tests that a dungeon is the same for the same settings, keeps to its size, and has a way to every room.</summary>
public class DungeonMakerTests
{
	private static readonly (int Dx, int Dy)[] Steps = [(0, 1), (1, 0), (0, -1), (-1, 0)];

	private static MadeDungeon Make(DungeonRecipe recipe, int x = 0, int y = 0) => DungeonMaker.Make(recipe, new DungeonTypes(recipe, null), x, y);

	private static DungeonRecipe Read(string text, int seed) => DungeonRecipe.Read(text, seed) is DungeonRecipe recipe ? recipe : throw new InvalidOperationException($"'{text}' was refused.");

	private static HashSet<(int X, int Y)> Reached(MadeDungeon made, Func<DungeonSideKind, bool> opens)
	{
		var sides = made.Sides.ToDictionary(side => (side.X, side.Y, side.Side), side => side.Kind);
		var reached = new HashSet<(int X, int Y)> { made.Entrance };
		var next = new Queue<(int X, int Y)>([made.Entrance]);
		while (next.TryDequeue(out var at))
			foreach (var (dx, dy) in Steps)
			{
				var to = (X: at.X + dx, Y: at.Y + dy);
				var side = (Math.Min(at.X, to.X), Math.Min(at.Y, to.Y), dx == 0 ? "n" : "e");
				if (!made.Places.ContainsKey(to) || sides.TryGetValue(side, out var kind) && !opens(kind)) continue;
				if (reached.Add(to)) next.Enqueue(to);
			}

		return reached;
	}

	/// <summary>The dungeon as text, for the message of a test that fails.</summary>
	private static string Draw(MadeDungeon made, DungeonRecipe recipe)
	{
		var sides = made.Sides.ToDictionary(side => (side.X, side.Y, side.Side), side => side.Kind);
		var text = new StringBuilder($"{recipe.Write()}\n");
		for (var y = recipe.Height - 1; y >= -1; y--)
		{
			for (var x = -1; x < recipe.Width; x++)
				text.Append(' ').Append(sides.TryGetValue((x, y, "n"), out var north) ? north switch { DungeonSideKind.Wall => "--", DungeonSideKind.Door => "++", _ => "SS" } : "  ");
			text.Append('\n');
			for (var x = -1; x < recipe.Width; x++)
				text.Append(made.Places.TryGetValue((x, y), out var type) ? type[..2] : "  ")
					.Append(sides.TryGetValue((x, y, "e"), out var east) ? east switch { DungeonSideKind.Wall => '|', DungeonSideKind.Door => '+', _ => 'S' } : ' ');
			text.Append('\n');
		}

		return text.ToString();
	}

	[Test]
	[Arguments(DungeonKinds.Crypt)]
	[Arguments(DungeonKinds.Cave)]
	[Arguments(DungeonKinds.Mine)]
	public async Task EveryRoomCanBeReachedAndEveryEdgeHasAWall(string kind)
	{
		foreach (var (width, height, rooms) in ((int, int, int)[])[(10, 10, 1), (24, 15, 6), (32, 20, 9), (44, 27, 15), (80, 60, 40)])
		{
			for (var seed = 1; seed <= 25; seed++)
			{
				var recipe = new DungeonRecipe(seed) { Kind = kind, Width = width, Height = height, Rooms = rooms, Secrets = seed % 4, Ways = seed * 4 };
				var made = Make(recipe);
				if (seed == 7 && width == 32) Console.WriteLine(Draw(made, recipe));
				await Assert.That(Reached(made, side => side != DungeonSideKind.Wall).Count).IsEqualTo(made.Places.Count).Because(Draw(made, recipe));
				await Assert.That(made.Places.Keys.All(place => place.X >= 0 && place.Y >= 0 && place.X < width && place.Y < height)).IsTrue();
				await Assert.That(made.Rooms).IsBetween(1, rooms);
				await Assert.That(made.Count(DungeonSideKind.Secret)).IsLessThanOrEqualTo(recipe.Secrets);

				// Every side towards the rock is a wall, and there is no other thing to stand on a side of the rock.
				var walls = made.Sides.Where(side => side.Kind == DungeonSideKind.Wall).Select(side => (side.X, side.Y, side.Side)).ToHashSet();
				var open = from place in made.Places.Keys
									 from step in Steps
									 where !made.Places.ContainsKey((place.X + step.Dx, place.Y + step.Dy))
									 where !walls.Contains((Math.Min(place.X, place.X + step.Dx), Math.Min(place.Y, place.Y + step.Dy), step.Dx == 0 ? "n" : "e"))
									 select place;
				await Assert.That(open).IsEmpty().Because(Draw(made, recipe));
			}
		}
	}

	[Test]
	public async Task TheSameSettingsMakeTheSameDungeonWhereverItGoes()
	{
		var recipe = new DungeonRecipe(41) { Secrets = 2 };
		var (one, other) = (Make(recipe), Make(recipe, -100, 7));
		await Assert.That(other.Places.Select(place => (place.Key.X + 100, place.Key.Y - 7, place.Value))).IsEquivalentTo(one.Places.Select(place => (place.Key.X, place.Key.Y, place.Value)));
		await Assert.That(other.Sides.Select(side => side with { X = side.X + 100, Y = side.Y - 7 })).IsEquivalentTo(one.Sides);
		await Assert.That(Make(recipe with { Seed = 42 }).Places.Keys.Except(one.Places.Keys).Count()).IsGreaterThan(20);
	}

	[Test]
	public async Task SecretDoorsHideARoomAndLeaveMostRoomsInReach()
	{
		var hiding = 0;
		for (var seed = 1; seed <= 40; seed++)
		{
			var recipe = new DungeonRecipe(seed) { Secrets = 3 };
			var made = Make(recipe);
			var reached = Reached(made, side => side == DungeonSideKind.Door);
			if (reached.Count < made.Places.Count) hiding++;
			await Assert.That(reached.Count).IsGreaterThan(made.Places.Count / 2).Because(Draw(made, recipe));
		}

		await Assert.That(hiding).IsGreaterThan(30);
	}

	[Test]
	public async Task OnlyACryptIsFullOfDoorsAndACaveHasNone()
	{
		await Assert.That(Make(new(3) { Kind = DungeonKinds.Cave }).Count(DungeonSideKind.Door)).IsEqualTo(0);
		await Assert.That(Make(new(3)).Count(DungeonSideKind.Door)).IsGreaterThan(4);
	}

	[Test]
	public async Task SettingsReadBackAsWritten()
	{
		var recipe = new DungeonRecipe(7) { Kind = DungeonKinds.Mine, Width = 40, Height = 30, Rooms = 12, Ways = 0, Secrets = 2 };
		var written = new DungeonTypes(recipe, new HashSet<string> { "mine", "tunnel" }).In(recipe).Write();
		await Assert.That(written).IsEqualTo("40x30,mine,rooms 12,ways 0,secrets 2,seed 7,floor mine,passage tunnel,stairs none,treasure none");
		var read = Read(written, 1);
		await Assert.That(read.Write()).IsEqualTo(written);
		await Assert.That(Make(read).Places.Values.Distinct()).IsEquivalentTo(["mine", "tunnel"]);
		await Assert.That(Read("", 5).Write()).IsEqualTo("32x20,crypt,rooms 9,ways 35,secrets 1,seed 5");
	}

	[Test]
	[Arguments("9x20", "10 to 128 squares")]
	[Arguments("rooms", "1 to 40 rooms")]
	[Arguments("rooms 41", "1 to 40 rooms")]
	[Arguments("ways -1", "0 to 100")]
	[Arguments("seed x", "whole number")]
	[Arguments("floor a b", "floor a terrain type")]
	[Arguments("castle", "crypt, cave or mine")]
	public async Task ASettingThatMakesNoSenseIsRefusedWithWhatWould(string text, string said) =>
		await Assert.That(DungeonRecipe.Read(text, 1) is Error<string> refused ? refused.Value : "read").Contains(said);

	[Test]
	public async Task ATileSetWithoutAFloorMakesNoDungeon() =>
		await Assert.That(new DungeonTypes(new(1), new HashSet<string> { "grass", "stairs" }).HasFloor).IsFalse();
}
