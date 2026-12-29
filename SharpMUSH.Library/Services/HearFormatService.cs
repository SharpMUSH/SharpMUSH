using Mediator;
using SharpMUSH.Library.Common;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <inheritdoc />
public sealed class HearFormatService(
	IMediator mediator,
	Lazy<IAttributeService> attributes,
	Lazy<IMUSHCodeParser> parser) : IHearFormatService
{
	public const string AttributeName = "HEARFORMAT";

	/// <summary>The longest one reader's format may run.</summary>
	private static readonly TimeSpan LongestRun = TimeSpan.FromSeconds(1);

	/// <summary>Set while a format runs: a line it sends is shown as sent, so a format cannot set itself off.</summary>
	private static readonly AsyncLocal<bool> Formatting = new();

	/// <inheritdoc />
	public async ValueTask<FormattedLine> FormatAsync(DBRef reader, MString line, DBRef? speaker,
		INotifyService.NotificationType type)
	{
		if (Formatting.Value || TypeToken(type) is not { } token
			|| await mediator.Send(new GetObjectNodeQuery(reader), ExecutionBudget.CurrentToken) is not AnySharpObject listener
			|| !await HasFormatAsync(listener))
			return new None();

		// Half of what is left of the speaker's time limit, so a reader whose format never ends cannot use up the
		// time the line needs to reach everyone after them.
		var half = (ExecutionBudget.Current?.Remaining ?? TimeSpan.MaxValue) / 2;
		using var budget = new ExecutionBudget(half < LongestRun ? half : LongestRun, ExecutionBudget.CurrentToken);
		Formatting.Value = true;
		try
		{
			using var scope = budget.Enter();
			return await EvaluateAsync(listener, line, speaker, token, budget);
		}
		catch (OperationCanceledException) when (budget.IsExpired && !budget.CancelledBy.IsCancellationRequested)
		{
			return new None();
		}
		finally
		{
			Formatting.Value = false;
		}
	}

	private async ValueTask<FormattedLine> EvaluateAsync(AnySharpObject listener, MString line, DBRef? speaker,
		string token, ExecutionBudget budget)
	{
		// A line that does not say who sent it does not tell its readers' code either: the reader is %# then.
		var state = ParserState.RootFor(speaker ?? listener.Object().DBRef) with { ExecutionBudget = budget };
		var result = await attributes.Value.EvaluateAttributeFunctionResultAsync(parser.Value.FromState(state), listener, listener,
			AttributeName,
			CallbackArguments.Of(
				("type", MString.Plain(token)),
				("default", line),
				("speaker", MString.Plain(speaker?.ToString() ?? string.Empty))),
			ignorePermissions: true);

		// Code that fails leaves the line as it was sent, so a mistake in it never costs its owner what was said.
		if (result.HadErrors || budget.IsExceeded || result.Message.ToPlainText().StartsWith("#-1 ", StringComparison.Ordinal))
			return new None();
		return result.Message is { Length: > 0 } formatted ? formatted : new Suppressed();
	}

	/// <summary>
	/// Whether the reader, a parent of theirs or the Ancestor Player has a format. Read as the game itself, as
	/// <c>@pageformat</c> is, since the reader need not be able to examine what they inherit.
	/// </summary>
	private async ValueTask<bool> HasFormatAsync(AnySharpObject listener)
		=> await attributes.Value.GetAttributeAsync(await HelperFunctions.GetGod(mediator), listener, AttributeName,
			IAttributeService.AttributeMode.Read) is SharpAttribute[] chain && chain[^1].Value.Length > 0;

	/// <summary>The type of line as <c>@chatformat</c> names it, or null for a line nobody spoke.</summary>
	private static string? TypeToken(INotifyService.NotificationType type) => type switch
	{
		INotifyService.NotificationType.Say or INotifyService.NotificationType.NSSay => "\"",
		INotifyService.NotificationType.Pose or INotifyService.NotificationType.NSPose => ":",
		INotifyService.NotificationType.SemiPose or INotifyService.NotificationType.NSSemiPose => ";",
		INotifyService.NotificationType.Emit or INotifyService.NotificationType.NSEmit => "|",
		_ => null
	};
}
