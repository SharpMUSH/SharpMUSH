using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Models.Wiki;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <inheritdoc />
public sealed class PackageWikiService(
	IWikiService wiki,
	IWikiLocalizationService localization,
	IPackageRegistryService packages,
	IRoleRegistryService roles,
	WikiMemberChanges memberChanges) : IPackageWikiService
{
	/// <summary>A service whose member writes are not serialised with a reader's member changes.</summary>
	public PackageWikiService(IWikiService wiki, IWikiLocalizationService localization, IPackageRegistryService packages,
		IRoleRegistryService roles)
		: this(wiki, localization, packages, roles, new WikiMemberChanges())
	{
	}

	/// <inheritdoc />
	public async Task<IReadOnlyList<PackageWikiChange>> PlanAsync(
		string packageId,
		string version,
		IReadOnlyList<PackageWikiPageSpec> pages,
		IReadOnlyCollection<string> declaredPermissions,
		CancellationToken cancellationToken = default)
		=> [.. PackageWikiPlanner.Plan(await GatherAsync(packageId, version, pages, declaredPermissions, cancellationToken))
			.Select(step => step.Change)];

	/// <inheritdoc />
	public async Task<Result<IReadOnlyList<PackageWikiDeletion>>> ApplyAsync(
		PackageWriteTransaction writes,
		string packageId,
		string version,
		IReadOnlyList<PackageWikiPageSpec> pages,
		IReadOnlyCollection<string> declaredPermissions,
		string? locale,
		Func<PackageWikiChange, PackageConflictDecision?> decisions,
		string editorDbref,
		List<string> notes,
		CancellationToken cancellationToken = default)
	{
		writes.Origin.RequireWiki(wiki, localization, packages, roles);
		using var admitted = writes.AdmitHelper();
		var steps = PackageWikiPlanner.Plan(await GatherAsync(packageId, version, pages, declaredPermissions, cancellationToken));
		if (steps.Where(s => s.Change.Action == PackageWikiAction.Blocked).ToList() is { Count: > 0 } blocked)
		{
			return new Error<string>($"Wiki pages are blocked: {string.Join("; ", blocked.Select(s => $"{Label(s.Change)}: {s.Change.Detail}"))}");
		}

		var undecided = steps.Where(s => s.Change.Action == PackageWikiAction.Conflict && decisions(s.Change) is null).ToList();
		if (undecided.Count > 0)
		{
			return new Error<string>($"Unresolved wiki conflicts: {string.Join(", ", undecided.Select(s => Label(s.Change)))}");
		}

		if (pages.SelectMany(page => page.Members).FirstOrDefault(entry => entry.Contains("{{", StringComparison.Ordinal)) is { } unresolved)
		{
			return new Error<string>($"Wiki member {unresolved} does not name a character.");
		}

		var sourceLocale = locale ?? localization.DefaultLocale;
		var deletions = new List<PackageWikiDeletion>();
		var newlyPinned = new List<string>();
		foreach (var step in steps)
		{
			var decision = step.Change.Action == PackageWikiAction.Conflict ? decisions(step.Change) : null;
			var outcome = step.Decide(decision);
			switch (await ApplyStepAsync(writes, packageId, version, step, outcome, sourceLocale, editorDbref, newlyPinned, cancellationToken))
			{
				case Error<string> error:
					return error;
				case PackageWikiDeletion deletion:
					deletions.Add(deletion);
					break;
			}

			if (Note(step, decision, outcome) is { } note)
			{
				notes.Add(note);
			}
		}

		if (await OrderPinsAsync(pages, newlyPinned) is Error<string> unordered)
		{
			return new Error<string>($"The wiki home's pinned categories could not be put in the package's order: {unordered.Value}");
		}

		return deletions;
	}

	/// <summary>
	/// Puts the categories this apply pinned in the order the package's <c>pin_order:</c> gives, after every category
	/// that was pinned before, which keep their order. Nothing moves when the package gives no order.
	/// </summary>
	private async Task<Result<bool>> OrderPinsAsync(IReadOnlyList<PackageWikiPageSpec> pages, List<string> newlyPinned)
	{
		var ranked = pages.Where(page => page.PinRank is not null && newlyPinned.Contains(page.Page, StringComparer.Ordinal))
			.OrderBy(page => page.PinRank).Select(page => page.Page).ToList();
		if (ranked.Count == 0)
		{
			return false;
		}

		var before = await wiki.GetPinnedCategoriesAsync();
		var fresh = newlyPinned.ToHashSet(StringComparer.Ordinal);
		var order = before.Where(key => !fresh.Contains(key)).Concat(ranked).Concat(newlyPinned.Except(ranked, StringComparer.Ordinal)).ToList();
		// No undo of its own: undoing the pins takes the new categories out, and the earlier ones never moved.
		return await wiki.SetPinnedCategoryOrderAsync(order);
	}

	/// <inheritdoc />
	public async Task DeleteReleasedAsync(PackageWriteTransaction writes, IReadOnlyList<PackageWikiDeletion> deletions,
		string editorDbref, List<string> notes)
	{
		if (deletions.Count == 0)
		{
			return;
		}

		writes.Origin.RequireWiki(wiki, localization, packages, roles);
		using var admitted = writes.AdmitReleased();
		var finished = false;
		try
		{
			var pinned = (await wiki.GetPinnedCategoriesAsync()).ToHashSet(StringComparer.Ordinal);
			foreach (var deletion in deletions)
			{
				try
				{
					if (deletion.UnpinCategory is { } category && pinned.Contains(category))
					{
						await wiki.SetCategoryPinnedAsync(category, pinned: false);
					}

					notes.Add(await wiki.DeleteAsync(deletion.PageId, editorDbref) switch
					{
						None => $"Deleted wiki page {deletion.Title}: nobody had changed it.",
						NotFound => $"Wiki page {deletion.Title} was already gone.",
					});
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					// The operation has committed; a page that could not be deleted is left as the game's.
					writes.ReleasedWorkFailed();
					notes.Add($"Wiki page {deletion.Title} could not be deleted and is left as the game's: {ex.Message}");
				}
			}
			finished = true;
		}
		finally
		{
			if (!finished) writes.ReleasedWorkFailed();
		}
	}

	/// <summary>Reads what a wiki plan compares: the pages declared or owned, who owns them, and the permissions the game has.</summary>
	private async Task<PackageWikiPlanInputs> GatherAsync(
		string packageId,
		string version,
		IReadOnlyList<PackageWikiPageSpec> pages,
		IReadOnlyCollection<string> declaredPermissions,
		CancellationToken cancellationToken)
	{
		var owned = await packages.GetPackageWikiPagesAsync(packageId);
		var live = new Dictionary<(string Namespace, string Slug), PackageWikiLivePage>();
		var otherOwners = new Dictionary<(string Namespace, string Slug), string>();
		var custom = new HashSet<string>(declaredPermissions, StringComparer.Ordinal);
		if (pages.Count == 0 && owned.Count == 0)
		{
			return new PackageWikiPlanInputs(packageId, version, pages, owned, live, otherOwners, custom);
		}

		foreach (var other in (await packages.GetAllPackageWikiPagesAsync()).Where(p => p.PackageId != packageId))
		{
			otherOwners.TryAdd((other.Namespace, other.Slug), other.PackageId);
		}

		if (pages.Any(page => !page.Requires.IsEmpty))
		{
			custom.UnionWith((await roles.GetCustomPermissionsAsync(cancellationToken)).Select(p => p.Scope));
		}

		var requirements = await wiki.GetRequirementsAsync();
		var pinned = (await wiki.GetPinnedCategoriesAsync()).ToHashSet(StringComparer.Ordinal);
		var declared = pages.Select(PackageWikiPlanner.KeyOf).ToHashSet();
		foreach (var key in declared.Concat(owned.Select(o => (o.Namespace, o.Slug))).Distinct())
		{
			if (WikiHelpers.ParseNamespace(key.Item1) is not { } ns
				|| await wiki.GetBySlugAsync(key.Item2, ns) is not WikiPage page)
			{
				continue;
			}

			// Only a page the package lets go of is asked about translations: that is what decides whether it is untouched.
			var translated = !declared.Contains(key) && (await wiki.GetTranslationsAsync(page.Id)).Count > 0;
			live[key] = new PackageWikiLivePage(page.Id, LiveContent(page, ns, requirements, pinned), translated);
		}

		return new PackageWikiPlanInputs(packageId, version, pages, owned, live, otherOwners, custom);
	}

	private static PackageWikiContent LiveContent(WikiPage page, WikiNamespace ns, WikiRequirements requirements, IReadOnlySet<string> pinned)
	{
		var set = requirements.For(WikiRuleTarget.ForPage(page.Id));
		return new PackageWikiContent(
			page.Title,
			PackageWikiContent.NormalizeMarkdown(page.MarkdownSource),
			page.Categories.Order(StringComparer.Ordinal).ToList(),
			page.Published,
			PackageWikiRequires.Of(set?.For(WikiAction.Read), set?.For(WikiAction.Edit), set?.For(WikiAction.Delete)),
			ns == WikiNamespace.Category && pinned.Contains(page.Slug))
		{
			Members = MemberEntries(set?.Members ?? []),
			Listed = set?.IsListed == true,
		};
	}

	/// <summary>A page's members as the merge compares them.</summary>
	private static IReadOnlyList<string> MemberEntries(IReadOnlyList<WikiMember> members)
		=> PackageWikiMembers.Normalize(members.Select(member => $"{member.Principal}/{member.Level.ToString().ToLowerInvariant()}"));

	/// <summary>
	/// <paramref name="now"/> with what <paramref name="after"/> changed from <paramref name="before"/>: its new and
	/// changed members set, the ones it dropped removed. A member whose level staff changed since
	/// <paramref name="before"/> keeps what staff gave them. A list that loses its last character lead keeps the leads
	/// it had, or takes the version's, since a private page always has one.
	/// </summary>
	private static IReadOnlyList<string> Rebase(IReadOnlyList<string> before, IReadOnlyList<string> now, IReadOnlyList<string> after)
	{
		static Dictionary<string, string> Levels(IReadOnlyList<string> entries)
			=> entries.Select(PackageWikiMembers.Split).ToDictionary(entry => entry.Principal, entry => entry.Level, StringComparer.Ordinal);

		var (was, current, next) = (Levels(before), Levels(now), Levels(after));
		var merged = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var principal in was.Keys.Concat(current.Keys).Concat(next.Keys).Distinct(StringComparer.Ordinal))
		{
			var staffKept = was.GetValueOrDefault(principal) == current.GetValueOrDefault(principal);
			if ((staffKept ? next : current).GetValueOrDefault(principal) is { } level)
			{
				merged[principal] = level;
			}
		}

		static bool CharacterLead(KeyValuePair<string, string> entry)
			=> entry.Value == PackageWikiMembers.LeadLevel && !PackageWikiMembers.IsRole(entry.Key);

		// A page staff made public meanwhile has no lead of its own left, so the version's lead takes it.
		var entries = merged.Select(entry => $"{entry.Key}/{entry.Value}").ToList();
		if (entries.Count > 0 && !merged.Any(CharacterLead))
		{
			var leads = current.Where(CharacterLead).ToList() is { Count: > 0 } kept ? kept : next.Where(CharacterLead).ToList();
			entries.AddRange(leads.Select(entry => $"{entry.Key}/{entry.Value}"));
		}

		return PackageWikiMembers.Normalize(entries);
	}

	/// <summary>Member entries as the wiki stores them.</summary>
	private static IReadOnlyList<WikiMember> WikiMembers(IReadOnlyList<string> entries)
		=> entries.Select(PackageWikiMembers.Split)
			.Select(entry => new WikiMember(entry.Principal, Enum.Parse<WikiMemberLevel>(entry.Level, ignoreCase: true)))
			.ToList();

	/// <summary>
	/// Makes the page what <paramref name="outcome"/> says and records what the package owns of it. Returns the page
	/// to delete after the commit, <see cref="None"/>, or why it failed.
	/// </summary>
	private async Task<PackageWikiStepResult> ApplyStepAsync(
		PackageWriteTransaction writes,
		string packageId,
		string version,
		PackageWikiStep step,
		PackageWikiOutcome outcome,
		string sourceLocale,
		string editorDbref,
		List<string> newlyPinned,
		CancellationToken cancellationToken)
	{
		var (nsName, slug) = step.Key;
		var pageId = step.Live?.Id;
		if (outcome.Write is { } content)
		{
			var written = step.Live is { } live
				? await UpdateAsync(writes, step, live, content, editorDbref, newlyPinned)
				: await CreateAsync(writes, step, content, sourceLocale, editorDbref, newlyPinned);
			switch (written)
			{
				case string id:
					pageId = id;
					break;
				case Error<string> error:
					return error;
			}
		}

		if (outcome.Baseline is { } baseline)
		{
			if (pageId is null)
			{
				return new Error<string>($"Wiki page {Label(step.Change)} has no page to own.");
			}

			await writes.UpsertPackageWikiPageAsync(new PackageWikiPageRecord(packageId, pageId, nsName, slug,
				baseline.Title, baseline.Markdown, baseline.Categories, baseline.Published, baseline.Requires, baseline.Pinned,
				version)
			{ Members = baseline.Members, Listed = baseline.Listed });
		}
		else
		{
			await writes.RemovePackageWikiPageAsync(packageId, nsName, slug);
		}

		cancellationToken.ThrowIfCancellationRequested();
		return outcome.Delete && step.Live is { } doomed
			? new PackageWikiDeletion(doomed.Id, doomed.Content.Title, doomed.Content.Pinned ? slug : null)
			: new None();
	}

	/// <summary>Creates the page; undone by deleting it, which takes its requirements along.</summary>
	private async Task<Result<string>> CreateAsync(
		PackageWriteTransaction writes, PackageWikiStep step, PackageWikiContent content, string sourceLocale, string editorDbref,
		List<string> newlyPinned)
	{
		var (nsName, slug) = step.Key;
		var ns = WikiHelpers.ParseNamespace(nsName) ?? WikiNamespace.Main;
		// A private page is created empty and given its members before its body, so the body is never readable by
		// anyone outside them. A page that asks something of its readers is given its requirements first, the same way.
		var isPrivate = content.Members.Count > 0;
		var bodyLast = isPrivate || content.Requires.View.Count > 0;
		if (await wiki.CreateAsync(content.Title, bodyLast ? "" : content.Markdown, editorDbref, ns, sourceLocale, content.Categories,
				slug: slug, editSummary: step.Summary) is not WikiPage page)
		{
			return new Error<string>($"Wiki page {Label(step.Change)} could not be created: a page took its place.");
		}

		writes.Track($"wiki page {Label(step.Change)} (created)", async () => await wiki.DeleteAsync(page.Id, editorDbref));
		if (isPrivate)
		{
			// The body waits for the members: a page whose member list did not save stays empty, and the apply stops.
			if (await memberChanges.RunAsync(() => wiki.SetMembersAsync(WikiRuleTarget.ForPage(page.Id), WikiMembers(content.Members), editorDbref))
				is not None)
			{
				return new Error<string>($"Wiki page {Label(step.Change)}: its members could not be saved.");
			}

			if (content.Listed && await wiki.SetListedAsync(WikiRuleTarget.ForPage(page.Id), true, editorDbref) is not None)
			{
				return new Error<string>($"Wiki page {Label(step.Change)}: its members could not be saved.");
			}
		}

		if (!content.Requires.IsEmpty
			&& await wiki.SetRequirementsAsync(WikiRuleTarget.ForPage(page.Id), Required(content.Requires, null), editorDbref) is not None)
		{
			return new Error<string>($"Wiki page {Label(step.Change)}: what it requires could not be saved.");
		}

		if (bodyLast && await wiki.UpdateAsync(page.Id, content.Markdown, editorDbref, step.Summary) is not WikiPage)
		{
			return new Error<string>($"Wiki page {Label(step.Change)} is gone.");
		}

		if (!content.Published)
		{
			await wiki.SetMetadataAsync(page.Id, content.Categories, published: false);
		}

		if (content.Pinned && await PinAsync(writes, slug, pinned: true))
		{
			newlyPinned.Add(slug);
		}

		return page.Id;
	}

	/// <summary>
	/// Writes each field of the page that differs from <paramref name="content"/>. Each write is undone only while
	/// the field still holds what this wrote: someone else's later edit stands.
	/// </summary>
	private async Task<Result<string>> UpdateAsync(
		PackageWriteTransaction writes, PackageWikiStep step, PackageWikiLivePage live, PackageWikiContent content, string editorDbref,
		List<string> newlyPinned)
	{
		var id = live.Id;
		var before = live.Content;
		var label = Label(step.Change);

		// Members that keep the page private go in before the new body; a page going public gets its body first, so
		// neither body is ever shown to someone outside the members it was written for.
		var membersChange = !before.Members.SequenceEqual(content.Members, StringComparer.Ordinal);
		// Set once a body is written for the members of a page that was public: its history then holds that text.
		var privateBodyWritten = false;
		// Whether the page was public when its members were written: staff may have made it public since the plan.
		var wasPublic = before.Members.Count == 0;
		if (membersChange && content.Members.Count > 0 && await SetMembersAsync() is { } keptPrivate)
		{
			return keptPrivate;
		}

		// A listed page's title shows to every reader: it is unlisted before a new title is written, and listed after.
		var listedChange = before.Listed != content.Listed && content.Members.Count > 0;
		if (listedChange && !content.Listed)
		{
			await SetListedAsync();
		}

		// What a reader needs goes in before the new body, and comes off after it, so neither body is shown to someone
		// it was not written for.
		var requiresChange = !before.Requires.SameAs(content.Requires);
		if (requiresChange && content.Requires.View.Count > 0)
		{
			await SetRequiresAsync();
		}

		if (before.Markdown != content.Markdown)
		{
			if (await wiki.UpdateAsync(id, content.Markdown, editorDbref, step.Summary) is not WikiPage)
			{
				return new Error<string>($"Wiki page {label} is gone.");
			}

			privateBodyWritten = content.Members.Count > 0 && wasPublic;
			writes.Track($"wiki page {label} body", async () =>
			{
				if (await wiki.GetByIdAsync(id) is WikiPage now
					&& PackageWikiContent.NormalizeMarkdown(now.MarkdownSource) == content.Markdown)
				{
					await wiki.UpdateAsync(id, before.Markdown, editorDbref, $"Undo {step.Summary}");
				}
			});
		}

		if (before.Title != content.Title)
		{
			if (await wiki.SetTitleAsync(id, content.Title) is not WikiPage)
			{
				return new Error<string>($"Wiki page {label} could not be retitled '{content.Title}'.");
			}

			writes.Track($"wiki page {label} title", async () =>
			{
				if (await wiki.GetByIdAsync(id) is WikiPage now && now.Title == content.Title)
				{
					await wiki.SetTitleAsync(id, before.Title);
				}
			});
		}

		if (before.Published != content.Published || !before.Categories.SequenceEqual(content.Categories, StringComparer.Ordinal))
		{
			await wiki.SetMetadataAsync(id, content.Categories, content.Published);
			writes.Track($"wiki page {label} categories", async () =>
			{
				if (await wiki.GetByIdAsync(id) is WikiPage now && now.Published == content.Published
					&& now.Categories.Order(StringComparer.Ordinal).SequenceEqual(content.Categories, StringComparer.Ordinal))
				{
					await wiki.SetMetadataAsync(id, before.Categories, before.Published);
				}
			});
		}

		if (requiresChange && content.Requires.View.Count == 0)
		{
			await SetRequiresAsync();
		}

		if (membersChange && content.Members.Count == 0 && await SetMembersAsync() is { } madePublic)
		{
			return madePublic;
		}

		if (listedChange && content.Listed)
		{
			await SetListedAsync();
		}

		if (before.Pinned != content.Pinned && await PinAsync(writes, step.Change.Page, content.Pinned) && content.Pinned)
		{
			newlyPinned.Add(step.Change.Page);
		}

		return id;

		async Task SetRequiresAsync()
		{
			var target = WikiRuleTarget.ForPage(id);
			var previous = (await wiki.GetRequirementsAsync()).For(target);
			await wiki.SetRequirementsAsync(target, Required(content.Requires, previous), editorDbref);
			writes.Track($"wiki page {label} requirements", async () =>
				await wiki.SetRequirementsAsync(target, previous?.Required ?? new Dictionary<WikiAction, IReadOnlyList<string>>(), editorDbref));
		}

		// Read again at the write, under the same lock: a page staff listed or unlisted since the plan keeps what staff chose.
		async Task SetListedAsync()
		{
			var target = WikiRuleTarget.ForPage(id);
			var written = await memberChanges.RunAsync(async () =>
				(await wiki.GetRequirementsAsync()).For(target)?.IsListed == before.Listed
				&& await wiki.SetListedAsync(target, content.Listed, editorDbref) is None);
			if (!written) return;

			writes.Track($"wiki page {label} listed", async () => await memberChanges.RunAsync(async () =>
			{
				if ((await wiki.GetRequirementsAsync()).For(target)?.IsListed == content.Listed)
				{
					await wiki.SetListedAsync(target, before.Listed, editorDbref);
				}

				return true;
			}));
		}

		// Read again at the write, under the lock a reader's member change takes: a change staff made since the plan
		// read the page stays, with this version's own changes laid over it.
		async Task<Error<string>?> SetMembersAsync()
		{
			var target = WikiRuleTarget.ForPage(id);
			var (now, written, listedNow, saved) = await memberChanges.RunAsync(async () =>
			{
				var stored = (await wiki.GetRequirementsAsync()).For(target);
				var current = MemberEntries(stored?.Members ?? []);
				var merged = current.SequenceEqual(before.Members, StringComparer.Ordinal) ? content.Members : Rebase(before.Members, current, content.Members);
				return (current, merged, stored?.IsListed == true, await wiki.SetMembersAsync(target, WikiMembers(merged), editorDbref) is None);
			});
			if (!saved)
			{
				return new Error<string>($"Wiki page {label}: its members could not be saved.");
			}

			wasPublic = now.Count == 0;
			writes.Track($"wiki page {label} members", async () => await memberChanges.RunAsync(async () =>
			{
				// Making the page public again would show its readers the revision written for its members.
				if (now.Count == 0 && privateBodyWritten)
				{
					throw new InvalidOperationException("kept private, since its history holds the text written for its members");
				}

				if (MemberEntries((await wiki.GetRequirementsAsync()).For(target)?.Members ?? []).SequenceEqual(written, StringComparer.Ordinal))
				{
					await wiki.SetMembersAsync(target, WikiMembers(now), editorDbref);
					// Taking every member out dropped the listed flag with them; putting them back lists the page again.
					if (listedNow && written.Count == 0)
					{
						await wiki.SetListedAsync(target, true, editorDbref);
					}
				}

				return true;
			}));
			return null;
		}
	}

	/// <summary>
	/// Pins or unpins a category; undone only when it changed something. Undoing an unpin puts the category back in
	/// its place on the wiki home, not last, and leaves the other pins in the order they have by then.
	/// </summary>
	private async Task<bool> PinAsync(PackageWriteTransaction writes, string category, bool pinned)
	{
		var order = await wiki.GetPinnedCategoriesAsync();
		if (await wiki.SetCategoryPinnedAsync(category, pinned) is not true)
		{
			return false;
		}

		writes.Track($"wiki category {category} pin", async () =>
		{
			await wiki.SetCategoryPinnedAsync(category, !pinned);
			if (!pinned) await wiki.SetPinnedCategoryOrderAsync(WikiPinOrder.Restore(await wiki.GetPinnedCategoriesAsync(), order, category));
		});
		return true;
	}

	/// <summary>
	/// A page's requirement set as the wiki stores it: view is the wiki's read. An action the package does not
	/// speak to (create) keeps what the page already has.
	/// </summary>
	private static IReadOnlyDictionary<WikiAction, IReadOnlyList<string>> Required(PackageWikiRequires requires, WikiRequirementSet? current)
	{
		var result = new Dictionary<WikiAction, IReadOnlyList<string>>
		{
			[WikiAction.Read] = requires.View,
			[WikiAction.Edit] = requires.Edit,
			[WikiAction.Delete] = requires.Delete,
		};
		if (current?.For(WikiAction.Create) is { Count: > 0 } create)
		{
			result[WikiAction.Create] = create;
		}

		return result;
	}

	/// <summary>What the notes say about a step, or null when it did nothing worth saying.</summary>
	private static string? Note(PackageWikiStep step, PackageConflictDecision? decision, PackageWikiOutcome outcome)
	{
		var change = step.Change;
		var label = Label(change);
		return change.Action switch
		{
			PackageWikiAction.Create => $"Created wiki page {label}.",
			PackageWikiAction.Adopt => $"Adopted wiki page {label}: the game already had it as the package ships it.",
			PackageWikiAction.Update => $"Updated wiki page {label} ({step.Summary}).",
			PackageWikiAction.Release => change.Detail,
			PackageWikiAction.Conflict when outcome.Write is null && outcome.Baseline is null => $"Left wiki page {label} as the game has it; the package does not own it.",
			PackageWikiAction.Conflict when outcome.Write is null => $"Kept the game's wiki page {label}.",
			PackageWikiAction.Conflict => $"Wrote wiki page {label} ({(decision?.Resolution == PackageConflictResolution.UseCustom ? "edited merge" : step.Summary)}).",
			_ => null
		};
	}

	private static string Label(PackageWikiChange change)
		=> change.Namespace == "main" ? change.Page : $"{WikiHelpers.CategoryLabel(change.Namespace)}:{change.Page}";
}

/// <summary>What applying one wiki step came to: a page to delete after the commit, nothing more, or a failure.</summary>
public union PackageWikiStepResult(PackageWikiDeletion, None, Error<string>);
