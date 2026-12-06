using Mediator;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Queries.Database;

/// <summary>The rooms whose drop-to is <paramref name="Destination"/>. See <see cref="IDropToStore"/>.</summary>
/// <remarks>Not <c>ICacheable</c>, like <see cref="GetHomedAtQuery"/>: a listing reads the current set.</remarks>
public record GetDropToSourcesQuery(DBRef Destination) : IStreamQuery<SharpRoom>;
