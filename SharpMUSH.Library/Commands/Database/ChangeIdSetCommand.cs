using Mediator;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.IdSets;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Adds, removes or replaces ids in a set. See <see cref="IIdSetStore.ChangeIdSetAsync"/>.</summary>
public record ChangeIdSetCommand(IdSetRef Set, IdSelection Ids, IdSetChange Change) : ICommand<Result<IdSetChanged>>;

/// <summary>Defines a set name, owned by an object. See <see cref="IIdSetStore.DefineIdSetAsync"/>.</summary>
public record DefineIdSetCommand(string Name, DBRef Owner) : ICommand<Result<Success>>;

/// <summary>Removes a set name and every set that has it. See <see cref="IIdSetStore.UndefineIdSetAsync"/>.</summary>
public record UndefineIdSetCommand(string Name) : ICommand<bool>;
