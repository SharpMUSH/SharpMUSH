namespace SharpMUSH.Client.Components.Play;

/// <summary>
/// Who a portrait menu acts on: the name to show and look up (the directory's, else the line's), their objid when
/// known, and their picture when they have one.
/// </summary>
public sealed record PortraitTarget(string Name, string? ObjId, string? Picture);
