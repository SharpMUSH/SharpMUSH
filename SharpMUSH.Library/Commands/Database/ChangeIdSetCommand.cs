using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Adds, removes or replaces ids in a set. See <see cref="IIdSetStore.ChangeIdSetAsync"/>.</summary>
public record ChangeIdSetCommand(IdSetRef Set, IdSelection Ids, IdSetChange Change) : ICommand<Result<IdSetChanged>>;

/// <summary>Moves a set's ids to another name on the same holder. See <see cref="IIdSetStore.RenameIdSetAsync"/>.</summary>
public record RenameIdSetCommand(IdSetRef Set, string Name) : ICommand;
