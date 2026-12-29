using System.Globalization;
using Mediator;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Library.Services;

/// <inheritdoc cref="IWikiReaderLocks"/>
public sealed class WikiReaderLocks(
	IMediator mediator,
	Lazy<ILockService> locks,
	Lazy<IBooleanExpressionParser> keys,
	IOptionsMonitor<SharpMUSHOptions> options) : IWikiReaderLocks
{
	public async ValueTask<IReadOnlySet<string>> PassedAsync(string dbref, IReadOnlyCollection<string> required, CancellationToken ct = default)
	{
		var passed = new HashSet<string>(StringComparer.Ordinal);
		var room = new DBRef(Convert.ToInt32(options.CurrentValue.Database.MasterRoom, CultureInfo.InvariantCulture));
		if (await FindAsync(dbref, ct) is not { } reader
			|| await mediator.Send(new GetObjectNodeQuery(room), ct) is not AnySharpObject gated)
			return passed;

		foreach (var key in required)
		{
			if (await locks.Value.Evaluate(key, gated, reader)) passed.Add(key);
		}

		return passed;
	}

	public async ValueTask<Result<string>> BindAsync(string key, string actorDbref, CancellationToken ct = default)
	{
		if (await FindAsync(actorDbref, ct) is not { } actor)
			return new Error<string>("No such character.");
		if (await locks.Value.BindAsync(key, actor, ct) is not string bound)
			return new Error<string>($"That is not a lock: {key}");

		// The objid, so that an object made later under the same number is not taken for the one named here.
		var objids = new Dictionary<int, string>();
		LockKeyReferences.Rewrite(bound, number =>
		{
			objids[number] = $"#{number}";
			return null;
		});
		foreach (var number in objids.Keys.ToList())
		{
			if (await mediator.Send(new GetObjectNodeQuery(new DBRef(number)), ct) is AnySharpObject named)
				objids[number] = named.Object().DBRef.ToString();
		}

		return LockKeyReferences.Rewrite(bound, objids.GetValueOrDefault);
	}

	public async ValueTask<string> DescribeAsync(string key, string viewerDbref, CancellationToken ct = default)
		=> await FindAsync(viewerDbref, ct) is { } viewer
			? await keys.Value.RenderAsync(key, viewer, LockRenderMode.Examine, ct)
			: key;

	private async ValueTask<AnySharpObject?> FindAsync(string dbref, CancellationToken ct)
		=> DBRef.TryParse(dbref, out var parsed) && parsed is { } reference
			&& await mediator.Send(new GetObjectNodeQuery(reference), ct) is AnySharpObject found
				? found
				: null;
}
