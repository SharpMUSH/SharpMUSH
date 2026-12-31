namespace SharpMUSH.Plugins.Scene.Common;

/// <summary>
/// How an out-of-character line is written, from the scene package's <c>ooc-mark</c>, <c>ooc-scene-mark</c> and
/// <c>ooc-says</c> settings.
/// </summary>
/// <param name="Mark">What stands before a line said outside a scene.</param>
/// <param name="SceneMark">What stands before a line said in a scene, with <c>%0</c> where the scene's number goes.</param>
/// <param name="Says">Whether speech reads <c>Name says, "words"</c> instead of <c>Name: words</c>.</param>
public sealed record OocStyle(string Mark, string SceneMark, bool Says)
{
	/// <summary>The settings as the scene package ships them.</summary>
	public static OocStyle Default { get; } = new("<OOC>", "<OOC · %0>", Says: false);

	/// <summary>The mark for a line in scene <paramref name="sceneId"/>, or for one outside a scene when it is null.</summary>
	public string MarkFor(string? sceneId) => sceneId is null ? Mark : SceneMark.Replace("%0", sceneId, StringComparison.Ordinal);
}
