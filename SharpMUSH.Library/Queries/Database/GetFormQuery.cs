using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Forms;

namespace SharpMUSH.Library.Queries.Database;

/// <summary>The form kept under <paramref name="Id"/>.</summary>
public record GetFormQuery(string Id) : IQuery<Found<SharpForm>>;
