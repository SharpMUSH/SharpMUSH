using System.Text.Json;
using System.Text.Json.Serialization;

namespace SharpMUSH.Library.Models.Packages;

/// <summary>What a slot does when several packages contribute to it (<c>slots:</c>, format 1.28).</summary>
public enum PackageSlotKind
{
	/// <summary>One contribution owns it; a second is refused while the owner is installed.</summary>
	Exclusive,

	/// <summary>Every contribution is shown, in order; past the slot's limit the rest go into a More menu.</summary>
	List,

	/// <summary>Every contribution runs in order, each given the previous one's output, as <c>chain()</c> runs them.</summary>
	Pipeline,

	/// <summary>Every contribution runs; none sees another's result, and one failing never stops the rest.</summary>
	Listener,

	/// <summary>One sender per slot; readers subscribe by its name.</summary>
	Feed
}

/// <summary>What a contribution to a slot is; a softcode package's slots take attributes, and each of a plugin's takes one or the other.</summary>
public enum PackageSlotForm
{
	/// <summary>An attribute on one of a softcode package's objects, run by the host.</summary>
	Attribute,

	/// <summary>A C# class in a plugin that implements the slot's interface, resolved by the host through DI.</summary>
	Type
}

/// <summary>
/// A slot a package declares (<c>slots:</c>, format 1.28): a named place other packages contribute to. Its full name is
/// the package id, a dot, and <see cref="Name"/>, such as <c>scene/card</c>. A softcode package's slot accepts
/// <see cref="PackageSlotForm.Attribute"/> and names where the package manager keeps the ordered contributions; a
/// plugin's accepts <see cref="PackageSlotForm.Type"/> and names the interface a contribution implements, or, since format
/// 1.36, <see cref="PackageSlotForm.Attribute"/>, whose contributions the server keeps in order (<see cref="PackageSlotNames.ListAttribute"/>).
/// </summary>
/// <param name="Name">The slot's name within its package, lower case, such as <c>card</c>.</param>
/// <param name="Kind">What happens when several packages contribute.</param>
/// <param name="Accepts">What a contribution is.</param>
/// <param name="Since">The package version that first had the slot; a contribution depends on at least this version.</param>
/// <param name="Description">What a contribution receives and returns, shown to admins and authors.</param>
/// <param name="Ref">For an attribute slot, the manifest ref of the package object that holds <see cref="Attribute"/>.</param>
/// <param name="Attribute">For an attribute slot, the attribute the package manager writes the ordered contributions into, such as <c>SLOT`CARD</c>.</param>
/// <param name="Interface">For a type slot, the full name of the interface a contribution implements, from the plugin's Abstractions assembly.</param>
/// <param name="Limit">For a list slot, how many contributions show before the rest go into a More menu; null for no limit.</param>
public sealed record PackageSlotSpec(
	string Name,
	PackageSlotKind Kind,
	PackageSlotForm Accepts,
	PackageVersion Since,
	string Description,
	string? Ref = null,
	string? Attribute = null,
	string? Interface = null,
	int? Limit = null)
{
	/// <summary>Whether it is a plugin's slot that attributes fill: the plugin has no object to keep the list on, so the package manager does.</summary>
	[JsonIgnore]
	public bool KeptByServer => Accepts == PackageSlotForm.Attribute && Ref is null && Attribute is null;
}

/// <summary>
/// What a package puts in a slot, another package's, its own or the engine's (<c>contributes:</c>, format 1.28): an
/// attribute on one of a softcode package's objects, or a class in a plugin.
/// </summary>
/// <param name="Slot">The slot's full name, such as <c>scene/card</c> or <c>engine/command</c>.</param>
/// <param name="Form">What the contribution is.</param>
/// <param name="Ref">For <see cref="PackageSlotForm.Attribute"/>, the manifest ref of the object holding <see cref="Attribute"/>.</param>
/// <param name="Attribute">For <see cref="PackageSlotForm.Attribute"/>, the attribute that runs, upper case.</param>
/// <param name="TypeName">For <see cref="PackageSlotForm.Type"/>, the full name of the class.</param>
public sealed record PackageContributionSpec(
	string Slot,
	PackageSlotForm Form,
	string? Ref = null,
	string? Attribute = null,
	string? TypeName = null)
{
	/// <summary>The part of <see cref="Slot"/> before the slash: a package id, or <c>engine</c>.</summary>
	public string Host => Slot[..Slot.IndexOf(PackageSlotNames.Separator)];
}

/// <summary>
/// A slot's full name is its host's id, a slash and the slot's own name, such as <c>scene/card</c>: a package id has
/// no slash, and a slot's own name may hold dots (<c>scene/pose.button</c>).
/// </summary>
public static class PackageSlotNames
{
	/// <summary>The host the server owns, for slots such as <c>engine/command</c>; no package may take it as its id.</summary>
	public const string Engine = "engine";

	/// <summary>What joins a host's id to a slot's own name.</summary>
	public const char Separator = '/';

	/// <summary>The full name of <paramref name="host"/>'s slot <paramref name="name"/>.</summary>
	public static string Full(string host, string name) => $"{host}{Separator}{name}";

	/// <summary>
	/// Where the package manager keeps the contributions to a plugin's slot, on itself: <c>SLOT`TABLETOP`CHECK</c> for
	/// <c>tabletop/check</c>.
	/// </summary>
	public static string ListAttribute(string host, string name) => $"SLOT`{host}`{name}".ToUpperInvariant();
}

/// <summary>What happens to one slot or contribution in a plan.</summary>
public enum PackageSlotAction
{
	/// <summary>The package declares the slot, or fills it, for the first time.</summary>
	Add,

	/// <summary>It stays as it is.</summary>
	Keep,

	/// <summary>It stays, with other details.</summary>
	Change,

	/// <summary>The package no longer declares or fills it.</summary>
	Remove,

	/// <summary>It cannot be applied; the apply is refused.</summary>
	Blocked
}

/// <summary>One slot the package declares, or one it fills, in a plan, shown on the review screen.</summary>
/// <param name="Slot">The slot's full name, such as <c>scene/card</c>.</param>
/// <param name="Contribution">True for a slot the package fills; false for one it declares.</param>
/// <param name="Action">What happens to it.</param>
/// <param name="Detail">Why, for <see cref="PackageSlotAction.Blocked"/>.</param>
public sealed record PackageSlotChange(string Slot, bool Contribution, PackageSlotAction Action, string? Detail = null);

/// <summary>The stored form of the slots a package declared and the contributions it made, as a registry row keeps them.</summary>
public static class PackageSlotsJson
{
	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
	{
		Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
	};

	/// <summary>The stored form of declared slots.</summary>
	public static string ToJson(IReadOnlyList<PackageSlotSpec> slots) => JsonSerializer.Serialize(slots, Json);

	/// <summary>The stored form of contributions.</summary>
	public static string ToJson(IReadOnlyList<PackageContributionSpec> contributions) => JsonSerializer.Serialize(contributions, Json);

	/// <summary>Reads what <see cref="ToJson(IReadOnlyList{PackageSlotSpec})"/> wrote; nothing for text that is not that.</summary>
	public static IReadOnlyList<PackageSlotSpec> Slots(string json) => Read<PackageSlotSpec>(json);

	/// <summary>Reads what <see cref="ToJson(IReadOnlyList{PackageContributionSpec})"/> wrote; nothing for text that is not that.</summary>
	public static IReadOnlyList<PackageContributionSpec> Contributions(string json) => Read<PackageContributionSpec>(json);

	private static IReadOnlyList<T> Read<T>(string json)
	{
		try
		{
			return JsonSerializer.Deserialize<List<T>>(json, Json) ?? [];
		}
		catch (JsonException)
		{
			return [];
		}
	}
}

/// <summary>
/// One slot as <c>@package/slots</c> and the portal's Slots tab show it: its full name, the package that declares it
/// (<c>engine</c> for the server's own), what it takes, and its contributions in the order they run.
/// </summary>
/// <param name="Store">The objid of the object an attribute slot's list is kept on, or its ref when the host does not own it.</param>
public sealed record PackageSlotView(
	string Name,
	string Host,
	PackageSlotKind Kind,
	PackageSlotForm Accepts,
	string Since,
	string Description,
	string? Store,
	string? Attribute,
	string? Interface,
	int? Limit,
	IReadOnlyList<PackageSlotFiller> Fillers);

/// <summary>
/// One contribution to a slot: the package, what runs (its object ref and attribute, or its class), and the other
/// fillers of the slot it needs, which always run before it whatever order the admin sets.
/// </summary>
public sealed record PackageSlotFiller(
	string Package,
	PackageSlotForm Form,
	string? Ref,
	string? Attribute,
	string? TypeName,
	IReadOnlyList<string> Needs);

/// <summary>A slot's fillers in the order they now run, and a note for each the admin's order could not put where asked.</summary>
public sealed record PackageSlotOrderResult(string Slot, IReadOnlyList<string> Order, IReadOnlyList<string> Notes);
