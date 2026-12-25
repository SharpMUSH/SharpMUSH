using System.Globalization;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary>Runs the softcode that decides how a map looks to the player reading it: attributes of the map, and those packages fill the map slots with.</summary>
public sealed class MapSoftcode(IAttributeService attributes, Lazy<IMUSHCodeParser> parser, IOptionsWrapper<SharpMUSHOptions> options, ILogger<MapSoftcode> logger)
{
	/// <summary>Set while an attribute of a map runs. One that asks for a picture of the map, with <c>mapimage()</c>, gets it without that map's attributes.</summary>
	private static readonly AsyncLocal<bool> Evaluating = new();

	/// <summary>What an attribute of a map gives, run as that map with the viewer as the enactor and <paramref name="arguments"/> as <c>%0</c> on; <see cref="NotFound"/> when it fails or runs out of time.</summary>
	public async Task<Found<string>> EvaluateAsync(AnySharpObject holder, AnySharpObject viewer, string attribute, params string[] arguments)
	{
		if (Evaluating.Value) return new NotFound();
		Evaluating.Value = true;
		var executor = holder.Object().DBRef;
		// When softcode asks for a picture, the attributes that run for it get only the time that softcode has left.
		var left = ExecutionBudget.Current?.Remaining ?? TimeSpan.MaxValue;
		var limit = options.CurrentValue.Limit.QueueEntryCpuTime is var most and > 0 ? TimeSpan.FromMilliseconds(most) : TimeSpan.MaxValue;
		var given = left < limit ? left : limit;
		using var budget = new ExecutionBudget(given == TimeSpan.MaxValue ? Timeout.InfiniteTimeSpan : given, ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None);
		using var scope = budget.Enter();
		try
		{
			var passed = arguments.Select((value, at) => (value, at))
				.ToDictionary(argument => argument.at.ToString(CultureInfo.InvariantCulture), argument => new CallState(argument.value));
			var context = parser.Value.FromState(ParserState.RootFor(executor) with
			{
				Enactor = viewer.Object().DBRef,
				Caller = executor,
				ExecutionBudget = budget,
			});
			var value = await attributes.EvaluateAttributeFunctionAsync(context, holder, holder, attribute, passed);
			budget.ThrowIfExceeded();
			return value.ToPlainText().Trim();
		}
		catch (OperationCanceledException) when (budget.IsExpired)
		{
			logger.LogWarning("{Attribute} on {Map} ran out of time", attribute, executor);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "{Attribute} on {Map} failed", attribute, executor);
		}
		finally
		{
			Evaluating.Value = false;
		}

		return new NotFound();
	}
}
