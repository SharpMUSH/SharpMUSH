using SharpMUSH.Library.API;

namespace SharpMUSH.Client.Services;

/// <summary>A session-memory intent queue. No configuration answers are written to browser storage.</summary>
public sealed class PackageBatchDraft : IDisposable
{
	private readonly List<PackageBatchIntent> intents = [];
	private readonly Dictionary<string, string> prerequisiteReasons = new(StringComparer.Ordinal);

	/// <summary>The packages that need each install the queue added for them, by client intent id.</summary>
	private readonly Dictionary<string, List<string>> neededBy = new(StringComparer.Ordinal);
	private readonly Dictionary<string, PackageBatchStepReview> reviews = new(StringComparer.Ordinal);
	private readonly HashSet<string> reviewedSteps = new(StringComparer.Ordinal);
	private readonly Dictionary<string, (string Version, int Revision)> uninstallConsents = new(StringComparer.OrdinalIgnoreCase);

	private readonly AccountAuthService? auth;
	private string authority;

	public PackageBatchDraft(AccountAuthService? accountAuth = null)
	{
		auth = accountAuth;
		authority = AuthorityOf(accountAuth);
		if (accountAuth is not null) accountAuth.AuthStateChanged += OnAuthStateChanged;
	}

	/// <summary>
	/// The queue belongs to one signed-in session holding one set of permissions. A package apply makes every tab
	/// read its authority again; when that leaves the session and its permissions as they were, the queue and the
	/// run's results stay. Signing out, or any other change, clears them.
	/// </summary>
	private void OnAuthStateChanged()
	{
		var current = AuthorityOf(auth);
		var unchanged = auth?.AccountSessionToken is not null && current == authority;
		authority = current;
		if (!unchanged) Clear();
	}

	private static string AuthorityOf(AccountAuthService? accountAuth) => accountAuth is null
		? ""
		: $"{accountAuth.AccountSessionToken}\n{accountAuth.Username}\n{string.Join('\n', accountAuth.Permissions.Order(StringComparer.Ordinal))}";

	public void Clear()
	{
		Revision++;
		AuthorityRevision++;
		AdmissionPending = false;
		AdmissionUnknown = false;
		intents.Clear();
		reviews.Clear();
		reviewedSteps.Clear();
		uninstallConsents.Clear();
		prerequisiteReasons.Clear();
		neededBy.Clear();
		Plan = null;
		Run = null;
		Changed?.Invoke();
	}

	public void Dispose()
	{
		if (auth is not null) auth.AuthStateChanged -= OnAuthStateChanged;
		Clear();
	}

	public IReadOnlyList<PackageBatchIntent> Intents => intents.AsReadOnly();
	public PackageBatchPlanResponse? Plan { get; private set; }
	private PackageBatchRunResponse? run;
	public PackageBatchRunResponse? Run
	{
		get => run;
		set
		{
			if (run == value) return;
			run = value;
			Changed?.Invoke();
		}
	}
	public event Action? Changed;
	public long Revision { get; private set; }
	public long AuthorityRevision { get; private set; }
	public bool AdmissionPending { get; private set; }
	public bool AdmissionUnknown { get; private set; }
	public bool AdmissionBlocked => AdmissionPending || AdmissionUnknown;

	internal void SetAdmissionState(bool pending, bool unknown)
	{
		AdmissionPending = pending;
		AdmissionUnknown = unknown;
		if (Plan is { } plan) Plan = plan with { ReviewToken = null };
		Changed?.Invoke();
	}


	public void Queue(PackageBatchIntent intent, string? prerequisiteReason = null)
	{
		var index = intents.FindIndex(i => SameTarget(i, intent));
		var previous = index >= 0 ? intents[index] : null;
		var next = intent with { ClientIntentId = previous?.ClientIntentId ?? intent.ClientIntentId ?? Guid.NewGuid().ToString("N") };
		var chosen = neededBy.Remove(next.ClientIntentId!);
		if (previous == next)
		{
			// Queued for another package, and now asked for itself: only the reason it is queued changes.
			if (chosen) Changed?.Invoke();
			return;
		}
		Revision++;
		reviewedSteps.Clear();
		if (Run?.State is not (PackageBatchRunState.Pending or PackageBatchRunState.Running)) Run = null;
		if (previous is not null) uninstallConsents.Remove(previous.TargetId);
		if (index >= 0) intents[index] = next;
		else intents.Add(next);
		if (prerequisiteReason is not null) prerequisiteReasons[next.ClientIntentId!] = prerequisiteReason;
		else prerequisiteReasons.Remove(next.ClientIntentId!);
		Plan = null;
		Changed?.Invoke();
	}

	/// <summary>
	/// Queues the install of a package that <paramref name="dependent"/> needs. It leaves the queue again with the last
	/// package that needs it. A change already queued for the same package stays as it is.
	/// </summary>
	public void QueueNeeded(PackageBatchIntent intent, string dependent)
	{
		if (intents.Find(i => SameTarget(i, intent)) is not { ClientIntentId: { } id })
		{
			var added = intent with { ClientIntentId = intent.ClientIntentId ?? Guid.NewGuid().ToString("N") };
			Queue(added);
			neededBy[added.ClientIntentId!] = [dependent];
			Changed?.Invoke();
		}
		else if (neededBy.TryGetValue(id, out var dependents) && !dependents.Contains(dependent, StringComparer.OrdinalIgnoreCase))
		{
			dependents.Add(dependent);
			Changed?.Invoke();
		}
	}

	/// <summary>The queued packages that need this install; empty for a change somebody asked for.</summary>
	public IReadOnlyList<string> NeededBy(string? clientIntentId)
		=> clientIntentId is not null && neededBy.TryGetValue(clientIntentId, out var dependents) ? dependents : [];

	public void Remove(string clientIntentId)
	{
		Revision++;
		reviewedSteps.Clear();
		if (Run?.State is not (PackageBatchRunState.Pending or PackageBatchRunState.Running)) Run = null;
		for (var leaving = intents.Find(i => i.ClientIntentId == clientIntentId); leaving is not null; leaving = NoLongerNeeded())
		{
			uninstallConsents.Remove(leaving.TargetId);
			prerequisiteReasons.Remove(leaving.ClientIntentId!);
			neededBy.Remove(leaving.ClientIntentId!);
			intents.Remove(leaving);
		}
		reviews.Clear();
		reviewedSteps.Clear();
		Plan = null;
		Changed?.Invoke();
	}

	/// <summary>
	/// Makes the installs queued for other packages match what <paramref name="plan"/> says the queued ones need: adds the
	/// missing ones and drops those nothing needs. True when the queue changed, which calls for a new plan.
	/// </summary>
	public bool FollowNeeds(PackageBatchPlanResponse plan)
	{
		var before = intents.ToList();
		foreach (var intent in plan.Proposals.Select(p => p.Intent).Where(i => i.Action == PackageBatchAction.Install))
		{
			foreach (var (dependent, needed) in plan.Needs)
				if (needed.Contains(intent.TargetId, StringComparer.OrdinalIgnoreCase)) QueueNeeded(intent, dependent);
		}
		foreach (var intent in before)
		{
			if (!neededBy.TryGetValue(intent.ClientIntentId!, out var dependents)) continue;
			foreach (var (dependent, needed) in plan.Needs)
			{
				dependents.RemoveAll(id => string.Equals(id, dependent, StringComparison.OrdinalIgnoreCase));
				if (needed.Contains(intent.TargetId, StringComparer.OrdinalIgnoreCase)) dependents.Add(dependent);
			}
		}
		while (NoLongerNeeded() is { } leaving) Remove(leaving.ClientIntentId!);
		return !before.SequenceEqual(intents);
	}

	/// <summary>An install that no requested package needs, itself or through others, or null.</summary>
	private PackageBatchIntent? NoLongerNeeded()
	{
		foreach (var dependents in neededBy.Values)
			dependents.RemoveAll(id => !intents.Exists(i => i.Action == PackageBatchAction.Install && string.Equals(i.TargetId, id, StringComparison.OrdinalIgnoreCase)));
		// Two packages can need each other, so having a dependent is not enough.
		var kept = intents.Where(i => i.Action == PackageBatchAction.Install && !neededBy.ContainsKey(i.ClientIntentId!))
			.Select(i => i.TargetId).ToHashSet(StringComparer.OrdinalIgnoreCase);
		while (intents.Find(i => !kept.Contains(i.TargetId) && NeededBy(i.ClientIntentId).Any(kept.Contains)) is { } needed) kept.Add(needed.TargetId);
		return intents.Find(i => neededBy.ContainsKey(i.ClientIntentId!) && !kept.Contains(i.TargetId));
	}

	public void ConfirmUninstall(string target, string version, int revision)
	{
		Revision++;
		uninstallConsents[target] = (version, revision);
	}

	public bool SetPlan(PackageBatchPlanResponse plan)
	{
		Plan = plan;
		var current = plan.Steps.Select(s => s.StepId).ToHashSet(StringComparer.Ordinal);
		foreach (var stale in reviews.Keys.Where(k => !current.Contains(k)).ToList()) reviews.Remove(stale);
		reviewedSteps.RemoveWhere(id => !current.Contains(id));
		var added = false;
		foreach (var step in plan.Steps.Where(step => step.Intent.Action == PackageBatchAction.Uninstall))
		{
			if (uninstallConsents.Remove(step.Intent.TargetId, out var consent)
				&& consent.Version == step.InstalledVersion && consent.Revision == step.InstalledRevision
				&& !reviews.ContainsKey(step.StepId))
			{
				reviews[step.StepId] = new(step.StepId, ConfirmUninstall: true);
				Revision++;
				added = true;
			}
		}
		Changed?.Invoke();
		return added;
	}

	public string? PrerequisiteReason(string clientIntentId) => prerequisiteReasons.GetValueOrDefault(clientIntentId);

	public PackageBatchStepReview? ReviewFor(string stepId) => reviews.GetValueOrDefault(stepId);

	public bool IsReviewed(string stepId) => reviewedSteps.Contains(stepId);

	public bool SaveReview(PackageBatchStepReview review, bool reviewed = false)
	{
		if (Plan is not { } plan || !plan.Steps.Any(s => s.StepId == review.StepId)) return false;
		reviews[review.StepId] = review;
		if (reviewed) reviewedSteps.Add(review.StepId);
		else reviewedSteps.Remove(review.StepId);
		Revision++;
		Plan = plan with { ReviewToken = null };
		Changed?.Invoke();
		return true;
	}

	public PackageBatchPlanRequest Request() => new(intents.ToList(), reviews.Values.ToList());

	public void RemoveCompleted(PackageBatchRunResponse run)
	{
		Revision++;
		foreach (var step in run.Steps.Where(s => s.State == PackageBatchStepState.Completed))
			intents.RemoveAll(i => SameTarget(i, step.Intent) && i.Action == step.Intent.Action
				&& i.Source == step.Intent.Source && i.ClientIntentId == step.Intent.ClientIntentId);
		reviews.Clear();
		reviewedSteps.Clear();
		uninstallConsents.Clear();
		Plan = null;
		Changed?.Invoke();
	}

	private static bool SameTarget(PackageBatchIntent left, PackageBatchIntent right) =>
		IsPlugin(left.Action) == IsPlugin(right.Action)
		&& string.Equals(left.TargetId, right.TargetId, StringComparison.OrdinalIgnoreCase);

	private static bool IsPlugin(PackageBatchAction action) => action is PackageBatchAction.PluginOn or PackageBatchAction.PluginOff;
}
