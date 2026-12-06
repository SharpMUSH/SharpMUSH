using System.Globalization;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Implementation.Common;

internal static class ConnectionOrder
{
	/// <summary>
	/// Every connection, in PennMUSH's <c>descriptor_list</c> order: a new descriptor goes on the front of the list,
	/// so <c>WHO</c>, <c>DOING</c>, <c>SESSION</c>, <c>lwho()</c> and <c>lports()</c> show the newest connection first.
	/// Two opened in the same millisecond go by handle, the later one first.
	/// </summary>
	public static IAsyncEnumerable<IConnectionService.ConnectionData> GetAllNewestFirst(this IConnectionService connections)
		=> connections.GetAll()
			.OrderByDescending(connection => long.TryParse(connection.Metadata.GetValueOrDefault("ConnectionStartTime"),
				CultureInfo.InvariantCulture, out var opened) ? opened : long.MinValue)
			.ThenByDescending(connection => connection.Handle);
}
