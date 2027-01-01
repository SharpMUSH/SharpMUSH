using Microsoft.AspNetCore.Components.Web;

namespace SharpMUSH.Client.Components.Map;

/// <remarks>The keys over the map.</remarks>
public sealed partial class MapEditing
{
	/// <summary>
	/// The keys over the map. Escape ends a drag without drawing, else clears what is selected with the wall tools, else stops drawing, else
	/// clears the choice of several rooms. Delete erases the selected walls, or takes the chosen rooms off the map. Ctrl+Z undoes, and
	/// Ctrl+Shift+Z or Ctrl+Y does it again. Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste what is chosen; while pasting, R turns the copy, and H
	/// and V flip it.
	/// </summary>
	public Task KeyAsync(KeyboardEventArgs e)
	{
		if (!Active && e.Key == "Escape" && map.Details) return map.CloseDetailsAsync();
		if (!Active || screen.Builder is { Reviewing: true }) return Task.CompletedTask;
		var held = e.CtrlKey || e.MetaKey;
		switch (e.Key)
		{
			case "Escape" when Draw.Dragging || Walls.Dragging || Box.Dragging:
				(Draw.Dragging, Walls.Dragging, Box.Dragging) = (false, false, false);
				return Task.CompletedTask;
			case "Escape" when Walls.Selected.Count > 0:
				Walls.Selected.Clear();
				return Task.CompletedTask;
			case "Escape" when Draw.Chosen.Count > 0:
				Draw.Choose([]);
				Note = null;
				return Task.CompletedTask;
			case "Escape" when Draw.Shape is not null || Walls.Shape is not null:
				Draw.Use(null);
				Walls.Use(null);
				Note = null;
				return Task.CompletedTask;
			case "Escape" when Group.Count > 0 || Places.Count > 0:
				Choose([]);
				return Task.CompletedTask;
			case "Delete" or "Backspace" when Walling && Walls.Selected.Count > 0:
				return ChangeWallsAsync(MapWallBrush.Erase);
			case "Delete" when Walling && CutProblem is null && LandChosen().Count > 0:
				return EraseLandAsync();
			case "Delete" when Rooming && (Group.Count > 0 || map.Selected is not null):
				return RemoveChosenAsync();
			case "Delete" when Joining && PlacesChosen().Count > 0:
				return ErasePlacesAsync();
			case "c" or "C" when held && !e.ShiftKey && CanCopy:
				return CopyAsync();
			case "x" or "X" when held && !Rooming && CanCopy && CutProblem is null:
				return CutAsync();
			case "v" or "V" when held && Fits:
				return Draw.Shape == MapDrawShape.Paste ? Task.CompletedTask : UsePasteAsync(MapDrawShape.Paste);
			case "r" or "R" when !held && Draw.Shape == MapDrawShape.Paste:
				TurnCopied(MapTurn.Right);
				return Task.CompletedTask;
			case "h" or "H" when !held && Draw.Shape == MapDrawShape.Paste:
				TurnCopied(MapTurn.FlipAcross);
				return Task.CompletedTask;
			case "v" or "V" when !held && Draw.Shape == MapDrawShape.Paste:
				TurnCopied(MapTurn.FlipDown);
				return Task.CompletedTask;
			case "z" or "Z" when held && !e.ShiftKey:
				return UndoAsync();
			case "z" or "Z" or "y" or "Y" when held:
				return RedoAsync();
			default:
				return Task.CompletedTask;
		}
	}
}
