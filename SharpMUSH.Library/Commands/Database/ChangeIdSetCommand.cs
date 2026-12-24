using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Adds, removes or replaces ids in a set. See <see cref="IIdSetStore.ChangeIdSetAsync"/>.</summary>
public record ChangeIdSetCommand(IdSetRef Set, IdSelection Ids, IdSetChange Change) : ICommand<Result<IdSetChanged>>;
