namespace SharpMUSH.Client.Components.Kit;

/// <summary>One section of a <see cref="Picker{TItem}"/>: a heading, the button that jumps to it, and its items.</summary>
/// <param name="Key">Stable among the picker's sections; the jump button names it.</param>
/// <param name="Title">The heading, and the jump button's name.</param>
/// <param name="Items">The section's items, in the order its tiles show them.</param>
/// <param name="Icon">The jump button's icon (an <c>Icons.Material</c> path); null to show <paramref name="Mark"/>.</param>
/// <param name="Mark">A short text the jump button shows in place of an icon, such as an emoji or a pack's initial.</param>
/// <param name="Note">A line under the heading, such as who made the section's items; null for none.</param>
public sealed record PickerSection<TItem>(
	string Key,
	string Title,
	IReadOnlyList<TItem> Items,
	string? Icon = null,
	string? Mark = null,
	string? Note = null);
