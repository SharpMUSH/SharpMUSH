using System.Text;
using MarkupString;
using Mediator;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

/// <summary>
/// What <c>objmem()</c> and <c>playermem()</c> count. PennMUSH's <c>mem_usage</c> (src/wiz.c:2187) adds the
/// object's name, each attribute's stored value and each lock's key to the sizes of its C structs. SharpMUSH
/// has no such structs, so it counts only what the object holds: the bytes of its name, of each attribute's
/// name and value (with its colour as ANSI codes, as PennMUSH stores it), and of each lock's name and key, all as UTF-8.
/// </summary>
internal static class ObjectMemory
{
	public static async ValueTask<long> BytesHeldAsync(IMediator mediator, SharpObject obj, CancellationToken cancellationToken)
		=> NameBytes(obj) + await ContentBytesAsync(mediator, obj, cancellationToken);

	/// <summary>The object's name alone: what RhostMUSH's <c>size(&lt;player&gt;, 1)</c> counts per object.</summary>
	public static long NameBytes(SharpObject obj) => Encoding.UTF8.GetByteCount(obj.Name);

	private static async ValueTask<long> ContentBytesAsync(IMediator mediator, SharpObject obj, CancellationToken cancellationToken)
	{
		long bytes = 0;

		await foreach (var held in mediator.CreateStream(
			new GetAttributesQuery(obj.DBRef, "**", false, IAttributeService.AttributePatternMode.Wildcard), cancellationToken))
		{
			var attribute = held.Attribute;
			bytes += Encoding.UTF8.GetByteCount(attribute.LongName)
				+ Encoding.UTF8.GetByteCount((attribute.StoredValue?.Value ?? attribute.Value).Render(MarkupFormat.Ansi));
		}

		foreach (var (name, data) in obj.Locks)
		{
			bytes += Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(data.LockString);
		}

		return bytes;
	}

	/// <summary>
	/// <c>playermem()</c>: every object <paramref name="owner"/> owns, the player included. Without
	/// <paramref name="withContents"/>, only their names (RhostMUSH's <c>size(&lt;player&gt;, 1)</c>).
	/// </summary>
	public static async ValueTask<long> BytesOwnedAsync(IMediator mediator, DBRef owner, CancellationToken cancellationToken,
		bool withContents = true)
	{
		long total = 0;
		await foreach (var owned in mediator.CreateStream(
			new GetFilteredObjectsQuery(new ObjectSearchFilter { Owner = owner }), cancellationToken))
		{
			total += withContents ? await BytesHeldAsync(mediator, owned, cancellationToken) : NameBytes(owned);
		}

		return total;
	}
}
