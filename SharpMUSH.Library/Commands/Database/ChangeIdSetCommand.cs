using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Adds, removes or replaces ids in a set. See <see cref="IIdSetStore.ChangeIdSetAsync"/>.</summary>
public record ChangeIdSetCommand(IdSetRef Set, IdSelection Ids, IdSetChange Change) : ICommand<Result<IdSetChanged>>;

/// <summary>Gives a set to an object, which then decides who controls it. See <see cref="IIdSetStore.SetIdSetOwnerAsync"/>.</summary>
public record SetIdSetOwnerCommand(IdSetRef Set, DBRef Owner) : ICommand<Result<Success>>;
