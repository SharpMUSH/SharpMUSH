namespace SharpMUSH.Library.API;

/// <summary>
/// One object of an installed package, as the debug capture guide lists it: what it is and which of the
/// settings the guide changes it already has.
/// </summary>
/// <param name="Objid">The object's objid.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">PLAYER, THING, ROOM or EXIT.</param>
/// <param name="Ref">The name the package gives it.</param>
/// <param name="Debug">Whether it is already DEBUG.</param>
/// <param name="Verbose">Whether it is already VERBOSE.</param>
/// <param name="CanForwardHearing">
/// Whether the guide can send what it hears to the staff member: only a thing, and only one allowed to forward to
/// that character (it controls them, is a wizard or has pemit_all, or passes their <c>@lock/forward</c>).
/// </param>
/// <param name="HearingNote">Why <paramref name="CanForwardHearing"/> is false, in plain words.</param>
/// <param name="CapturedBy">The name of the staff member whose capture is using it now, if any.</param>
public sealed record DebugCaptureObjectDto(
	string Objid,
	string Name,
	string Type,
	string Ref,
	bool Debug,
	bool Verbose,
	bool CanForwardHearing,
	string? HearingNote,
	string? CapturedBy);

/// <summary>What the guide is asked to turn on, for which of a package's objects.</summary>
/// <param name="PackageId">The installed package.</param>
/// <param name="Objids">The package's objects to change; every one must belong to it.</param>
/// <param name="Debug">Set DEBUG: every expression the object evaluates, with its result.</param>
/// <param name="Verbose">Set VERBOSE: every command the object runs.</param>
/// <param name="Hearing">Send what each thing hears (AUDIBLE and FORWARDLIST).</param>
public sealed record StartDebugCaptureRequest(
	string PackageId,
	IReadOnlyList<string> Objids,
	bool Debug,
	bool Verbose,
	bool Hearing);

/// <summary>What a capture changed on one object, so the portal can show it and show it put back.</summary>
/// <param name="Objid">The object's objid.</param>
/// <param name="Name">Its name.</param>
/// <param name="Changes">The flags and attributes the capture set, such as DEBUG or DEBUGFORWARDLIST.</param>
public sealed record DebugCaptureTargetDto(string Objid, string Name, IReadOnlyList<string> Changes);

/// <summary>A running or finished capture.</summary>
/// <param name="Id">The capture's id.</param>
/// <param name="PackageId">The package it is for.</param>
/// <param name="Character">The objid of the character the output goes to.</param>
/// <param name="StartedAt">When it started.</param>
/// <param name="ExpiresAt">When it stops by itself unless the portal is still watching it.</param>
/// <param name="Objects">What it changed on each object.</param>
/// <param name="Lines">The lines told to the character from <c>from</c> on, oldest first.</param>
/// <param name="LineCount">How many lines it holds in all, to ask for the next ones from.</param>
/// <param name="Truncated">Whether lines were dropped because the capture reached its size limit.</param>
/// <param name="Finished">Whether everything has been put back.</param>
/// <param name="Problems">Anything that could not be put back as it was, in plain words. Empty when all went back.</param>
public sealed record DebugCaptureDto(
	string Id,
	string PackageId,
	string Character,
	DateTimeOffset StartedAt,
	DateTimeOffset ExpiresAt,
	IReadOnlyList<DebugCaptureTargetDto> Objects,
	IReadOnlyList<string> Lines,
	int LineCount,
	bool Truncated,
	bool Finished,
	IReadOnlyList<string> Problems);
