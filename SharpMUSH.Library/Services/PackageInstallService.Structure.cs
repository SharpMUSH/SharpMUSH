using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Packages;


namespace SharpMUSH.Library.Services;

/// <summary>Object structure application: flags, powers, locks, and attribute flags.</summary>
public partial class PackageInstallService
{
	/// <summary>Synthetic decision-attribute namespacing a lock conflict so it cannot collide with a real attribute name.</summary>
	private static string LockDecisionAttribute(string lockType) => $"@LOCK`{lockType}";

	/// <summary>The resolved structure a package declares on one object — the baseline it writes on apply.</summary>
	private static PackageStructureBaseline? BuildResolvedStructure(PackageObjectSpec spec, Func<PackageRef, string?> resolve,
		string staffLevelSet)
	{
		// Canonical keys, matching the plan and the live object — see PackagePlanService.
		var locks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var (lockType, raw) in LockNames.Fold(spec.Locks))
		{
			locks[lockType] = PackageRefSubstitution.Substitute(raw, resolve, out _);
		}

		var attributeFlags = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
		foreach (var (attrName, attrSpec) in spec.Attributes.Where(attribute => attribute.Value.Flags.Count > 0))
		{
			attributeFlags[attrName] = attrSpec.Flags;
		}

		var objectFlags = PackageStructureRoles.Split(spec.Flags).Flags;
		var roles = PackageStructureRoles.Declared(spec, staffLevelSet);
		var name = spec.IsAttach ? null : PrimaryName(spec.Name);
		if (name is null && objectFlags.Count == 0 && roles.Count == 0 && spec.Powers.Count == 0 && locks.Count == 0 && attributeFlags.Count == 0)
		{
			return null;
		}

		return new PackageStructureBaseline(objectFlags, spec.Powers, locks, attributeFlags)
		{
			Roles = roles,
			Privilege = spec.Privilege,
			Name = name
		};
	}

	private async Task<string?> ApplyStructureChangeAsync(
		PackageWriteTransaction writes, PackageStructureChange change, string objid,
		Dictionary<string, PackageConflictDecision> decisions, List<string> notes, CancellationToken cancellationToken)
	{
		var node = await GetKnownAsync(objid, cancellationToken);
		if (node is null)
		{
			return $"Internal error: object {objid} for structure '{change.Element}' vanished during apply.";
		}

		if (change.Kind == PackageStructureKind.Lock)
		{
			return await ApplyLockChangeAsync(writes, node, change, decisions, cancellationToken);
		}

		if (change.Action is not (PackageStructureAction.Add or PackageStructureAction.Remove))
		{
			return null;
		}

		var add = change.Action == PackageStructureAction.Add;
		switch (change.Kind)
		{
			case PackageStructureKind.ObjectFlag:
				var flag = await flags.GetObjectFlagAsync(change.Element.ToUpperInvariant(), cancellationToken)
					?? await flags.GetObjectFlagAsync(change.Element, cancellationToken);
				if (flag is null)
				{
					notes.Add($"{change.TargetRef}: unknown flag '{change.Element}' skipped.");
				}
				else if (add)
				{
					await writes.SetFlagAsync(node, flag, cancellationToken);
				}
				else
				{
					await writes.UnsetFlagAsync(node, flag, cancellationToken);
				}

				return null;

			case PackageStructureKind.ObjectPower:
				var power = await flags.GetPowerAsync(change.Element.ToUpperInvariant(), cancellationToken)
					?? await flags.GetPowerAsync(change.Element, cancellationToken);
				if (power is null)
				{
					notes.Add($"{change.TargetRef}: unknown power '{change.Element}' skipped.");
				}
				else if (add)
				{
					await writes.SetPowerAsync(node, power, cancellationToken);
				}
				else
				{
					await writes.UnsetPowerAsync(node, power, cancellationToken);
				}

				return null;

			case PackageStructureKind.AttributeFlag:
				var attributeFlag = await attributeStore.GetAttributeFlagAsync(change.Element.ToUpperInvariant(), cancellationToken)
					?? await attributeStore.GetAttributeFlagAsync(change.Element, cancellationToken);
				var path = await StoredPathAsync(node.Object().DBRef, change.Attribute!, cancellationToken);
				if (attributeFlag is null)
				{
					notes.Add($"{change.TargetRef}/{change.Attribute}: unknown attribute flag '{change.Element}' skipped.");
				}
				// Only flag an attribute that exists after apply: a flag the package adds to an
				// attribute the admin deleted locally has nothing to land on.
				else if (add && !await writes.SetAttributeFlagAsync(node.Object().DBRef, path, attributeFlag, cancellationToken))
				{
					notes.Add($"{change.TargetRef}/{change.Attribute}: flag '{change.Element}' skipped (attribute not present).");
				}
				else if (!add)
				{
					await writes.UnsetAttributeFlagAsync(node.Object().DBRef, path, attributeFlag, cancellationToken);
				}

				return null;

			case PackageStructureKind.ObjectRole:
				return await ApplyRoleChangeAsync(writes, node, change, add, notes, cancellationToken);

			default:
				return null;
		}
	}

	/// <summary>
	/// <paramref name="resolved"/> without the roles the game lacks, which applying skipped: kept out of the baseline, a
	/// later apply sees such a role as new and gives it once the game has it.
	/// </summary>
	private async Task<PackageStructureBaseline> WithRolesTheGameHasAsync(PackageStructureBaseline resolved,
		CancellationToken cancellationToken)
	{
		if (resolved.Roles.All(role => RoleFlags.ForRole(role) is not null))
		{
			return resolved;
		}

		var known = (await Roles.GetRolesAsync(cancellationToken)).Select(role => role.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
		return resolved with { Roles = [.. resolved.Roles.Where(role => RoleFlags.ForRole(role) is not null || known.Contains(role))] };
	}

	/// <summary>
	/// Gives or takes a role. WIZARD and ROYALTY are written as their flags, as <c>@set</c> writes them; any other role
	/// the game lacks (a RhostMUSH level on a game that has not made it) is skipped with a note.
	/// </summary>
	private async Task<string?> ApplyRoleChangeAsync(PackageWriteTransaction writes, AnySharpObject node,
		PackageStructureChange change, bool add, List<string> notes, CancellationToken cancellationToken)
	{
		if (RoleFlags.ForRole(change.Element) is { } roleFlag)
		{
			if (await flags.GetObjectFlagAsync(roleFlag.Name, cancellationToken) is not { } flag)
			{
				notes.Add($"{change.TargetRef}: unknown flag '{roleFlag.Name}' skipped.");
			}
			else if (add)
			{
				await writes.SetFlagAsync(node, flag, cancellationToken);
			}
			else
			{
				await writes.UnsetFlagAsync(node, flag, cancellationToken);
			}

			return null;
		}

		if (add && !(await Roles.GetRolesAsync(cancellationToken)).Any(role => string.Equals(role.Slug, change.Element, StringComparison.OrdinalIgnoreCase)))
		{
			notes.Add($"{change.TargetRef}: role '{change.Element}' skipped (the game has no such role).");
			return null;
		}

		if (add)
		{
			await writes.SetRoleAsync(node, change.Element, cancellationToken);
		}
		else
		{
			await writes.UnsetRoleAsync(node, change.Element, cancellationToken);
		}

		return null;
	}

	private async Task<string?> ApplyLockChangeAsync(
		PackageWriteTransaction writes, AnySharpObject node, PackageStructureChange change,
		Dictionary<string, PackageConflictDecision> decisions, CancellationToken cancellationToken)
	{
		async Task<string?> SetAsync(string value)
		{
			var name = Enum.TryParse<LockType>(LockNames.Canonical(change.Element), true, out _) ? change.Element : $"user:{change.Element}";
			return await writes.SetLockAsync(node, name, value, cancellationToken) is Error<string> error ? error.Value : null;
		}
		async Task<string?> RemoveAsync() =>
			await writes.UnsetLockAsync(node, change.Element, cancellationToken) is Error<string> error ? error.Value : null;

		switch (change.Action)
		{
			case PackageStructureAction.Add:
				return await SetAsync(change.NewValue ?? "");

			case PackageStructureAction.Remove:
				return await RemoveAsync();

			case PackageStructureAction.Conflict:
				{
					var decision = decisions[DecisionKey(change.TargetRef, LockDecisionAttribute(change.Element))];
					switch (decision.Resolution)
					{
						case PackageConflictResolution.TakeTheirs when change.Conflict == PackageConflictKind.ModifyDelete:
							return await RemoveAsync();
						case PackageConflictResolution.TakeTheirs:
							return await SetAsync(change.NewValue ?? "");
						case PackageConflictResolution.UseCustom when decision.CustomValue is not null:
							return await SetAsync(decision.CustomValue);
						case PackageConflictResolution.UseCustom:
							return CustomValueMissing($"Lock conflict {change.TargetRef}/{change.Element}");
						default: // KeepMine — leave the live lock untouched.
							return null;
					}
				}

			default: // Adopt / NoChange / KeepLocal / RemoveBaseline — no write.
				return null;
		}
	}
}
