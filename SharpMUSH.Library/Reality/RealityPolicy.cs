using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;

namespace SharpMUSH.Library.Reality;

public sealed class RealityPolicy(IExpandedDataStore store, IObjectStore objects) : IRealityPolicy, IRealityObservationProvider, IRealityLayers
{
	public const string ConfigurationKey = "sharpmush.reality.config.v1";
	public const string ObjectKey = "sharpmush.reality.object.v1";
	private readonly SemaphoreSlim configurationGate = new(1, 1);
	private readonly SemaphoreSlim objectGate = new(1, 1);
	private RealityConfiguration? configuration;

	public async ValueTask<bool> IsEnabledAsync(CancellationToken ct = default)
		=> (await ConfigurationAsync(ct)).Enabled;

	public async ValueTask<bool> CanPerceiveAsync(DBRef receiver, DBRef target, CancellationToken ct = default)
	{
		var config = await ConfigurationAsync(ct);
		if (!config.Enabled) return true;
		var receiving = await ReadObjectCoreAsync(receiver, false, ct);
		var transmitting = await ReadObjectCoreAsync(target, false, ct);
		return Perceives(config, receiving, transmitting);
	}

	public async ValueTask<Func<DBRef, CancellationToken, ValueTask<bool>>> ObserveAsync(DBRef receiver, CancellationToken ct = default)
	{
		var config = await ConfigurationAsync(ct);
		var receiving = config.Enabled ? await ReadObjectCoreAsync(receiver, false, ct) : null;
		return async (target, token) =>
		{
			token = ReadToken(token);
			token.ThrowIfCancellationRequested();
			if (!config.Enabled) return true;
			if (receiving is null) return false;
			if (target.Equals(receiving.Object)) return true;
			return Perceives(config, receiving, await ReadObjectCoreAsync(target, false, token));
		};
	}

	private static bool Perceives(RealityConfiguration config, ObjectReality? receiving, ObjectReality? transmitting)
		=> receiving is not null && transmitting is not null
			&& (receiving.Object.Equals(transmitting.Object) || SharedLayers(config, receiving, transmitting).Any());

	public async ValueTask<string?> DescriptionAttributeAsync(DBRef receiver, DBRef target, CancellationToken ct = default)
	{
		var config = await ConfigurationAsync(ct);
		if (!config.Enabled) return null;
		var receiving = await ReadObjectCoreAsync(receiver, false, ct);
		var transmitting = await ReadObjectCoreAsync(target, false, ct);
		if (receiving is null || transmitting is null) return null;
		return SharedLayers(config, receiving, transmitting)
			.Select(layer => transmitting.Descriptions.GetValueOrDefault(layer)).FirstOrDefault(attribute => attribute is not null);
	}

	/// <summary>The configured layers <paramref name="receiver"/> receives and <paramref name="target"/> transmits.</summary>
	public static IEnumerable<string> SharedLayers(RealityConfiguration config, ObjectReality receiver, ObjectReality target)
		=> config.Layers.Where(layer => receiver.Receive.Contains(layer, StringComparer.OrdinalIgnoreCase)
			&& target.Transmit.Contains(layer, StringComparer.OrdinalIgnoreCase));

	public async ValueTask<Found<string>> LayerAsync(string name, CancellationToken ct = default)
		=> (await ConfigurationAsync(ct)).Layer(name) is { } layer ? layer : new NotFound();

	public async ValueTask<IReadOnlyList<string>> PerceivedAsync(DBRef receiver, DBRef target, CancellationToken ct = default)
		=> await SharedAsync(receiver, target, present: false, ct);

	public async ValueTask<IReadOnlyList<string>> PresentAsync(DBRef receiver, DBRef target, CancellationToken ct = default)
		=> await SharedAsync(receiver, target, present: true, ct);

	private async ValueTask<IReadOnlyList<string>> SharedAsync(DBRef receiver, DBRef target, bool present, CancellationToken ct)
	{
		var config = await ConfigurationAsync(ct);
		if (!config.Enabled || await ReadObjectCoreAsync(receiver, false, ct) is not { } receiving
			|| await ReadObjectCoreAsync(target, false, ct) is not { } transmitting) return [];
		return [.. SharedLayers(config, receiving, transmitting)
			.Where(layer => !present || receiving.Transmit.Contains(layer, StringComparer.OrdinalIgnoreCase))];
	}

	public async ValueTask<IReadOnlyList<string>> TransmittedAsync(DBRef target, CancellationToken ct = default)
	{
		var config = await ConfigurationAsync(ct);
		return await ReadObjectCoreAsync(target, false, ct) is { } reality
			? [.. config.Layers.Where(layer => reality.Transmit.Contains(layer, StringComparer.OrdinalIgnoreCase))]
			: [];
	}

	public async ValueTask TransmitAsAsync(DBRef target, DBRef source, IReadOnlyCollection<string>? among = null, CancellationToken ct = default)
	{
		ct = ReadToken(ct);
		if (await ReadObjectCoreAsync(source, false, ct) is not { } from
			|| await objects.GetObjectNodeAsync(target, ct) is not AnySharpObject found || found.Object().Id is not { } id) return;
		string[] transmit = [.. from.Transmit.Where(layer => among is null || among.Contains(layer, StringComparer.OrdinalIgnoreCase))];
		// Read and written as one, so that what someone else saves for the target meanwhile is not put back.
		await objectGate.WaitAsync(ct);
		try
		{
			// What cannot be read is left for an administrator to mend: writing over it would lose what the target receives.
			if (await ReadStoredAsync(target, ct) is { Malformed: false, Value: { } to } && !transmit.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(to.Transmit))
				await store.SetExpandedObjectData(id, ObjectKey, to with { Transmit = transmit }, ct);
		}
		finally { objectGate.Release(); }
	}

	public async ValueTask<RealityConfiguration> ConfigurationAsync(CancellationToken ct = default)
	{
		ct = ReadToken(ct);
		await configurationGate.WaitAsync(ct);
		try
		{
			configuration ??= Validate(await store.GetExpandedServerData<RealityConfiguration>(ConfigurationKey, ct)
				?? RealityConfiguration.Default);
			return configuration with
			{
				Layers = [.. configuration.Layers],
				Aliases = configuration.Aliases is null ? null : new(configuration.Aliases),
				Descriptions = configuration.Descriptions is null ? null : new(configuration.Descriptions)
			};
		}
		finally { configurationGate.Release(); }
	}

	internal async ValueTask SaveConfigurationAsync(RealityConfiguration value, CancellationToken ct)
	{
		value = Validate(value);
		await configurationGate.WaitAsync(ct);
		try
		{
			await store.SetExpandedServerData(ConfigurationKey, value, ct);
			configuration = value with
			{
				Layers = [.. value.Layers],
				Aliases = value.Aliases is null ? null : new(value.Aliases),
				Descriptions = value.Descriptions is null ? null : new(value.Descriptions)
			};
		}
		finally { configurationGate.Release(); }
	}

	public ValueTask<ObjectReality?> ReadObjectAsync(DBRef reference, CancellationToken ct = default)
		=> ReadObjectCoreAsync(reference, true, ct);

	private async ValueTask<ObjectReality?> ReadObjectCoreAsync(DBRef reference, bool rejectMalformed, CancellationToken ct) =>
		await ReadStoredAsync(reference, ct) switch
		{
			{ Malformed: true } when rejectMalformed => throw new InvalidDataException("Invalid object reality data."),
			var (value, _) => value,
		};

	/// <summary>What is stored for <paramref name="reference"/>; no layers or descriptions when that is malformed, and null for no such object.</summary>
	private async ValueTask<(ObjectReality? Value, bool Malformed)> ReadStoredAsync(DBRef reference, CancellationToken ct)
	{
		ct = ReadToken(ct);
		if (await objects.GetObjectNodeAsync(reference, ct) is not AnySharpObject found) return (null, false);
		var obj = found.Object();
		if (!obj.DBRef.Matches(reference) || obj.Id is null) return (null, false);
		var value = await store.GetExpandedObjectData<ObjectReality>(obj.Id, ObjectKey, ct);
		if (value is null || !value.Object.Equals(obj.DBRef)) return (ObjectReality.Default(obj.DBRef), false);
		if (value.Version != 1 || value.Receive is null || value.Transmit is null || value.Descriptions is null
			|| value.Descriptions.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != value.Descriptions.Count)
		{
			// Keep the validated identity for self-perception, but expose no layers or descriptions.
			return (new ObjectReality(1, obj.DBRef, [], [], []), true);
		}
		return (value with
		{
			Receive = [.. value.Receive],
			Transmit = [.. value.Transmit],
			Descriptions = new(value.Descriptions, StringComparer.OrdinalIgnoreCase)
		}, false);
	}

	internal async ValueTask SaveObjectAsync(string id, ObjectReality value, CancellationToken ct)
	{
		await objectGate.WaitAsync(ct);
		try { await store.SetExpandedObjectData(id, ObjectKey, value, ct); }
		finally { objectGate.Release(); }
	}

	// Engine callers inherit the queue deadline; web/admin callers retain their
	// explicit request token. Resolve scan tokens at invocation, not capture time.
	private static CancellationToken ReadToken(CancellationToken token)
		=> token.CanBeCanceled ? token : ExecutionBudget.CurrentToken;

	private static RealityConfiguration Validate(RealityConfiguration value)
	{
		if (value.Version != 1 || value.Layers is null || value.Layers.Length > 32
			|| value.Layers.Any(layer => !ValidLayerName(layer))
			|| value.Layers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != value.Layers.Length)
			throw new InvalidDataException("Invalid reality configuration.");
		var layers = value.Layers.Select(layer => layer.ToLowerInvariant()).ToArray();
		return value with
		{
			Layers = layers,
			Aliases = value.Aliases?
				.Select(alias => (Name: alias.Key.ToLowerInvariant(), Layer: alias.Value.ToLowerInvariant()))
				.Where(alias => ValidLayerName(alias.Name) && layers.Contains(alias.Layer) && !layers.Contains(alias.Name))
				.DistinctBy(alias => alias.Name)
				.ToDictionary(alias => alias.Name, alias => alias.Layer),
			Descriptions = value.Descriptions?
				.Select(description => (Layer: description.Key.ToLowerInvariant(), Attribute: description.Value.Trim().ToUpperInvariant()))
				.Where(description => layers.Contains(description.Layer) && description.Attribute.Length > 0)
				.DistinctBy(description => description.Layer)
				.ToDictionary(description => description.Layer, description => description.Attribute)
		};
	}

	public static bool ValidLayerName(string? name) => name is { Length: > 0 and <= 32 }
		&& name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
}
