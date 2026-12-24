namespace SharpMUSH.Library.Maps;

/// <summary>How one drop, flake or spark of a <see cref="MapEffect"/> looks.</summary>
public enum MapEffectShape
{
	/// <summary>A line along the way it goes, as rain has.</summary>
	Streak,

	/// <summary>A hard round grain.</summary>
	Grain,

	/// <summary>A soft round flake.</summary>
	Flake,

	/// <summary>A light of its own, which darkness does not dim.</summary>
	Spark,
}

/// <summary>
/// Weather, or anything else made of many small things in the air, as numbers alone: every view of a map draws any effect
/// with the same shader. Sizes are in sixteenths of a tile, distances in tiles and speeds in tiles a second.
/// </summary>
/// <param name="Id">What a layer calls it (<c>effect</c>).</param>
/// <param name="Colour">Its colour, unless the layer has one.</param>
/// <param name="Size">How wide one is.</param>
/// <param name="Fall">How fast it falls; below 0 it rises, and at 0 it hangs in the air.</param>
/// <param name="Height">How far over the ground it starts, or rises to.</param>
/// <param name="Count">How many there are over 48 by 32 tiles at full strength.</param>
public sealed record MapEffect(string Id, MapEffectShape Shape, int Colour, double Size, double Fall, double Height, int Count)
{
	/// <summary>How long a streak is.</summary>
	public double Length { get; init; }

	/// <summary>How far it swings from side to side.</summary>
	public double Sway { get; init; }

	/// <summary>How fast a full wind carries it.</summary>
	public double Carry { get; init; }

	/// <summary>The wind when the layer names none, -100 to 100.</summary>
	public int Wind { get; init; }

	/// <summary>Whether it leaves a ring where it lands.</summary>
	public bool Splash { get; init; }

	/// <summary>What the land is tinted while it lasts, and how far at full strength, 0 to 100; 0 for not at all.</summary>
	public (int Colour, int Strength) Veil { get; init; }

	/// <summary>How bright its lightning is, 0 to 100; 0 for none.</summary>
	public int Lightning { get; init; }

	/// <summary>The effects every map has, in the order they are offered.</summary>
	public static IReadOnlyList<MapEffect> All { get; } =
	[
		new("rain", MapEffectShape.Streak, 0xcfe2f4, 1, 15, 9, 2200) { Length = 11, Carry = 10, Wind = 15, Splash = true, Veil = (0x4a6076, 45) },
		new("storm", MapEffectShape.Streak, 0xcfe2f4, 1.1, 19, 10, 3400) { Length = 15, Carry = 12, Wind = 45, Splash = true, Veil = (0x2c3c54, 75), Lightning = 100 },
		new("snow", MapEffectShape.Flake, 0xffffff, 2.8, 1.7, 7, 2000) { Sway = 0.5, Carry = 6, Wind = 15, Veil = (0xc4d2e4, 40) },
		new("hail", MapEffectShape.Grain, 0xeef6ff, 1.9, 17, 9, 1100) { Carry = 8, Wind = 10, Splash = true, Veil = (0x66788c, 45) },
		new("sand", MapEffectShape.Streak, 0xf2d8a0, 1.2, 0.6, 3, 2800) { Length = 9, Sway = 0.2, Carry = 13, Wind = 80, Veil = (0xd09a56, 60) },
		new("ash", MapEffectShape.Flake, 0xb8b0aa, 2.4, 0.9, 6, 1200) { Sway = 0.7, Carry = 3, Wind = 20, Veil = (0x6e625c, 45) },
		new("embers", MapEffectShape.Spark, 0xff8a3a, 2.4, -1.3, 5, 480) { Sway = 0.6, Carry = 3, Wind = 20 },
		new("fireflies", MapEffectShape.Spark, 0xd6ff7a, 3, 0, 1.4, 320) { Sway = 1.2 },
		new("motes", MapEffectShape.Spark, 0xa8e8dc, 2, -0.35, 3, 450) { Sway = 0.5, Carry = 1 },
	];

	/// <summary>The effect a layer names, or null.</summary>
	public static MapEffect? Find(string? id) => All.FirstOrDefault(effect => string.Equals(effect.Id, id, StringComparison.OrdinalIgnoreCase));
}
