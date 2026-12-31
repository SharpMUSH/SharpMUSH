using System.Globalization;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;

namespace SharpMUSH.Plugins.Scene.Commands;

/// <summary>
/// <c>ooc &lt;text&gt;</c> — speak out of character to the room, and into the scene when there is one.
///
/// <para>The room hears <c>&lt;OOC&gt; Name: text</c>, or what the scene package's settings make of it
/// (<see cref="OocStyle"/>). As with the usual MUSH OOC commands, a leading
/// <c>:</c> poses (<c>ooc :waves</c> → <c>&lt;OOC&gt; Name waves</c>) and a leading <c>;</c> semiposes
/// (<c>ooc ;'s back</c> → <c>&lt;OOC&gt; Name's back</c>). It is spoken as <c>say</c>/<c>pose</c> are: the
/// room's Speech lock applies, the speaker's SPEECHMOD transforms the words once (with <c>"</c>, <c>:</c>
/// or <c>;</c> as %1), the name is the speech name (NAMEACCENT, MONIKER, <c>Someone</c> for the
/// invisible), and a gagged player cannot use it.</para>
///
/// <para>When the speaker is focused on the active scene in the room they are standing in — the same
/// test the capture hooks apply to a pose — the line is also recorded there through the ordinary pose
/// path, with type and source <c>ooc</c>, and broadcast like any other pose, and the room hears the scene's
/// number in the marker: <c>&lt;OOC · 12&gt; Name: text</c>. The recorded text
/// is exactly the line the room heard, less the <c>&lt;OOC&gt;</c> marker (the type carries it): the speech
/// name, not the scene persona, since out of character is the player speaking. Anywhere else nothing is
/// recorded. The speaker must also hold <c>scene.pose</c> when they speak, re-checked on every line as the
/// scene package's capture hooks do, because focus and membership survive a revoked permission. The rule is
/// the package's own <c>FUN`MAY</c>, evaluated on its Scene Logger as the logger, so a game that redefines
/// it is obeyed here too; without the package it is the package's default, a player holding
/// <c>scene.pose</c>.</para>
///
/// <para>This is the "game's OOC command" the portal's OOC band assumes (design handoff §7.2): the band
/// draws a pose by its type.</para>
/// </summary>
public static class OocCommand
{
	/// <summary>The pose type and source an OOC line is recorded with.</summary>
	public const string Tag = PoseTypes.OutOfCharacter;

	[SharpCommand(Name = "OOC", Switches = ["NOEVAL"], Behavior = CB.Default | CB.NoGagged, MinArgs = 0,
		MaxArgs = 1, ParameterNames = ["message"])]
	public static async ValueTask<Option<CallState>> Ooc(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var mediator = parser.ServiceProvider.GetRequiredService<IMediator>();
		var notifyService = parser.ServiceProvider.GetRequiredService<INotifyService>();
		var communication = parser.ServiceProvider.GetRequiredService<ICommunicationService>();
		var executor = await parser.CurrentState.KnownExecutorObject(mediator);

		var message = await MessageAsync(parser);
		if (IsEmpty(message))
		{
			await notifyService.Notify(executor, "OOC: What do you want to say?", executor);
			return CallState.Empty;
		}

		// Spoken as SAY/POSE/SEMIPOSE are — Speech lock, SPEECHMOD once on the words, the speech name — in
		// the OOC frame; the scene records the line the room heard.
		var scene = await RecordingSceneAsync(parser, executor);
		var style = await SceneLogger.OocStyleAsync(parser.ServiceProvider);
		var (token, words) = Split(message);
		var said = await communication.FramedSpeechAsync(parser, words, token,
			(name, transformed) => Band(Line(name, token, transformed, style), scene?.Id, style));
		if (!said.Admitted) return said.Result;

		if (scene is not null) await RecordAsync(parser, executor, scene, Line(said.Name, token, said.Message, style));
		return said.Result;
	}

	/// <summary>
	/// The speech token a message is spoken with and the words after it: <c>:</c> (pose) and <c>;</c>
	/// (semipose) when it starts with one, else <c>"</c> (say). The token is also what SPEECHMOD sees as %1.
	/// </summary>
	public static (string Token, MString Words) Split(MString message) =>
		message.ToPlainText() switch
		{
			[':', ..] => (":", message.Substring(1)),
			[';', ..] => (";", message.Substring(1)),
			_ => ("\"", message),
		};

	/// <summary>
	/// What was said, without the marker: <c>Name: words</c>, or <c>Name words</c> for <c>:</c>, or
	/// <c>Namewords</c> for <c>;</c>. A game can have <c>Name says, "words"</c> for the first.
	/// </summary>
	public static MString Line(MString name, string token, MString words, OocStyle? style = null) => token switch
	{
		":" => MarkupText.Concat([name, MarkupText.Plain(" "), words]),
		";" => MarkupText.Concat(name, words),
		_ when style is { Says: true } =>
			MarkupText.Concat([name, MarkupText.Plain(" says, \""), words, MarkupText.Plain("\"")]),
		_ => MarkupText.Concat([name, MarkupText.Plain(": "), words]),
	};

	/// <summary>
	/// What the room hears: the line, marked <c>&lt;OOC&gt;</c>, or <c>&lt;OOC · 12&gt;</c> when it goes into scene 12,
	/// or with the game's own marks.
	/// </summary>
	public static MString Band(MString line, string? sceneId = null, OocStyle? style = null) =>
		(style ?? OocStyle.Default).MarkFor(sceneId) is { Length: > 0 } mark
			? MarkupText.Concat(MarkupText.Plain($"{mark} "), line)
			: line;

	/// <summary>True when there is nothing to say, a pose or semipose prefix alone included.</summary>
	public static bool IsEmpty(MString message) =>
		message.ToPlainText().TrimStart() is var text
		&& (text.Length == 0 || (text[0] is ':' or ';' && text[1..].Trim().Length == 0));

	private static async ValueTask<MString> MessageAsync(IMUSHCodeParser parser)
	{
		if (!parser.CurrentState.ArgumentList.TryGet(0, out var argument)) return MarkupText.Empty;

		return parser.CurrentState.Switches.Contains("NOEVAL")
			? argument.Message
			: await argument.ParsedMessage() ?? MarkupText.Empty;
	}

	/// <summary>The scene the speaker's line goes into: the one they are focused on and standing in, if they may pose there.</summary>
	private static async ValueTask<Contracts.Scene?> RecordingSceneAsync(IMUSHCodeParser parser, AnySharpObject executor)
	{
		var sceneService = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var speaker = executor.Object().DBRef.ToString();
		var room = (await executor.Where()).Object().DBRef.ToString();

		return await sceneService.GetCurrentSceneAsync(speaker) is Contracts.Scene focused
			&& await SceneInRoom.ForPlayerAsync(sceneService, room, speaker) is Contracts.Scene here
			&& focused.Id == here.Id
			&& await MayPoseAsync(parser, executor)
			? here
			: null;
	}

	private static async ValueTask RecordAsync(IMUSHCodeParser parser, AnySharpObject executor, Contracts.Scene scene, MString line)
	{
		var sceneService = parser.ServiceProvider.GetRequiredService<ISceneService>();
		var room = (await executor.Where()).Object().DBRef.ToString();

		var recorded = await sceneService.AddPoseAsync(scene.Id, executor.Object().DBRef.ToString(), showAs: string.Empty, room,
			type: Tag, source: Tag, tags: [], MarkupTextSerializer.Serialize(line));
		if (recorded is Contracts.ScenePose pose)
			await SceneBroadcast.PublishSceneEventAsync(parser, scene.Id, "pose", pose);
	}

	private const string PermissionRule = "FUN`MAY";

	/// <summary>
	/// Whether the speaker may be written into a scene: the scene package's <c>FUN`MAY</c> asked for
	/// <c>scene.pose</c>, the rule its capture hooks and verbs re-check on every write, or — when the package or
	/// that attribute is absent — the package's default, <c>cand(hastype(%0,PLAYER),permission(%0,scene.pose))</c>.
	/// </summary>
	private static async ValueTask<bool> MayPoseAsync(IMUSHCodeParser parser, AnySharpObject speaker)
	{
		if (await SceneLogger.FindAsync(parser.ServiceProvider) is { } logger)
		{
			var attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
			if (await attributes.GetAttributeAsync(logger, logger, PermissionRule, IAttributeService.AttributeMode.Read)
				is SharpAttribute[])
			{
				var answer = await attributes.EvaluateAttributeFunctionAsync(parser, logger, logger, PermissionRule,
					new Dictionary<string, CallState>
					{
						["0"] = new(speaker.Object().DBRef.ToString()),
						["1"] = new(ScenePermissions.Pose)
					},
					ignorePermissions: true);
				return IsTrue(answer.ToPlainText());
			}
		}

		return speaker.IsPlayer && await ScenePermissions.AllowsAsync(speaker, ScenePermissions.Pose, ExecutionBudget.CurrentToken);
	}

	/// <summary>MUSH truth: empty, a number equal to zero, and an error (<c>#-…</c>) are false.</summary>
	private static bool IsTrue(string text)
	{
		var value = text.Trim();
		return value.Length != 0
			&& !value.StartsWith("#-", StringComparison.Ordinal)
			&& !(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number == 0);
	}
}
