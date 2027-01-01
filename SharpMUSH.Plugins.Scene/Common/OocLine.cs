using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Plugins.Scene.Common;

/// <summary>
/// Writes one out-of-character line the way the game has it: the scene package's <c>FUN`OOC`DRAW</c>, which calls the
/// game's own <c>OOC`LINE</c> when there is one, with the colour its <c>FUN`OOC`TONE</c> gives each reader. Without the
/// package, or when its code fails, the line is <see cref="Default"/>.
/// </summary>
public sealed class OocLine
{
	private const string DrawRule = "FUN`OOC`DRAW";
	private const string ToneRule = "FUN`OOC`TONE";

	private readonly IMUSHCodeParser _parser;
	private readonly IAttributeService _attributes;
	private readonly IConnectionService _connections;
	private readonly AnySharpObject? _logger;
	private readonly string _token;
	private readonly string? _sceneId;

	/// <summary>The line as the room hears it, for each colour asked for so far.</summary>
	private readonly Dictionary<string, MString> _heard = new(StringComparer.OrdinalIgnoreCase);

	private OocLine(IMUSHCodeParser parser, AnySharpObject? logger, string token, string? sceneId)
	{
		_parser = parser;
		_attributes = parser.ServiceProvider.GetRequiredService<IAttributeService>();
		_connections = parser.ServiceProvider.GetRequiredService<IConnectionService>();
		_logger = logger;
		_token = token;
		_sceneId = sceneId;
	}

	/// <summary>
	/// For a line spoken with <paramref name="token"/> (<c>"</c>, <c>:</c> or <c>;</c>), into scene
	/// <paramref name="sceneId"/> or, when it is null, into none.
	/// </summary>
	public static async ValueTask<OocLine> ForAsync(IMUSHCodeParser parser, string token, string? sceneId)
	{
		var logger = await SceneLogger.FindAsync(parser.ServiceProvider);
		var drawn = logger is not null && await parser.ServiceProvider.GetRequiredService<IAttributeService>()
			.GetAttributeAsync(logger, logger, DrawRule, IAttributeService.AttributeMode.Read) is SharpAttribute[];
		return new OocLine(parser, drawn ? logger : null, token, sceneId);
	}

	/// <summary>What <paramref name="hearer"/> hears. Only a connected player has a colour of their own.</summary>
	public async ValueTask<MString> HeardAsync(MString name, MString words, AnySharpObject hearer)
	{
		var tone = await ToneAsync(hearer);
		if (_heard.TryGetValue(tone, out var line)) return line;
		return _heard[tone] = await DrawAsync(name, words, marked: true, tone);
	}

	/// <summary>What a scene keeps: the line without its mark.</summary>
	public ValueTask<MString> RecordedAsync(MString name, MString words) => DrawAsync(name, words, marked: false, string.Empty);

	/// <summary>
	/// The line with no scene package: <c>&lt;OOC&gt; Name: words</c>, or <c>&lt;OOC · 12&gt;</c> in scene 12. <c>:</c>
	/// makes it <c>Name words</c> and <c>;</c> <c>Namewords</c>. <paramref name="marked"/> is false for what a scene keeps.
	/// </summary>
	public static MString Default(MString name, string token, MString words, bool marked, string? sceneId)
	{
		var line = MarkupText.Concat([name, MarkupText.Plain(token switch { ":" => " ", ";" => "", _ => ": " }), words]);
		return marked ? MarkupText.Concat(MarkupText.Plain(sceneId is null ? "<OOC> " : $"<OOC · {sceneId}> "), line) : line;
	}

	private async ValueTask<MString> DrawAsync(MString name, MString words, bool marked, string tone) =>
		await CallAsync(DrawRule, CallbackArguments.Of(
			("mark", MarkupText.Plain(marked ? "1" : "0")),
			("scene", MarkupText.Plain(_sceneId ?? string.Empty)),
			("tone", MarkupText.Plain(tone)),
			("name", name),
			("words", words),
			("how", MarkupText.Plain(_token switch { ":" => "pose", ";" => "semipose", _ => "say" })))) is { Length: > 0 } line
			? line
			: Default(name, _token, words, marked, _sceneId);

	private async ValueTask<string> ToneAsync(AnySharpObject hearer) =>
		hearer.IsPlayer && await _connections.IsConnected(hearer)
			&& await CallAsync(ToneRule, CallbackArguments.Of(("reader", MarkupText.Plain(hearer.Object().DBRef.ToString())))) is { } tone
			? tone.ToPlainText().Trim()
			: string.Empty;

	/// <summary>What the logger's <paramref name="rule"/> gives, run as the logger; null without one or when it fails.</summary>
	private async ValueTask<MString?> CallAsync(string rule, Dictionary<string, CallState> arguments)
	{
		if (_logger is null) return null;
		var result = await _attributes.EvaluateAttributeFunctionResultAsync(_parser, _logger, _logger, rule, arguments,
			ignorePermissions: true);
		return result.HadErrors || result.Message.ToPlainText().StartsWith("#-", StringComparison.Ordinal) ? null : result.Message;
	}
}
