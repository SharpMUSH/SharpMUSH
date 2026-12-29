using System.Globalization;
using System.Text;
using Mediator;
using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <summary>
/// <see cref="IConfigConflictService"/> over the Mediator: players from <see cref="GetAllPlayersQuery"/>, attribute
/// counts from <see cref="GetAttributeCountQuery"/>, attribute values from <see cref="GetAttributesQuery"/>, and the
/// page log's age from <see cref="CountPageLogBeforeQuery"/>. Each measure is the one the engine applies to new data
/// (<see cref="ValidateService"/>, <see cref="AttributeWriter"/>, <see cref="PageLogService"/>), so a reported
/// conflict is exactly what the rule would refuse today.
/// </summary>
public sealed class ConfigConflictService(IMediator mediator, TimeProvider time) : IConfigConflictService
{
	public ConfigConflictService(IMediator mediator) : this(mediator, TimeProvider.System)
	{
	}

	private const string NameSpaces = nameof(CosmeticOptions.PlayerNameSpaces);
	private const string NameLength = nameof(LimitOptions.PlayerNameLen);
	private const string AttributeCount = nameof(LimitOptions.MaxAttributesPerObj);
	private const string ValueLength = nameof(LimitOptions.MaxAttributeValueLength);
	private const string WizardValueLength = nameof(LimitOptions.MaxWizardAttributeValueLength);
	private const string PageRetention = nameof(ChatOptions.PageLogRetentionDays);

	/// <summary>Each checked property's path on <see cref="SharpMUSHOptions"/>, which the portal keys its fields by.</summary>
	private static readonly IReadOnlyDictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		[NameSpaces] = $"{nameof(SharpMUSHOptions.Cosmetic)}.{NameSpaces}",
		[NameLength] = $"{nameof(SharpMUSHOptions.Limit)}.{NameLength}",
		[AttributeCount] = $"{nameof(SharpMUSHOptions.Limit)}.{AttributeCount}",
		[ValueLength] = $"{nameof(SharpMUSHOptions.Limit)}.{ValueLength}",
		[WizardValueLength] = $"{nameof(SharpMUSHOptions.Limit)}.{WizardValueLength}",
		[PageRetention] = $"{nameof(SharpMUSHOptions.Chat)}.{PageRetention}"
	};

	public IReadOnlySet<string> CheckedProperties { get; } = Paths.Keys.ToHashSet(StringComparer.Ordinal);

	public async ValueTask<IReadOnlyList<ConfigConflictReport>> FindAsync(SharpMUSHOptions current, SharpMUSHOptions proposed,
		CancellationToken cancellationToken = default)
	{
		var reports = new List<ConfigConflictReport>();
		foreach (var property in CheckedProperties.Where(property => IsTighter(property, current, proposed)))
		{
			if (await MeasureAsync(property, proposed, cancellationToken) is ConfigConflictReport { Total: > 0 } report)
				reports.Add(report);
		}

		return reports;
	}

	public async ValueTask<Found<ConfigConflictReport>> MeasureAsync(string property, SharpMUSHOptions proposed,
		CancellationToken cancellationToken = default)
		=> property switch
		{
			NameSpaces => proposed.Cosmetic.PlayerNameSpaces
				? Report(property, ConfigConflictKind.PlayerNameSpaces, proposed, (0, []))
				: Report(property, ConfigConflictKind.PlayerNameSpaces, proposed,
					await PlayersAsync(name => name.Contains(' '), cancellationToken)),
			NameLength => Report(property, ConfigConflictKind.PlayerNameLength, proposed,
				await PlayersAsync(name => name.Length > proposed.Limit.PlayerNameLen, cancellationToken)),
			AttributeCount => Report(property, ConfigConflictKind.AttributesPerObject, proposed,
				await CrowdedObjectsAsync(proposed.Limit.MaxAttributesPerObj, cancellationToken)),
			ValueLength or WizardValueLength => Report(property, ConfigConflictKind.AttributeValueLength, proposed,
				await LongValuesAsync(proposed.Limit, property == WizardValueLength
					? proposed.Limit.MaxWizardAttributeValueLength
					: proposed.Limit.MaxAttributeValueLength, cancellationToken)),
			PageRetention => await PageRetentionAsync(proposed, cancellationToken),
			_ => new NotFound()
		};

	/// <summary>
	/// Whether <paramref name="proposed"/> holds <paramref name="property"/> to a stricter rule than
	/// <paramref name="current"/>. For <c>page_log_retention_days</c>, -1 keeps every page, so any other value
	/// after it is shorter.
	/// </summary>
	private static bool IsTighter(string property, SharpMUSHOptions current, SharpMUSHOptions proposed) => property switch
	{
		NameSpaces => current.Cosmetic.PlayerNameSpaces && !proposed.Cosmetic.PlayerNameSpaces,
		NameLength => proposed.Limit.PlayerNameLen < current.Limit.PlayerNameLen,
		AttributeCount => proposed.Limit.MaxAttributesPerObj < current.Limit.MaxAttributesPerObj,
		ValueLength => proposed.Limit.MaxAttributeValueLength < current.Limit.MaxAttributeValueLength,
		WizardValueLength => proposed.Limit.MaxWizardAttributeValueLength < current.Limit.MaxWizardAttributeValueLength,
		PageRetention => proposed.Chat.PageLogRetentionDays != PageLogService.KeepForever
			&& (current.Chat.PageLogRetentionDays == PageLogService.KeepForever
				|| proposed.Chat.PageLogRetentionDays < current.Chat.PageLogRetentionDays),
		_ => false
	};

	private async ValueTask<(int Total, List<ConfigConflictExample> Examples)> PlayersAsync(Func<string, bool> breaks,
		CancellationToken cancellationToken)
	{
		var found = new Tally();
		await foreach (var player in mediator.CreateStream(new GetAllPlayersQuery(), cancellationToken))
		{
			var name = player.Object.Name;
			if (breaks(name)) found.Add(new ConfigConflictExample(Label(player.Object), null, name.Length));
		}

		return found.Result;
	}

	private async ValueTask<(int Total, List<ConfigConflictExample> Examples)> CrowdedObjectsAsync(uint limit,
		CancellationToken cancellationToken)
	{
		var found = new Tally();
		var objects = await mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken).ToListAsync(cancellationToken);
		foreach (var obj in objects)
		{
			var count = await mediator.Send(new GetAttributeCountQuery(obj.DBRef), cancellationToken);
			// MANY_ATTRIBS lifts the limit for its holder, as AttributeWriter does on a write.
			if (count > limit && !await obj.HasPower("MANY_ATTRIBS", cancellationToken))
			{
				found.Add(new ConfigConflictExample(Label(obj), null, count));
			}
		}

		return found.Result;
	}

	/// <summary>
	/// Every attribute value longer than <paramref name="limit"/> bytes that a write to its object would refuse, measured
	/// as <see cref="AttributeWriter"/> measures it: a wizard's objects may hold longer values than <c>max_attribute_value_length</c>.
	/// </summary>
	private async ValueTask<(int Total, List<ConfigConflictExample> Examples)> LongValuesAsync(LimitOptions limits, uint limit,
		CancellationToken cancellationToken)
	{
		var found = new Tally();
		var objects = await mediator.CreateStream(new GetAllObjectsQuery(), cancellationToken).ToListAsync(cancellationToken);
		foreach (var obj in objects)
		{
			await foreach (var (attribute, _) in mediator.CreateStream(
				new GetAttributesQuery(obj.DBRef, ".*", false, IAttributeService.AttributePatternMode.Regex), cancellationToken))
			{
				if (attribute.IsUnreadable) continue;
				var bytes = Encoding.UTF8.GetByteCount(attribute.Value.ToPlainText());
				if (bytes > limit && await AttributeValueLimit.IsTooLongAsync(limits, obj, bytes, cancellationToken))
				{
					found.Add(new ConfigConflictExample(Label(obj), attribute.LongName, bytes));
				}
			}
		}

		return found.Result;
	}

	/// <summary>
	/// How many logged copies are older than the proposed retention, which the next hourly purge deletes. Counted
	/// only: a logged page is its owner's to read, so the report names no one.
	/// </summary>
	private async ValueTask<Found<ConfigConflictReport>> PageRetentionAsync(SharpMUSHOptions proposed,
		CancellationToken cancellationToken)
	{
		var days = proposed.Chat.PageLogRetentionDays;
		var total = days == PageLogService.KeepForever
			? 0
			: await mediator.Send(new CountPageLogBeforeQuery(time.GetUtcNow().AddDays(-days)), cancellationToken);
		return Report(PageRetention, ConfigConflictKind.PageLogRetention, proposed, (total, []));
	}

	private static ConfigConflictReport Report(string property, ConfigConflictKind kind, SharpMUSHOptions proposed,
		(int Total, List<ConfigConflictExample> Examples) found)
		=> new(
			ConfigMetadata.PropertyMetadata[property].Name,
			Paths[property],
			kind,
			ConfigOptionWriter.FormatValue(property, ConfigAccessor.GetValue(proposed, property)) ?? "",
			found.Total,
			found.Examples);

	private static string Label(SharpObject obj) => $"{obj.Name}(#{obj.Key.ToString(CultureInfo.InvariantCulture)})";

	/// <summary>
	/// Counts every conflict and keeps the <see cref="ConfigConflictReport.MaxExamples"/> largest: the longest names,
	/// the most crowded objects, the longest values, which are the ones an administrator looks at first.
	/// </summary>
	private sealed class Tally
	{
		private int _total;
		private readonly PriorityQueue<ConfigConflictExample, long> _largest = new();

		public void Add(ConfigConflictExample example)
		{
			_total++;
			if (_largest.Count < ConfigConflictReport.MaxExamples) _largest.Enqueue(example, example.Measure);
			else if (_largest.TryPeek(out _, out var smallest) && example.Measure > smallest)
				_largest.EnqueueDequeue(example, example.Measure);
		}

		public (int Total, List<ConfigConflictExample> Examples) Result =>
			(_total, _largest.UnorderedItems.Select(item => item.Element).OrderByDescending(example => example.Measure).ToList());
	}
}
