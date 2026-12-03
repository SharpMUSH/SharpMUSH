using SharpMUSH.Client.Services;

namespace SharpMUSH.Client.Models;

/// <summary>
/// The viewer's favourites in the scene a story shows, for the star beside each pose (<c>StoryPose</c>). A story makes
/// one when the highlights package answers for its scene (<see cref="PoseFavouritesService"/>) and cascades it; without
/// one, no pose has a star.
/// </summary>
public sealed class PoseFavourites(PoseFavouritesService service, PoseFavouritesService.SceneFavourites state)
{
	private readonly HashSet<string> _ids = new(state.Favourites, StringComparer.Ordinal);
	private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

	/// <summary>The viewer may favourite poses at all.</summary>
	public bool May => state.May;

	/// <summary>Why the last press was refused, as the package put it; null after one that took.</summary>
	public string? Refusal { get; private set; }

	/// <summary>A pose's star changed, or a press was refused.</summary>
	public event Action? Changed;

	/// <summary>Whether the viewer favourited pose <paramref name="poseId"/>.</summary>
	public bool IsFavourite(string poseId) => _ids.Contains(poseId);

	/// <summary>Whether a press on pose <paramref name="poseId"/> is waiting on the game.</summary>
	public bool IsPending(string poseId) => _pending.Contains(poseId);

	/// <summary>
	/// Whether a pose gets a star: the viewer may favourite, the pose is still in the log, and it is not the viewer's own
	/// on a game that keeps favourites for other players' poses. A star already lit stays, so it can be taken back.
	/// </summary>
	public bool Offers(string poseId, bool deleted, bool viewersOwn) =>
		IsFavourite(poseId) || (May && !deleted && (state.Own || !viewersOwn));

	/// <summary>Favourites pose <paramref name="poseId"/>, or takes it back when it is one.</summary>
	public async Task ToggleAsync(string poseId)
	{
		if (!_pending.Add(poseId)) return;
		Refusal = null;
		Changed?.Invoke();
		try
		{
			switch (await service.SetAsync(poseId, !IsFavourite(poseId)))
			{
				case PoseFavouritesService.Toggled { Ok: true } toggled:
					if (toggled.Favourite) _ids.Add(poseId);
					else _ids.Remove(poseId);
					break;
				case PoseFavouritesService.Toggled refused:
					Refusal = refused.Refusal;
					break;
				case ApiFailure failure:
					Refusal = failure.Message;
					break;
			}
		}
		finally
		{
			_pending.Remove(poseId);
			Changed?.Invoke();
		}
	}
}
