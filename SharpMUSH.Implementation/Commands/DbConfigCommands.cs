using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	/// <summary>The one database setting so far, as <c>@dbconfig</c> names it.</summary>
	private const string TreeSeparatorsSetting = "attribute_tree_separators";

	/// <summary>
	/// <c>@dbconfig</c>: settings that rename stored data when they change. Each change runs as a background job
	/// with a preview first and progress after; <c>@config/set</c> refuses these and names this command.
	/// </summary>
	[SharpCommand(Name = "@DBCONFIG", Switches = ["SET", "PREVIEW", "STATUS"], Behavior = CB.Default | CB.EqSplit,
		MinArgs = 0, MaxArgs = 2, ParameterNames = ["setting", "value"])]
	public async ValueTask<Option<CallState>> DbConfig(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		if (await PermissionService.Check(executor, Requires.Any(PortalPermission.ConfigAdmin)) is PermissionRefusal refused)
		{
			return await NotifyService.PermissionDenied(executor, refused);
		}

		var switches = parser.CurrentState.Switches;
		var args = parser.CurrentState.ArgumentList;
		var setting = args.GetValueOrDefault("0")?.Message.ToPlainText().Trim() ?? string.Empty;
		var value = args.GetValueOrDefault("1")?.Message.ToPlainText().Trim() ?? string.Empty;

		if (switches.Contains("STATUS"))
		{
			return await DbConfigStatusAsync(parser, executor);
		}

		if (!switches.Contains("SET") && !switches.Contains("PREVIEW"))
		{
			return await DbConfigListAsync(parser, executor);
		}

		if (!setting.Equals(TreeSeparatorsSetting, StringComparison.OrdinalIgnoreCase))
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigNoSuchSettingFormat), executor,
				setting.Length == 0 ? "''" : setting);
			return new CallState(ErrorMessages.Returns.NoSuchConfigOption);
		}

		return switches.Contains("PREVIEW")
			? await DbConfigPreviewAsync(parser, executor, value)
			: await DbConfigSetAsync(executor, value);
	}

	private async ValueTask<CallState> DbConfigListAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		var current = Configuration.CurrentValue.Attribute.TreeSeparators;
		var job = await SeparatorChange.StatusAsync();
		var settings = ServerLayout.KeyValues([
			(TreeSeparatorsSetting, MarkupText.Plain(SeparatorsText(current) + (job is { Running: true } ? " (renaming)" : string.Empty)))
		]);
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
			MarkupText.Plain(ErrorMessages.Notifications.DbConfigHeader),
			settings,
			new Rule(),
			new TextBlock(MarkupText.Plain(ErrorMessages.Notifications.DbConfigListHelp))), 78, parser.HouseLook()), executor);
		return new CallState(current ?? string.Empty);
	}

	private async ValueTask<CallState> DbConfigPreviewAsync(IMUSHCodeParser parser, AnySharpObject executor, string value)
	{
		switch (await SeparatorChange.PreviewAsync(value))
		{
			case Error<string> refused:
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigRefusedFormat), executor,
					TreeSeparatorsSetting, refused.Value);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			case AttributeTreeSeparatorPreview preview:
				var fields = ServerLayout.KeyValues([
					("Now", MarkupText.Plain(SeparatorsText(Configuration.CurrentValue.Attribute.TreeSeparators))),
					("Renames names with", MarkupText.Plain(preview.Adding.Length == 0 ? "nothing" : preview.Adding)),
					("Attributes renamed", MarkupText.Plain(preview.Renames.ToString())),
					("On objects", MarkupText.Plain(preview.Objects.ToString())),
					("Keeping their names", MarkupText.Plain(preview.SkippedCount.ToString())),
					.. preview.Removing.Length == 0
						? []
						: (IEnumerable<(string, MarkupText)>)[
							("Stops separating", MarkupText.Plain(preview.Removing)),
							("Code naming them", MarkupText.Plain($"{preview.Uses.Count} attributes on {preview.Uses.Objects} objects"))
						]
				]);
				await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
					MarkupText.Plain(string.Format(ErrorMessages.Notifications.DbConfigPreviewHeaderFormat, TreeSeparatorsSetting,
						preview.Separators)),
					[fields, .. RenameWarningBlocks(preview), .. SkippedBlocks(preview.Skipped, preview.SkippedCount), .. UsesBlocks(preview.Uses)]), 78,
					parser.HouseLook()), executor);
				return new CallState(preview.Renames.ToString());
			default:
				return CallState.Empty;
		}
	}

	private async ValueTask<CallState> DbConfigSetAsync(AnySharpObject executor, string value)
	{
		var by = $"{executor.Object().Name}(#{executor.Object().Key})";
		var before = Configuration.CurrentValue.Attribute.TreeSeparators ?? string.Empty;
		// Read before the change: once it starts, the rename for what it adds is already changing the trees being matched.
		var removing = AttributeTreeSeparators.Normalized(value) is { } wanted ? AttributeTreeSeparators.Added(wanted, before) : string.Empty;
		var uses = removing.Length > 0 ? await SeparatorChange.UsesAsync(removing) : AttributeTreeSeparatorUses.None;
		switch (await SeparatorChange.StartAsync(value, by))
		{
			case Error<string> refused:
				await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigRefusedFormat), executor,
					TreeSeparatorsSetting, refused.Value);
				return new CallState(ErrorMessages.Returns.InvalidArguments);
			case AttributeTreeSeparatorJob job:
				await Audit.RecordAsync(executor, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, TreeSeparatorsSetting),
					job.Separators);
				await (job.Running
					? NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigStartedFormat), executor,
						TreeSeparatorsSetting, job.Separators, job.Adding)
					: NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigSetFormat), executor,
						TreeSeparatorsSetting, job.Separators));
				if (job.Running)
				{
					await NotifyService.Notify(executor, RenameWarning(job.Adding), executor);
				}

				if (uses.Count > 0)
				{
					await NotifyService.Notify(executor, NoticeMarkup.Message(WarningSource,
						string.Format(ErrorMessages.Notifications.DbConfigUsesWarningFormat, uses.Count, uses.Objects, removing, TreeSeparatorsSetting,
							before), NoticeKind.Warn), executor);
				}

				return new CallState(job.Separators);
			default:
				return CallState.Empty;
		}
	}

	private async ValueTask<CallState> DbConfigStatusAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		if (await SeparatorChange.StatusAsync() is not { } job)
		{
			await NotifyService.NotifyLocalized(executor, nameof(ErrorMessages.Notifications.DbConfigNoChangeYet), executor);
			return CallState.Empty;
		}

		var state = job.Running
			? $"Renaming: {job.Scanned} of {job.Total} objects looked at"
			: $"Done {job.FinishedAt:yyyy-MM-dd HH:mm} UTC";
		var fields = ServerLayout.KeyValues([
			("Setting", MarkupText.Plain(TreeSeparatorsSetting)),
			("Set to", MarkupText.Plain(SeparatorsText(job.Separators))),
			("Renaming names with", MarkupText.Plain(job.Adding.Length == 0 ? "nothing" : job.Adding)),
			("Started", MarkupText.Plain($"{job.StartedAt:yyyy-MM-dd HH:mm} UTC by {job.StartedBy}")),
			("State", MarkupText.Plain(state)),
			("Renamed", MarkupText.Plain(job.Renamed.ToString())),
			("Kept their names", MarkupText.Plain(job.SkippedCount.ToString()))
		]);
		await NotifyService.Notify(executor, ServerLayout.Build(ServerLayout.Panel(
			MarkupText.Plain(ErrorMessages.Notifications.DbConfigStatusHeader),
			[fields, .. SkippedBlocks(job.Skipped, job.SkippedCount)]), 78, parser.HouseLook()), executor);
		return new CallState(job.Running ? "running" : "done");
	}

	private static string SeparatorsText(string? separators)
		=> string.IsNullOrEmpty(separators) ? "` only" : $"` and {separators}";

	/// <summary>The warning that renaming can break code on the renamed objects; nothing when nothing is renamed.</summary>
	private static Block[] RenameWarningBlocks(AttributeTreeSeparatorPreview preview)
		=> preview.Renames == 0
			? []
			: [new Rule(), new TextBlock(RenameWarning(preview.Adding))];

	/// <summary>The source a warning from @dbconfig names in its lead, as a [GAME] notice names the game.</summary>
	private const string WarningSource = "DATABASE";

	/// <summary>The warning that renaming attributes named with <paramref name="adding"/> can break code, as a warning notice.</summary>
	private static MarkupText RenameWarning(string adding)
		=> NoticeMarkup.Message(WarningSource, string.Format(ErrorMessages.Notifications.DbConfigRenameWarningFormat, adding), NoticeKind.Warn);

	/// <summary>The attributes a change leaves with their old names, as a listing; nothing when there are none.</summary>
	private static Block[] SkippedBlocks(IReadOnlyList<AttributeTreeRenameSkip> skipped, int count)
	{
		if (count == 0)
		{
			return [];
		}

		Block listing = ServerLayout.Listing(
			[new TableColumn(MarkupText.Plain("Object")), new TableColumn(MarkupText.Plain("Attribute")), new TableColumn(MarkupText.Plain("Kept because"))],
			skipped.Select(skip => (IEnumerable<string>)[skip.Object, skip.Attribute, skip.Reason]));
		return count > skipped.Count
			? [new Rule(), listing, new TextBlock(MarkupText.Plain($"... and {count - skipped.Count} more."))]
			: [new Rule(), listing];
	}

	/// <summary>
	/// The code that names stored trees with a separator this change takes away, as a listing; nothing when there is
	/// none. Nothing is renamed back, so that code stops finding what it names.
	/// </summary>
	private static Block[] UsesBlocks(AttributeTreeSeparatorUses uses)
	{
		if (uses.Count == 0)
		{
			return [];
		}

		Block listing = ServerLayout.Listing(
			[new TableColumn(MarkupText.Plain("Object")), new TableColumn(MarkupText.Plain("Attribute")), new TableColumn(MarkupText.Plain("Names"))],
			uses.Listed.Select(use => (IEnumerable<string>)[use.Object, use.Attribute, use.Names]));
		return uses.Count > uses.Listed.Count
			? [new Rule(), listing, new TextBlock(MarkupText.Plain($"... and {uses.Count - uses.Listed.Count} more."))]
			: [new Rule(), listing];
	}
}
