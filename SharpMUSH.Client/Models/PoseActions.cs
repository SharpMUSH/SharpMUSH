using SharpMUSH.Client.Services;

namespace SharpMUSH.Client.Models;

/// <summary>
/// One button a package puts beside each pose of a scene's story, as <c>GET api/scenes/pose-actions</c> sends it (the
/// Scene plugin's <c>PoseAction</c>).
/// </summary>
/// <param name="Key">The action's key, lower case.</param>
/// <param name="Label">What the button says when the action is off.</param>
/// <param name="OnLabel">What it says when the action is on.</param>
/// <param name="Icon">A Material icon name for the button when on, drawn filled; empty for the default.</param>
/// <param name="OffIcon">The icon when off; empty to draw <paramref name="Icon"/> outlined.</param>
/// <param name="State">The package's route answering a scene's state for the viewer.</param>
/// <param name="Toggle">The package's route turning the action on or off for a pose.</param>
public sealed record PoseAction(string Key, string Label, string OnLabel, string Icon, string OffIcon, string State, string Toggle);

/// <summary>
/// One action's state for the viewer in the scene a story shows: which poses it is on, and whether a pose gets the
/// button at all. Made from the action's package's answer (<see cref="PoseActionsService.ForSceneAsync"/>).
/// </summary>
public sealed class PoseActionState(PoseActionsService service, PoseAction action, PoseActionsService.SceneState state)
{
	private readonly HashSet<string> _on = new(state.On, StringComparer.Ordinal);
	private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

	/// <summary>The action.</summary>
	public PoseAction Action => action;

	/// <summary>Why the last press was refused, as the package put it (empty when it gave no reason); null after one that took.</summary>
	public string? Refusal { get; private set; }

	/// <summary>A pose's button changed, or a press was refused.</summary>
	public event Action? Changed;

	/// <summary>Whether the action is on for pose <paramref name="poseId"/>.</summary>
	public bool IsOn(string poseId) => _on.Contains(poseId);

	/// <summary>Whether a press on pose <paramref name="poseId"/> is waiting on the game.</summary>
	public bool IsPending(string poseId) => _pending.Contains(poseId);

	/// <summary>
	/// Whether a pose gets the button: the viewer may use the action, the pose is still in the log, and it is not the
	/// viewer's own unless the action is offered on those too. A button already on stays, so it can be turned off.
	/// </summary>
	public bool Offers(string poseId, bool deleted, bool viewersOwn) =>
		IsOn(poseId) || (state.May && !deleted && (state.Own || !viewersOwn));

	/// <summary>Turns the action on for pose <paramref name="poseId"/>, or off when it is on.</summary>
	public async Task ToggleAsync(string poseId)
	{
		if (!_pending.Add(poseId)) return;
		Refusal = null;
		Changed?.Invoke();
		try
		{
			switch (await service.SetAsync(action, poseId, !IsOn(poseId)))
			{
				case PoseActionsService.Toggled { Ok: true } toggled:
					if (toggled.On) _on.Add(poseId);
					else _on.Remove(poseId);
					break;
				case PoseActionsService.Toggled refused:
					Refusal = refused.Refusal?.Trim() ?? string.Empty;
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

/// <summary>Every pose action's state in the scene a story shows, in the slot's order; the story cascades it to each pose.</summary>
public sealed class PoseActionStates
{
	public PoseActionStates(IReadOnlyList<PoseActionState> states)
	{
		States = states;
		foreach (var state in states) state.Changed += () => Changed?.Invoke();
	}

	/// <summary>Each action's state, in the slot's order.</summary>
	public IReadOnlyList<PoseActionState> States { get; }

	/// <summary>Why the last press of any button was refused, or null.</summary>
	public string? Refusal => States.Select(state => state.Refusal).FirstOrDefault(refusal => refusal is not null);

	/// <summary>Any button changed, or a press was refused.</summary>
	public event Action? Changed;
}
