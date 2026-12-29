using System.Buffers;
using System.Globalization;
using System.Text;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Maps;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Library.Services;

/// <summary>
/// Serializes a <see cref="PackageManifest"/> back to <c>package.yaml</c>. The inverse of
/// <see cref="IPackageManifestService.ParseManifest"/>: every field the reader understands is
/// emitted here, and <c>PackageManifestWriterTests</c> round-trips a manifest that exercises all
/// of them.
/// </summary>
/// <remarks>
/// <para>
/// This exists so the schema is described once. Authoring used to emit the schema by hand into a
/// <c>StringBuilder</c>, and that copy knew about a strict subset of what the reader reads —
/// powers, locks, attribute flags, attach targets, locations and destinations all went in one side
/// and never came out the other. A field added to the reader is now a compile error here, not a
/// silent omission at export time.
/// </para>
/// <para>
/// The output is shaped to look like the hand-written manifests it sits beside: plain scalars
/// wherever one reads back as the same string, single quotes only where it would not, and literal
/// block scalars for attribute values so MUSHcode stays diffable and cannot be re-typed by the
/// YAML parser.
/// </para>
/// </remarks>
public static class PackageManifestWriter
{
	public static string Write(PackageManifest manifest)
	{
		ArgumentNullException.ThrowIfNull(manifest);
		var landingIssues = PackageManifestService.ValidateWikiLandingPage(manifest);
		if (landingIssues.Count > 0)
		{
			throw new ArgumentException(string.Join(" ", landingIssues.Select(issue => issue.Message)), nameof(manifest));
		}

		var yaml = new StringBuilder();
		WriteHeader(yaml, manifest);
		WriteRelations(yaml, "depends", manifest.Dependencies, withSource: true);
		WriteRelations(yaml, "conflicts", manifest.Conflicts, withSource: false);
		WriteConfigure(yaml, manifest.Configure);
		WriteDeclarations(yaml, manifest.Declared);
		WriteSettings(yaml, manifest.Settings ?? []);
		WriteAttributeEntries(yaml, manifest.Declared.AttributeEntries);
		WriteWikiProperties(yaml, manifest.Declared.WikiFactProperties);
		WritePreferences(yaml, manifest.PreferenceGroups);
		WriteWiki(yaml, manifest.WikiPages);
		WriteSlots(yaml, manifest.DeclaredSlots);
		WriteContributions(yaml, manifest.Contributions);
		WriteMapEffects(yaml, manifest.PackagedMapEffects);
		if (manifest.PinOrder is { Count: > 0 } pinOrder)
		{
			yaml.AppendLine();
			yaml.Append("pin_order: ").AppendLine(Flow(pinOrder));
		}

		if (manifest.WikiImages is { Count: > 0 } images)
		{
			yaml.AppendLine();
			yaml.AppendLine("images:");
			foreach (var image in images)
			{
				yaml.Append("  - ").AppendLine(image.File);
			}
		}

		foreach (var (key, global) in new[] { ("styles", false), ("global_styles", true) })
		{
			if (manifest.StyleFiles.Where(style => style.Global == global).ToList() is { Count: > 0 } styles)
			{
				yaml.AppendLine();
				yaml.Append(key).AppendLine(":");
				foreach (var style in styles)
				{
					yaml.Append("  - ").AppendLine(style.File);
				}
			}
		}

		switch (manifest.Kind)
		{
			case PackageKind.Application when manifest.Application is { } application:
				WriteApplication(yaml, application);
				break;
			case PackageKind.Ui when manifest.Binary is { } uiBinary:
				WriteBinaries(yaml, uiBinary);
				break;
			case PackageKind.Plugin when manifest.Binary is { } binary:
				WriteBinaries(yaml, binary);
				break;
			// A content pack is its wiki pages or its kinds of map effect alone, and reads back without an objects: block.
			case PackageKind.Softcode when manifest.Objects.Count == 0 && manifest.WikiPages.Count + manifest.PackagedMapEffects.Count > 0:
				break;
			// A wiki package owns no objects.
			case PackageKind.Wiki:
				break;
			default:
				WriteObjects(yaml, manifest.Objects);
				break;
		}

		return yaml.ToString();
	}

	private static void WriteHeader(StringBuilder yaml, PackageManifest manifest)
	{
		// Quoted when a reader that types scalars would read it as a different number: 1.10 is not 1.1.
		var format = manifest.Format.ToString();
		yaml.Append("format: ").AppendLine(format.EndsWith('0') && format.Contains('.') ? $"\"{format}\"" : format);
		yaml.Append("package: ").AppendLine(Scalar(manifest.Name));
		AppendOptional(yaml, "title", manifest.Title);
		yaml.Append("version: ").AppendLine(Scalar(manifest.Version.ToString()));

		if (manifest.Kind != PackageKind.Softcode)
		{
			yaml.Append("kind: ").AppendLine(PackageKindNames.Text(manifest.Kind));
		}

		if (manifest.Authors.Count > 0)
		{
			yaml.Append("authors: ").AppendLine(Flow(manifest.Authors));
		}

		yaml.Append("description: ").AppendLine(Scalar(manifest.Description));

		AppendOptional(yaml, "license", manifest.License);
		AppendOptional(yaml, "homepage", manifest.Homepage);

		if (manifest.Keywords.Count > 0)
		{
			yaml.Append("keywords: ").AppendLine(Flow(manifest.Keywords));
		}

		AppendOptional(yaml, "category", manifest.Category);
		AppendOptional(yaml, "subcategory", manifest.Subcategory);
		if (manifest.Bridge)
		{
			yaml.AppendLine("bridge: true");
		}

		AppendOptional(yaml, "wiki_collection_name", manifest.WikiCollectionName);
		if (manifest.WikiLandingPage is { } landing)
		{
			yaml.Append("wiki_landing_page: ").AppendLine(Quoted(landing.Label));
		}

		AppendOptional(yaml, "convention_prefix", manifest.ConventionPrefix);

		if (manifest.RequiresServer is { } requiresServer)
		{
			yaml.Append("requires_server: ").AppendLine(Scalar(requiresServer.ToString()));
		}

		AppendOptional(yaml, "verified_server", manifest.VerifiedServer?.ToString());
		AppendOptional(yaml, "maximum_server", manifest.MaximumServer?.ToString());
		if (manifest.RequiredPlugins.Count > 0)
		{
			yaml.Append("plugins: ").AppendLine(Flow(manifest.RequiredPlugins));
		}

		AppendOptional(yaml, "replaces", manifest.Replaces);
		AppendOptional(yaml, "locale", manifest.Locale);
	}

	private static void WriteRelations(
		StringBuilder yaml, string field, IReadOnlyList<PackageDependencySpec> relations, bool withSource)
	{
		if (relations.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.Append(field).AppendLine(":");
		foreach (var relation in relations)
		{
			var source = withSource ? relation.Source : null;

			// The bare-id shorthand only survives a round-trip when there is nothing else to say.
			if (relation.Constraint.Clauses.Count == 0 && source is null)
			{
				yaml.Append("  - ").AppendLine(Scalar(relation.PackageId));
				continue;
			}

			yaml.Append("  - package: ").AppendLine(Scalar(relation.PackageId));
			if (relation.Constraint.Clauses.Count > 0)
			{
				yaml.Append("    version: ").AppendLine(Scalar(relation.Constraint.ToString()));
			}

			if (source is null)
			{
				continue;
			}

			yaml.AppendLine("    source:");
			yaml.Append("      repo: ").AppendLine(Scalar(source.Repo));
			AppendOptional(yaml, "path", source.Path, "      ");
			AppendOptional(yaml, "branch", source.Branch, "      ");
		}
	}

	private static void WriteConfigure(StringBuilder yaml, IReadOnlyDictionary<string, PackageConfigureSpec> configure)
	{
		if (configure.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("configure:");
		foreach (var spec in configure.Values.OrderBy(c => c.Key, StringComparer.Ordinal))
		{
			yaml.Append("  ").Append(spec.Key).AppendLine(":");
			yaml.Append("    label: ").AppendLine(Scalar(spec.Label));
			yaml.Append("    type: ").AppendLine(spec.Type.ToString().ToLowerInvariant());
			AppendOptional(yaml, "default", spec.Default, "    ");
		}
	}

	private static void WriteDeclarations(StringBuilder yaml, PackageDeclarations declared)
	{
		if (declared.RoleCategories.Count > 0 || declared.PermissionCategories.Count > 0)
		{
			yaml.AppendLine();
			yaml.AppendLine("categories:");
			WriteCategories(yaml, "roles", declared.RoleCategories);
			WriteCategories(yaml, "permissions", declared.PermissionCategories);
		}

		if (declared.Permissions.Count > 0)
		{
			yaml.AppendLine();
			yaml.AppendLine("permissions:");
			foreach (var permission in declared.Permissions)
			{
				yaml.Append("  - name: ").AppendLine(Scalar(permission.Name));
				yaml.Append("    category: ").AppendLine(Scalar(permission.Category));
				AppendOptional(yaml, "description", permission.Description, "    ");
			}
		}

		if (declared.Roles.Count > 0)
		{
			yaml.AppendLine();
			yaml.AppendLine("roles:");
			foreach (var role in declared.Roles)
			{
				yaml.Append("  - slug: ").AppendLine(Scalar(role.Slug));
				yaml.Append("    name: ").AppendLine(Scalar(role.Name));
				yaml.Append("    category: ").AppendLine(Scalar(role.Category));
				AppendOptional(yaml, "color", role.Color, "    ");
				yaml.Append("    priority: ").AppendLine(role.Priority.ToString(CultureInfo.InvariantCulture));
				if (role.Permissions.Count > 0)
				{
					yaml.AppendLine("    permissions:");
					foreach (var (scope, state) in role.Permissions.OrderBy(p => p.Key, StringComparer.Ordinal))
					{
						yaml.Append("      ").Append(Scalar(scope)).Append(": ").AppendLine(state.ToString().ToLowerInvariant());
					}
				}
			}
		}

		if (declared.RoleGrants.Count > 0)
		{
			yaml.AppendLine();
			yaml.AppendLine("grants:");
			foreach (var role in declared.RoleGrants.GroupBy(g => g.Role, StringComparer.Ordinal))
			{
				yaml.Append("  ").Append(Scalar(role.Key)).Append(": [")
					.Append(string.Join(", ", role.Select(g => Scalar(g.Permission)))).AppendLine("]");
			}
		}
	}

	private static void WriteSettings(StringBuilder yaml, IReadOnlyList<PackageSettingSpec> settings)
	{
		if (settings.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("settings:");
		foreach (var setting in settings)
		{
			// Quoted always: an unquoted yes, 40 or #12 would come back as a bool, a number or a comment.
			yaml.Append("  ").Append(setting.Option).Append(": ").AppendLine(Quoted(setting.Value));
		}
	}

	private static void WriteAttributeEntries(StringBuilder yaml, IReadOnlyList<PackageAttributeEntrySpec> entries)
	{
		if (entries.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("attributes:");
		foreach (var entry in entries)
		{
			yaml.Append("  ").Append(Scalar(entry.Name)).Append(':');
			if (entry.Flags.Count == 0 && entry.Limit is null && entry.Enum is null && !entry.Retroactive && entry.Index is null && entry.Watch is null && !entry.Objids)
			{
				yaml.AppendLine(" {}");
				continue;
			}

			yaml.AppendLine();
			if (entry.Flags.Count > 0)
			{
				yaml.Append("    flags: ").AppendLine(Flow(entry.Flags));
			}

			if (entry.Limit is { } limit)
			{
				// Quoted always: a regular expression is full of characters YAML would read otherwise.
				yaml.Append("    limit: ").AppendLine(Quoted(limit));
			}

			if (entry.Enum is { } choices)
			{
				yaml.Append("    enum: ").AppendLine(Flow(choices));
				if (entry.EnumDelimiter != ' ')
				{
					yaml.Append("    delimiter: ").AppendLine(Quoted(entry.EnumDelimiter.ToString()));
				}
			}

			if (entry.Retroactive)
			{
				yaml.AppendLine("    retroactive: true");
			}

			if (entry.Index is { } index)
			{
				// Quoted: a split delimiter may be a character YAML would read otherwise.
				yaml.Append("    index: ").AppendLine(index.Words.Length == 0 ? "true" : Quoted(index.Words));
			}

			if (entry.Watch is { } watch)
			{
				// The default pattern reads back from true; any other is quoted, for its backticks and wildcards.
				yaml.Append("    watch: ").AppendLine(watch == AttributeWatch.DefaultPattern(entry.Name) ? "true" : Quoted(watch));
			}

			if (entry.Objids)
			{
				yaml.AppendLine("    objids: true");
			}
		}
	}

	private static void WriteWikiProperties(StringBuilder yaml, IReadOnlyList<PackageWikiPropertySpec> properties)
	{
		if (properties.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("wiki_properties:");
		foreach (var property in properties)
		{
			yaml.Append("  ").Append(Scalar(property.Id)).AppendLine(":");
			yaml.Append("    type: ").AppendLine(property.Type);
			if (property.Multiple)
			{
				yaml.AppendLine("    multiple: true");
			}

			if (property.Values.Count > 0)
			{
				yaml.Append("    values: ").AppendLine(Flow(property.Values));
			}

			if (property.Label.Length > 0)
			{
				yaml.Append("    label: ").AppendLine(Scalar(property.Label));
			}

			if (property.Description.Length > 0)
			{
				yaml.Append("    description: ").AppendLine(Scalar(property.Description));
			}
		}
	}

	private static void WritePreferences(StringBuilder yaml, IReadOnlyList<PackagePreferenceGroupSpec> groups)
	{
		if (groups.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("preferences:");
		foreach (var group in groups)
		{
			yaml.Append("  ").Append(group.Name).AppendLine(":");
			yaml.Append("    scope: ").AppendLine(Preferences.ScopeName(group.Scope));
			if (group.Label.Length > 0)
			{
				yaml.Append("    label: ").AppendLine(Scalar(group.Label));
			}

			if (group.Description.Length > 0)
			{
				yaml.Append("    description: ").AppendLine(Scalar(group.Description));
			}

			yaml.AppendLine("    keys:");
			foreach (var key in group.Keys)
			{
				yaml.Append("      ").Append(key.Key).AppendLine(":");
				yaml.Append("        type: ").AppendLine(Preferences.TypeName(key.Type));
				if (key.Default is { } value)
				{
					// Quoted: a default such as 1, true or {"a":1} must read back as the same text.
					yaml.Append("        default: ").AppendLine(Quoted(value));
				}

				if (key.Values.Count > 0)
				{
					yaml.Append("        values: [").Append(string.Join(", ", key.Values.Select(Quoted))).AppendLine("]");
				}

				if (key.Min is { } min)
				{
					yaml.Append("        min: ").AppendLine(Preferences.Format(min));
				}

				if (key.Max is { } max)
				{
					yaml.Append("        max: ").AppendLine(Preferences.Format(max));
				}

				if (key.MaxLength != Preferences.DefaultMaxLength)
				{
					yaml.Append("        max_length: ").AppendLine(key.MaxLength.ToString(CultureInfo.InvariantCulture));
				}

				if (key.Version != 1)
				{
					yaml.Append("        version: ").AppendLine(key.Version.ToString(CultureInfo.InvariantCulture));
				}

				if (key.Label.Length > 0)
				{
					yaml.Append("        label: ").AppendLine(Scalar(key.Label));
				}

				if (key.Description.Length > 0)
				{
					yaml.Append("        description: ").AppendLine(Scalar(key.Description));
				}
			}
		}
	}

	private static void WriteWiki(StringBuilder yaml, IReadOnlyList<PackageWikiPageSpec> pages)
	{
		if (pages.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("wiki:");
		foreach (var page in pages)
		{
			// namespace:slug is a plain scalar: a slug has no space, '#' or second colon.
			yaml.Append("  - page: ").AppendLine(page.Label);

			yaml.Append("    title: ").AppendLine(Scalar(page.Title));
			if (page.Categories.Count > 0)
			{
				yaml.Append("    categories: ").AppendLine(Flow(page.Categories));
			}

			if (!page.Published)
			{
				yaml.AppendLine("    published: false");
			}

			if (page.Pin)
			{
				yaml.AppendLine("    pin: true");
			}

			if (!page.Requires.IsEmpty)
			{
				yaml.AppendLine("    requires:");
				AppendRequires(yaml, "view", page.Requires.View);
				AppendRequires(yaml, "edit", page.Requires.Edit);
				AppendRequires(yaml, "delete", page.Requires.Delete);
			}

			if (page.Private is { } isPrivate)
			{
				yaml.AppendLine("    private:");
				yaml.Append("      lead: ").AppendLine(Scalar(isPrivate.Lead));
				if (isPrivate.Listed)
				{
					yaml.AppendLine("      listed: true");
				}
				if (isPrivate.Members.Count > 0)
				{
					yaml.AppendLine("      members:");
					foreach (var member in isPrivate.Members)
					{
						yaml.Append("        - ").AppendLine(Scalar(member));
					}
				}
			}

			// A page whose body was read from its file is written back as that file, which is where it lives.
			if (page.File is { } file)
			{
				yaml.Append("    file: ").AppendLine(Scalar(file));
			}
			else
			{
				AppendValue(yaml, "markdown", page.Markdown ?? "", "    ");
			}
		}
	}

	private static void WriteSlots(StringBuilder yaml, IReadOnlyList<PackageSlotSpec> slots)
	{
		if (slots.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("slots:");
		foreach (var slot in slots)
		{
			yaml.Append("  - name: ").AppendLine(Scalar(slot.Name));
			yaml.Append("    kind: ").AppendLine(slot.Kind.ToString().ToLowerInvariant());
			yaml.Append("    since: ").AppendLine(Quoted(slot.Since.ToString()));
			AppendOptional(yaml, "accepts", slot.KeptByServer ? "attribute" : null, "    ");
			AppendOptional(yaml, "object", slot.Ref, "    ");
			AppendOptional(yaml, "attribute", slot.Attribute, "    ");
			AppendOptional(yaml, "interface", slot.Interface, "    ");
			if (slot.Limit is { } limit)
			{
				yaml.Append("    limit: ").AppendLine(limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
			}

			yaml.Append("    description: ").AppendLine(Scalar(slot.Description));
		}
	}

	private static void WriteContributions(StringBuilder yaml, IReadOnlyList<PackageContributionSpec> contributions)
	{
		if (contributions.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("contributes:");
		foreach (var contribution in contributions)
		{
			yaml.Append("  - slot: ").AppendLine(Scalar(contribution.Slot));
			AppendOptional(yaml, "object", contribution.Ref, "    ");
			AppendOptional(yaml, "attribute", contribution.Attribute, "    ");
			AppendOptional(yaml, "type", contribution.TypeName, "    ");
		}
	}

	/// <summary>Each kind as the JSON it is stored as, which is YAML as well: only what is not as it would be anyway.</summary>
	private static void WriteMapEffects(StringBuilder yaml, IReadOnlyList<MapEffectKind> kinds)
	{
		if (kinds.Count == 0)
		{
			return;
		}

		yaml.AppendLine();
		yaml.AppendLine("map_effects:");
		foreach (var kind in kinds)
		{
			yaml.Append("  - ").AppendLine(MapEffectKindJson.Write(kind, pictures: false).ToJsonString());
		}
	}

	private static void AppendRequires(StringBuilder yaml, string action, IReadOnlyList<string> scopes)
	{
		if (scopes.Count > 0)
		{
			yaml.Append("      ").Append(action).Append(": ").AppendLine(Flow(scopes));
		}
	}

	private static void WriteCategories(StringBuilder yaml, string list, IReadOnlyList<PackageCategorySpec> categories)
	{
		if (categories.Count == 0)
		{
			return;
		}

		yaml.Append("  ").Append(list).AppendLine(":");
		foreach (var category in categories)
		{
			yaml.Append("    - name: ").AppendLine(Scalar(category.Name));
			yaml.Append("      description: ").AppendLine(Scalar(category.Description));
		}
	}

	private static void WriteApplication(StringBuilder yaml, PackageApplicationSpec application)
	{
		yaml.AppendLine();
		yaml.AppendLine("application:");
		yaml.Append("  slug: ").AppendLine(Scalar(application.Slug));
		yaml.Append("  display_name: ").AppendLine(Scalar(application.DisplayName));
		AppendOptional(yaml, "icon", application.Icon, "  ");
		yaml.Append("  type: ").AppendLine(application.Kind.ToString().ToLowerInvariant());
		yaml.Append("  schema_url: ").AppendLine(Scalar(application.SchemaUrl));
		AppendOptional(yaml, "data_url", application.DataUrl, "  ");
		AppendOptional(yaml, "submit_route", application.SubmitRoute, "  ");
		yaml.Append("  minimum_role: ").AppendLine(Scalar(application.MinimumRole));
		AppendOptional(yaml, "nav_placement", application.NavPlacement, "  ");
		AppendOptional(yaml, "scope", application.Scope, "  ");
		AppendOptional(yaml, "oob_package", application.OobPackage, "  ");
		AppendOptional(yaml, "permission", application.Permission, "  ");
		AppendOptional(yaml, "nav_url", application.NavUrl, "  ");
		AppendOptional(yaml, "unread_url", application.UnreadUrl, "  ");
		if (application.ConfigurationTile is { } tile)
		{
			yaml.AppendLine("  configuration_tile:");
			yaml.Append("    id: ").AppendLine(Scalar(tile.Id));
			yaml.Append("    title: ").AppendLine(Scalar(tile.Title));
			yaml.Append("    description: ").AppendLine(Scalar(tile.Description));
			AppendOptional(yaml, "icon", tile.Icon, "    ");
			yaml.Append("    route: ").AppendLine(Scalar(tile.Route));
			yaml.Append("    permission: ").AppendLine(Scalar(tile.Permission));
			if (tile.Options is { Count: > 0 } options)
			{
				yaml.AppendLine("    options:");
				foreach (var option in options)
				{
					yaml.Append("      - key: ").AppendLine(Scalar(option.Key));
					yaml.Append("        label: ").AppendLine(Scalar(option.Label));
					yaml.Append("        description: ").AppendLine(Scalar(option.Description));
					if (option.Aliases is { Count: > 0 }) yaml.Append("        aliases: ").AppendLine(Flow(option.Aliases));
					AppendOptional(yaml, "permission", option.Permission, "        ");
					AppendOptional(yaml, "route", option.Route, "        ");
					if (option.RequiresRestart) yaml.AppendLine("        requires_restart: true");
					AppendOptional(yaml, "read_only_reason", option.ReadOnlyReason, "        ");
					AppendOptional(yaml, "label_resource_key", option.LabelResourceKey, "        ");
					AppendOptional(yaml, "description_resource_key", option.DescriptionResourceKey, "        ");
				}
			}
		}

		if (application.Zones.Count > 0)
		{
			yaml.Append("  zones: ").AppendLine(Flow(application.Zones));
		}

		yaml.Append("  order: ").AppendLine(application.Order.ToString(CultureInfo.InvariantCulture));
	}

	private static void WriteBinaries(StringBuilder yaml, PackageBinarySpec binary)
	{
		yaml.AppendLine();
		yaml.AppendLine("binaries:");
		yaml.Append("  min_server_version: ").AppendLine(Scalar(binary.MinServerVersion.ToString()));
		yaml.AppendLine("  files:");
		foreach (var file in binary.Files)
		{
			yaml.Append("    - file: ").AppendLine(Scalar(file.FileName));
			yaml.Append("      sha256: ").AppendLine(Scalar(file.Sha256));
		}
	}

	private static void WriteObjects(StringBuilder yaml, IReadOnlyList<PackageObjectSpec> objects)
	{
		yaml.AppendLine();
		yaml.AppendLine("objects:");
		foreach (var obj in objects)
		{
			yaml.Append("  - ref: ").AppendLine(Scalar(obj.Ref));

			// Attach mode carries a target, the target's limit and attributes only; every creation key is
			// rejected by the reader, so emitting one here would produce a manifest we cannot read back.
			if (obj.Target is { } target)
			{
				yaml.Append("    target: ").AppendLine(Scalar(target.ToString()));
				WriteFunctionInvocationLimit(yaml, obj);
				WriteAttributes(yaml, WithoutLiveWire(obj.Attributes));
				continue;
			}

			yaml.Append("    type: ").AppendLine(obj.Type.ToString().ToLowerInvariant());
			yaml.Append("    name: ").AppendLine(Scalar(obj.Name));
			AppendRef(yaml, "parent", obj.Parent);
			AppendRef(yaml, "location", obj.Location);
			AppendRef(yaml, "destination", obj.Destination);

			if (obj.PreviousRefs.Count > 0)
			{
				yaml.Append("    previous_refs: ").AppendLine(Flow(obj.PreviousRefs));
			}

			if (obj.Flags.Count > 0)
			{
				yaml.Append("    flags: ").AppendLine(Flow(obj.Flags));
			}

			if (obj.Powers.Count > 0)
			{
				yaml.Append("    powers: ").AppendLine(Flow(obj.Powers));
			}

			if (obj.Locks.Count > 0)
			{
				yaml.AppendLine("    locks:");
				foreach (var (type, value) in obj.Locks.OrderBy(l => l.Key, StringComparer.OrdinalIgnoreCase))
				{
					yaml.Append("      ").Append(type).Append(": ").AppendLine(Scalar(value));
				}
			}

			WriteFunctionInvocationLimit(yaml, obj);
			WriteAttributes(yaml, WithoutLiveWire(obj.Attributes));
		}
	}

	/// <summary>The engine's own limit attribute, written back as function_invocation_limit:, never as an attribute.</summary>
	private static void WriteFunctionInvocationLimit(StringBuilder yaml, PackageObjectSpec obj)
	{
		if (obj.Attributes.TryGetValue(LiveWire.AttributeName, out var wire)
			&& LiveWire.Parse(wire.Value) is { Limit: > 0 } limit)
		{
			yaml.Append("    ").Append(PackageManifestService.FunctionInvocationLimitKey).Append(": ")
				.AppendLine(limit.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
		}
	}

	private static IReadOnlyDictionary<string, PackageAttributeSpec> WithoutLiveWire(
		IReadOnlyDictionary<string, PackageAttributeSpec> attributes)
		=> attributes.Keys.Any(name => name.Equals(LiveWire.AttributeName, StringComparison.OrdinalIgnoreCase))
			? attributes.Where(a => !a.Key.Equals(LiveWire.AttributeName, StringComparison.OrdinalIgnoreCase))
				.ToDictionary(a => a.Key, a => a.Value, StringComparer.OrdinalIgnoreCase)
			: attributes;

	private static void WriteAttributes(StringBuilder yaml, IReadOnlyDictionary<string, PackageAttributeSpec> attributes)
	{
		if (attributes.Count == 0)
		{
			return;
		}

		yaml.AppendLine("    attributes:");
		foreach (var (name, spec) in attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
		{
			// Attribute names come off live objects and the store does not constrain them, so the
			// reader accepts any non-whitespace name. A bare key that leads with a YAML indicator,
			// or carries a colon, is not the name that went in.
			yaml.Append("      ").Append(Scalar(name)).AppendLine(":");
			AppendValue(yaml, "value", spec.Value, "        ");
			if (spec.Flags.Count > 0)
			{
				yaml.Append("        flags: ").AppendLine(Flow(spec.Flags));
			}
		}
	}

	private static void AppendRef(StringBuilder yaml, string key, PackageRef? value)
	{
		if (value is not null)
		{
			yaml.Append("    ").Append(key).Append(": ").AppendLine(Scalar(value.ToString()));
		}
	}

	private static void AppendOptional(StringBuilder yaml, string key, string? value, string indent = "")
	{
		if (value is not null)
		{
			yaml.Append(indent).Append(key).Append(": ").AppendLine(Scalar(value));
		}
	}

	/// <summary>
	/// Writes an attribute value or a page's Markdown under <paramref name="key"/>. MUSHcode rides in a literal
	/// block scalar so diffs stay readable and nothing inside it can be re-typed by the YAML parser — a block scalar is always a string, so
	/// <c>12345</c> and <c>true</c> come back as text without any quoting of their own.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A block scalar cannot carry a value that is empty or whose first or last character is
	/// whitespace: YamlDotNet has no non-blank line to anchor the indentation on and rejects the
	/// manifest outright ("extra spaces in first line"), and leading whitespace would be silently
	/// lost.
	/// </para>
	/// <para>
	/// Those fall back on quoting, and which quote matters. A single-quoted scalar preserves
	/// whitespace but FOLDS physical line breaks into spaces, so a padded multi-line value written
	/// that way parses cleanly and comes back as different MUSHcode. Only a double-quoted scalar,
	/// where the break is an explicit <c>\n</c> escape, carries both.
	/// </para>
	/// </remarks>
	private static void AppendValue(StringBuilder yaml, string key, string value, string indent)
	{
		var normalized = value.Replace("\r\n", "\n");

		// One line end at the end, as a Markdown file has, is what clip chomping (|) keeps.
		var chomp = "|-";
		if (normalized.EndsWith('\n') && normalized.Length > 1 && !char.IsWhiteSpace(normalized[^2]))
		{
			normalized = normalized[..^1];
			chomp = "|";
		}

		var blockScalarFits = normalized.Length > 0
			&& !char.IsWhiteSpace(normalized[0])
			&& !char.IsWhiteSpace(normalized[^1]);

		if (!blockScalarFits)
		{
			var whole = value.Replace("\r\n", "\n");
			yaml.Append(indent).Append(key).Append(": ")
				.AppendLine(whole.Contains('\n') ? DoubleQuoted(whole) : Quoted(whole));
			return;
		}

		yaml.Append(indent).Append(key).Append(": ").AppendLine(chomp);
		var text = normalized.AsSpan();
		foreach (var line in text.Split('\n'))
		{
			yaml.Append(indent).Append("  ").Append(text[line]).AppendLine();
		}
	}

	/// <summary>
	/// A YAML scalar, quoted only when a plain one would not come back as the same string.
	/// Manifests are read and hand-edited by admins, and every hand-written manifest in the repo
	/// uses plain scalars, so an exporter that quotes indiscriminately produces something that does
	/// not look like the thing it is a copy of.
	/// </summary>
	private static string Scalar(string value) => NeedsQuoting(value) ? Quoted(value) : value;

	private static string Quoted(string value) => NeedsEscaping(value) ? DoubleQuoted(value) : $"'{value.Replace("'", "''")}'";

	/// <summary>
	/// A double-quoted YAML scalar. The only quoting that survives a line break, which is why it
	/// exists here at all — see <see cref="AppendValue"/>.
	/// </summary>
	private static string DoubleQuoted(string value)
	{
		var quoted = new StringBuilder(value.Length + 2).Append('"');
		foreach (var character in value)
		{
			switch (character)
			{
				case '\\': quoted.Append("\\\\"); break;
				case '"': quoted.Append("\\\""); break;
				case '\n': quoted.Append("\\n"); break;
				case '\r': quoted.Append("\\r"); break;
				case '\t': quoted.Append("\\t"); break;
				case '\u2028': quoted.Append("\\u2028"); break;
				case '\u2029': quoted.Append("\\u2029"); break;
				default:
					if (char.IsControl(character))
					{
						quoted.Append("\\x").Append(((int)character).ToString("x2", CultureInfo.InvariantCulture));
					}
					else
					{
						quoted.Append(character);
					}

					break;
			}
		}

		return quoted.Append('"').ToString();
	}

	/// <summary>Characters that make a plain scalar ambiguous wherever they appear in it.</summary>
	private static readonly SearchValues<char> Hazards = SearchValues.Create("\n\r\t#:");

	/// <summary>
	/// Characters that mean something other than themselves at the start of a plain scalar. The
	/// last two are not YAML indicators but number leads — <c>+1</c> resolves to an int and
	/// <c>.inf</c> to a double, neither of which leads with a digit.
	/// </summary>
	private static readonly SearchValues<char> LeadingIndicators = SearchValues.Create("-?:,[]{}#&*!|>'\"%@`+.");

	/// <summary>The words YAML reads as a bool or a null rather than as text.</summary>
	private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
	{
		"true", "false", "yes", "no", "on", "off", "y", "n", "null", "~"
	};

	private static bool NeedsEscaping(string value)
		=> value.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029');

	private static bool NeedsQuoting(string value)
		=> value.Length == 0
			|| char.IsWhiteSpace(value[0])
			|| char.IsWhiteSpace(value[^1])
			|| value.AsSpan().ContainsAny(Hazards)
			|| NeedsEscaping(value)
			|| LeadingIndicators.Contains(value[0])
			// A leading digit covers every number, version and date shape in one rule. It is broader
			// than YAML strictly needs and deliberately so: the alternative is re-deciding, per field,
			// whether the reader will hand back a string or a double.
			|| char.IsAsciiDigit(value[0])
			|| Keywords.Contains(value);

	/// <summary>
	/// A flow sequence. Flow context gives <c>,</c>, <c>[</c> and <c>]</c> meaning that block context
	/// does not, so those force a quote here on top of the usual rules.
	/// </summary>
	private static string Flow(IEnumerable<string> values)
		=> $"[{string.Join(", ", values.Select(FlowScalar))}]";

	private static string FlowScalar(string value)
		=> NeedsQuoting(value) || value.AsSpan().ContainsAny(FlowHazards) ? Quoted(value) : value;

	private static readonly SearchValues<char> FlowHazards = SearchValues.Create(",[]{}");
}
