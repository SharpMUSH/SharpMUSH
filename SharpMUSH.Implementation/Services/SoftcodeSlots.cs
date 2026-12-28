using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using Mediator;
using MarkupString;
using SharpMUSH.Library.Softcode;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Services;

/// <summary><inheritdoc cref="ISoftcodeSlots"/></summary>
public sealed class SoftcodeSlots(IPackageRegistryService registry, IMediator mediator, IAttributeService attributes,
	Lazy<IMUSHCodeParser> parser, Lazy<ITaskScheduler> scheduler, IOptionsWrapper<SharpMUSHOptions> options, ILogger<SoftcodeSlots> logger) : ISoftcodeSlots
{
	/// <summary>
	/// How deep softcode may ask a plugin that runs softcode again: a check of a move that itself moves something, whose own check runs.
	/// Past it the answer is a failure, not a stack that never ends.
	/// </summary>
	private const int MaxDepth = 4;

	private static readonly AsyncLocal<int> Depth = new();

	private readonly ConcurrentDictionary<string, PackageSlotFillers> _slots = new(StringComparer.Ordinal);

	private PackageSlotFillers Fillers(string slot) => _slots.GetOrAdd(slot, name => new PackageSlotFillers(registry, mediator, name,
		() => new DBRef((int)DatabaseOptions.PackageManagerOrSeeded(options.CurrentValue.Database.PackageManager))));

	public ValueTask<IReadOnlyList<string>> PackagesAsync(string slot, CancellationToken cancellationToken = default) =>
		Fillers(slot).PackagesAsync();

	public async IAsyncEnumerable<SoftcodeSlotAnswer> RunAsync(string slot, AnySharpObject enactor, IReadOnlyList<SoftcodeArgument> arguments,
		string? package = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None, cancellationToken);
		using var budget = NewBudget(stop.Token);
		foreach (var (from, holder, attribute) in await Fillers(slot).ListAsync(cancellationToken))
		{
			if (package is null || from == package)
				yield return new SoftcodeSlotAnswer(from, await RunAsync(holder, attribute, enactor, arguments, budget));
		}
	}

	public async Task<SoftcodeAnswer> RunAttributeAsync(AnySharpObject holder, string attribute, AnySharpObject enactor,
		IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default)
	{
		if (await attributes.LazilyGetAttributeAsync(holder, holder, attribute, IAttributeService.AttributeMode.Execute) is not LazySharpAttribute[])
			return new NotFound();
		using var stop = CancellationTokenSource.CreateLinkedTokenSource(ExecutionBudget.Current?.CancelledBy ?? CancellationToken.None, cancellationToken);
		using var budget = NewBudget(stop.Token);
		return await RunAsync(holder, attribute, enactor, arguments, budget);
	}

	public async ValueTask QueueAsync(string slot, AnySharpObject enactor, IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default)
	{
		foreach (var (_, holder, attribute) in await Fillers(slot).ListAsync(cancellationToken))
			await QueueAttributeAsync(holder, attribute, enactor, arguments, cancellationToken);
	}

	public async ValueTask QueueAttributeAsync(AnySharpObject holder, string attribute, AnySharpObject enactor,
		IReadOnlyList<SoftcodeArgument> arguments, CancellationToken cancellationToken = default)
	{
		if (await attributes.GetAttributeAsync(holder, holder, attribute, IAttributeService.AttributeMode.Execute) is not SharpAttribute[] path
			|| path[^1] is not { Value.Length: > 0 } code) return;
		cancellationToken.ThrowIfCancellationRequested();
		var executor = holder.Object().DBRef;
		// As an event handler's attribute is queued: plain text, so stored markup can't get in the way of the commands.
		var admission = await QueueHold.AdmitAsync(scheduler.Value, MarkupText.Plain(code.Value.ToPlainText()),
			ParserState.RootFor(executor).ForAttributeArguments(ArgumentList.From(Named(arguments))) with
			{
				Enactor = enactor.Object().DBRef,
				CurrentEvaluation = new DBAttribute(executor, attribute) { Dialect = SoftcodeDialects.Of(code) },
			});
		if (!admission.Accepted) logger.LogInformation("{Attribute} on {Holder} was not queued: {Why}", attribute, executor, admission.Reason);
	}

	/// <summary>Each argument by its place and by its name, as <c>uargs()</c> passes them.</summary>
	private static Dictionary<string, CallState> Named(IReadOnlyList<SoftcodeArgument> arguments)
	{
		var named = new Dictionary<string, CallState>(StringComparer.OrdinalIgnoreCase);
		foreach (var (place, (name, value)) in arguments.Index()) named[place.ToString(CultureInfo.InvariantCulture)] = named[name] = new CallState(value);
		return named;
	}

	private ExecutionBudget NewBudget(CancellationToken cancellationToken)
	{
		var left = ExecutionBudget.Current?.Remaining ?? TimeSpan.MaxValue;
		var limit = options.CurrentValue.Limit.QueueEntryCpuTime is var most and > 0 ? TimeSpan.FromMilliseconds(most) : TimeSpan.MaxValue;
		var given = left < limit ? left : limit;
		return new ExecutionBudget(given == TimeSpan.MaxValue ? Timeout.InfiniteTimeSpan : given, cancellationToken);
	}

	private async Task<SoftcodeAnswer> RunAsync(AnySharpObject holder, string attribute, AnySharpObject enactor,
		IReadOnlyList<SoftcodeArgument> arguments, ExecutionBudget budget)
	{
		var executor = holder.Object().DBRef;
		if (Depth.Value >= MaxDepth) return Failed("asks itself again and again");
		Depth.Value++;
		using var scope = budget.Enter();
		try
		{
			budget.ThrowIfExceeded();
			// A halted object's code is read as plain text, which would pass for an answer.
			if (await holder.HasFlag("HALT", ExecutionBudget.CurrentToken)) return Failed("belongs to a halted object. @set it !halt to run it again");
			var context = parser.Value.FromState(ParserState.RootFor(executor) with
			{
				Enactor = enactor.Object().DBRef,
				Caller = executor,
				ExecutionBudget = budget,
			});
			var value = await attributes.EvaluateAttributeFunctionAsync(context, holder, holder, attribute, Named(arguments));
			budget.ThrowIfExceeded();
			var answer = value.ToPlainText().Trim();
			return answer.StartsWith("#-", StringComparison.Ordinal) ? Failed(answer) : answer;
		}
		catch (OperationCanceledException) when (budget.IsExpired)
		{
			return Failed("ran out of time");
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning(exception, "{Attribute} on {Holder} failed", attribute, executor);
			return Failed("failed");
		}
		finally
		{
			Depth.Value--;
		}

		SoftcodeAnswer Failed(string why)
		{
			logger.LogInformation("{Attribute} on {Holder}: {Why}", attribute, executor, why);
			return new Error<string>($"{attribute} on {executor}: {why}");
		}
	}
}
