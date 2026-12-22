using Mediator;
using SharpMUSH.Library.Models.Forms;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Keeps <paramref name="Form"/> under its id, unless one is already kept there.</summary>
public record SaveFormCommand(SharpForm Form) : ICommand;
