using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Services.DebugCapture;

/// <summary>
/// The portal's debug capture guide. It turns on DEBUG, VERBOSE and the forward lists of an installed package's
/// objects so their output reaches one staff member's character, copies everything that character is told while it
/// runs, and puts every flag and attribute it changed back as it was: when the staff member finishes or cancels,
/// when the portal stops asking about it (a closed tab, a lost connection), when it reaches its time limit, and,
/// for a capture a restart cut short, when the server next starts.
/// </summary>
/// <remarks>
/// Output reaches the staff member through the objects' own attributes, as it would in PennMUSH: DEBUG and VERBOSE
/// output through DEBUGFORWARDLIST, and what a thing hears through AUDIBLE and FORWARDLIST. Rooms and exits never
/// get AUDIBLE, which would carry sound into other rooms.
/// </remarks>
public interface IDebugCaptureService
{
	/// <summary>A package's objects, with what each already has set; <see cref="NotFound"/> when it is not installed.</summary>
	ValueTask<Found<IReadOnlyList<DebugCaptureObjectDto>>> ListObjectsAsync(SharpPlayer staff, string packageId,
		CancellationToken ct = default);

	/// <summary>Changes the objects and starts copying what <paramref name="staff"/> is told.</summary>
	ValueTask<DebugCaptureStart> StartAsync(SharpPlayer staff, StartDebugCaptureRequest request, CancellationToken ct = default);

	/// <summary>
	/// The capture with its lines from <paramref name="from"/> on. Asking keeps it running: one nobody asks about for
	/// <see cref="DebugCaptureLimits.Idle"/> is stopped and put back.
	/// </summary>
	ValueTask<Found<DebugCaptureDto>> GetAsync(SharpPlayer staff, string id, int from, CancellationToken ct = default);

	/// <summary>Puts everything back and answers with every line the capture kept.</summary>
	ValueTask<Found<DebugCaptureDto>> FinishAsync(SharpPlayer staff, string id, CancellationToken ct = default);

	/// <summary>Stops and puts back every capture that nobody asked about in time, or that reached its time limit.</summary>
	ValueTask SweepAsync(CancellationToken ct = default);

	/// <summary>Puts back what captures cut short by a restart changed. Run once at startup.</summary>
	ValueTask RestoreLeftoversAsync(CancellationToken ct = default);
}

/// <summary>How long a capture may run.</summary>
public static class DebugCaptureLimits
{
	/// <summary>A capture nobody has asked about for this long is stopped: the portal asks every few seconds.</summary>
	public static readonly TimeSpan Idle = TimeSpan.FromMinutes(1);

	/// <summary>No capture runs longer than this.</summary>
	public static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);

	/// <summary>The most text one capture keeps.</summary>
	public const int MaxLength = 256 * 1024;
}

/// <summary>A capture could not start because something it needs is in use.</summary>
/// <param name="Reason">What is in use, in plain words.</param>
public readonly record struct DebugCaptureBusy(string Reason);

/// <summary>The capture started; the package is not installed; the request is wrong; or what it needs is in use.</summary>
public union DebugCaptureStart(DebugCaptureDto, NotFound, Error<string>, DebugCaptureBusy);
