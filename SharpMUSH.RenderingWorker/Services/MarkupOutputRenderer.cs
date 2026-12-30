using MarkupString.Layout;
using MarkupString.Mxp;
using SharpMUSH.Library.Markup;
using SharpMUSH.Configuration;
using SharpMUSH.Library.Utilities;
using System.Collections.Concurrent;
using System.Text;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.SocketServer.Services;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.RenderingWorker.Services;

public sealed class MarkupOutputRenderer(TerminalPictureStore? pictureStore, ConnectionPictures? connectionPictures)
	: IMarkupOutputRenderer
{
	/// <summary>Connection type value used by the WebSocket gateway when registering connections.</summary>
	public const string WebSocketConnectionType = "websocket";

	/// <summary>
	/// How long a render waits for a picture it does not hold yet before sending the text art in its place.
	/// The connection's later output waits behind it, so this is short; the picture is drawn next time.
	/// </summary>
	public static readonly TimeSpan PictureWait = TimeSpan.FromMilliseconds(1500);

	/// <summary>A renderer that draws no pictures: each is its text art.</summary>
	public MarkupOutputRenderer() : this(null, null)
	{
	}

	public ValueTask<RenderedOutput> RenderAsync(string markup, ConnectionServerService.ConnectionData connection,
		bool prompt = false, CancellationToken ct = default, CommOutput comm = CommOutput.None) =>
		RenderAsync(markup, ContextOf(connection), prompt, ct, comm);

	/// <summary>
	/// <paramref name="markup"/> for <paramref name="connection"/>, waiting up to <see cref="PictureWait"/> for
	/// any picture it would draw that is still being fetched.
	/// </summary>
	public async ValueTask<RenderedOutput> RenderAsync(string markup, RenderContext connection, bool prompt = false,
		CancellationToken ct = default, CommOutput comm = CommOutput.None)
	{
		ct.ThrowIfCancellationRequested();
		var pictures = PicturesFor(connection);
		var rendered = Render(markup, connection, prompt, pictures, comm);

		if (pictures is { Pending.Count: > 0 })
		{
			try
			{
				await Task.WhenAll(pictures.Pending).WaitAsync(PictureWait, ct);
			}
			catch (TimeoutException)
			{
				// Sent as it is; the picture is drawn the next time it is shown.
			}

			if (pictures.Pending.Any(fetch => fetch.IsCompleted))
			{
				pictures = PicturesFor(connection)!;
				rendered = Render(markup, connection, prompt, pictures, comm);
			}
		}

		pictures?.Commit();
		return rendered;
	}

	public RenderedOutput Render(string markup, ConnectionServerService.ConnectionData connection, bool prompt = false) =>
		Render(markup, ContextOf(connection), prompt);

	/// <summary><paramref name="markup"/> for <paramref name="connection"/>, with only the pictures already held.</summary>
	public RenderedOutput Render(string markup, RenderContext connection, bool prompt = false)
	{
		var pictures = PicturesFor(connection);
		var rendered = Render(markup, connection, prompt, pictures);
		pictures?.Commit();
		return rendered;
	}

	private static RenderContext ContextOf(ConnectionServerService.ConnectionData connection) =>
		new(connection.ConnectionType, connection.Capabilities, connection.Preferences, connection.Handle, connection.SessionId);

	/// <summary>
	/// Where this render finds pictures: for a terminal that draws them, the shared store and what this
	/// connection's terminal already holds; for an MXP client that draws <c>&lt;IMAGE&gt;</c>, the store alone,
	/// for the size of each picture, so a figure keeps cells of the picture's shape for the client to draw it
	/// in; otherwise none, and every picture is its text art.
	/// </summary>
	private RenderPictureSource? PicturesFor(RenderContext connection)
	{
		if (pictureStore is null) return null;

		// The MXP client fetches the picture itself; nothing is transmitted, so nothing is remembered as held.
		if (connection.Capabilities.Format == OutputFormat.Mxp && MxpDrawsImages(connection.Capabilities.MxpSupported))
			return new RenderPictureSource(pictureStore, new ConnectionPictures.Sent(), connection.Website);

		if (connectionPictures is null || connection.Capabilities.Format is not (OutputFormat.Ansi or OutputFormat.Mxp)
			|| (connection.Capabilities.Features & TerminalFeatures.Pictures) == 0)
			return null;

		return new RenderPictureSource(pictureStore,
			connectionPictures.For($"{connection.Handle}:{connection.SessionId}",
				connection.Capabilities.Features.HasFlag(TerminalFeatures.MovingPictures)), connection.Website);
	}

	/// <summary>
	/// Whether an MXP client renders <c>&lt;IMAGE&gt;</c>: it said so, or has not been asked yet, which the MXP
	/// render already treats as every element (<see cref="MxpWireFor"/>).
	/// </summary>
	private static bool MxpDrawsImages(string? supported) => MxpSupports(supported, "IMAGE");

	/// <summary>Whether a client follows command links: Pueblo's <c>XCH_CMD</c>, or MXP's <c>&lt;SEND&gt;</c> where it supports it.</summary>
	private static bool FollowsLinks(ProtocolCapabilities capabilities) =>
		capabilities.Format == OutputFormat.Pueblo
		|| capabilities.Format == OutputFormat.Mxp && MxpSupports(capabilities.MxpSupported, "SEND");

	/// <summary>Whether an MXP client renders <paramref name="element"/>: it said so, or has not been asked yet.</summary>
	private static bool MxpSupports(string? supported, string element) =>
		supported is null || supported.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(element, StringComparer.OrdinalIgnoreCase);

	private static RenderedOutput Render(string markup, RenderContext connection, bool prompt, RenderPictureSource? pictures,
		CommOutput comm = CommOutput.None)
	{
		var showSeparators = connection.Preferences?.ShowSeparators == true;
		if (connection.ConnectionType == WebSocketConnectionType)
		{
			// Forward the markup inside the out-of-band envelope; the browser renders it. Untouched, unless the
			// reader asked to see list separators.
			if (showSeparators) markup = MarkupTextSerializer.Serialize(ListSeparators.Show(MarkupTextSerializer.Deserialize(markup)));
			return new RenderedOutput(WebSocketMarkupFrames.Line(markup, comm), ApplyOutputTransform: false);
		}

		var depth = ColorDepthFor(connection.Capabilities, connection.Preferences);
		var ansi = AnsiOptionsFor(connection.Capabilities, depth, pictures);
		// A notice()'s lead without its brackets for a screen reader, and without its tags for everyone.
		var cells = ansi.Pictures is null ? null : PictureCellsFor(ansi, connection.MaxPictureColumns, connection.MaxPictureRows);
		var fetchesItself = connection.Capabilities.Format == OutputFormat.Pueblo
			|| connection.Capabilities.Format == OutputFormat.Mxp && MxpDrawsImages(connection.Capabilities.MxpSupported);
		if (fetchesItself && cells is not null)
		{
			// No cells kept for a picture the client cannot fetch, so its figure keeps the art.
			var measured = cells;
			cells = (image, columns) => ClientFetchedPictures.Resolve(image.Source, connection.Website) is not null
				? measured(image, columns)
				: null;
		}
		var fold = FoldFor(connection.Capabilities, connection.AsciiTranslations);
		var reader = ReaderTheme(connection.Preferences?.Theme);
		var deserialized = MarkupTextSerializer.Deserialize(markup);
		if (showSeparators) deserialized = ListSeparators.Show(deserialized);
		var media = ClientMediaFrames.Wanted(connection.ConnectionType, connection.Capabilities)
			? ClientMediaFrames.From(deserialized)
			: null;
		// Tones are coloured after the layout: a block laid out again is drawn from its own copy of the text, which
		// still holds the tone's span.
		// Notices, badges and callout icons are read after it for the same reason; read before it, their text would be
		// rebuilt without the block it was laid out from.
		var clock = ReaderClockFor(connection.Preferences?.TimeZone);
		var laid = Relayout(deserialized, connection.Capabilities, reader, cells, fold, clock);
		// A moment in the text around the blocks; those inside them were written in the reader's zone as they were laid out.
		if (clock is not null) laid = laid.WithTimesIn(clock.Zone, clock.Now);
		// The same for gradient() text around the blocks, whose colours are blended from theme colours.
		if (reader is not null) laid = laid.WithTones(reader.Tones);
		var ms = ToneMarkup.ForTelnet(NoticeMarkup.ForTelnet(laid, connection.Capabilities.ReadsAloud), reader?.Palette,
			tints: depth is AnsiColorDepth.Xterm256 or AnsiColorDepth.TrueColor);
		// The blocks were folded as they were laid out; this is the text around them.
		if (fold is not null) ms = fold.Fold(ms);
		if (fetchesItself) ms = ClientFetchedPictures.Fetchable(ms, connection.Website);
		// A terminal that draws no pictures is sent their addresses, unless its reader wants the descriptions.
		else if (connection.Capabilities.Format == OutputFormat.Ansi && ansi.Pictures is null && !connection.Capabilities.ShowsAltText)
			ms = PictureAddresses.Shown(ms, connection.Website);
		var text = connection.Capabilities.Format switch
		{
			OutputFormat.Pueblo => ms.Render(MarkupFormat.Pueblo, WireFor(depth)),
			OutputFormat.Mxp => ms.Render(MarkupFormat.Mxp, MxpWireFor(connection.Capabilities.MxpSupported, depth).WithAnsiOutput(ansi)),
			// The ANSI render for everything else, which maps a command link or a tagwrap() span to its
			// ANSI equivalent, or to plain text when it has none. A client that negotiated neither
			// Pueblo nor MXP must never see a literal tag.
			_ => ms.Render(MarkupFormat.Ansi, AnsiWireFor(ansi))
		};

		text = NormalizeLineEnding(text);

		// A Pueblo client renders the stream as HTML, where the CRLF the telnet layer puts after each
		// message is whitespace: without a break of its own every message would run into the next.
		// PennMUSH ends a line the same way in HTML mode (queue_eol, src/notify.c). A prompt gets none —
		// what follows it is the player's own typing, on the same line.
		if (connection.Capabilities.Format == OutputFormat.Pueblo && !prompt
			&& !text.EndsWith(PuebloLineBreak, StringComparison.Ordinal))
		{
			text += PuebloLineBreak;
		}

		return new RenderedOutput(Encoding.UTF8.GetBytes(text), ApplyOutputTransform: true, media);
	}

	/// <summary>
	/// The reader's zone and the time now, for writing each <c>when()</c> moment as they read it, or null when they set no
	/// zone (or one that no longer reads), which leaves each moment in the zone its author gave.
	/// </summary>
	private static ReaderClock? ReaderClockFor(string? zone) =>
		zone is { Length: > 0 } && TimeMarkup.TryParseZone(zone, out var found) ? new ReaderClock(found, DateTimeOffset.UtcNow) : null;

	/// <summary>
	/// For a connection not written in UTF-8, the fold that replaces each character it cannot show: the game's
	/// <c>ascii_translations</c> first, then the built-in stand-ins, keeping what Latin-1 has for a client that
	/// reads it. Null for a connection written in UTF-8.
	/// </summary>
	public static AsciiFold? FoldFor(ProtocolCapabilities capabilities, IReadOnlyDictionary<string, string>? translations)
	{
		if (capabilities.Utf8) return null;
		var latin1 = capabilities.OutputCharset == TerminalCharsets.Latin1;
		if (translations is null or { Count: 0 }) return latin1 ? Latin1Fold : AsciiFold.Default;

		// The game changes them rarely and every connection shares them; past a handful, start again.
		if (Folds.Count > 16) Folds.Clear();
		return Folds.GetOrAdd((AsciiTranslations.Fingerprint(translations), latin1), static (key, translations) =>
		{
			// The engine refuses an entry that cannot work, so one here is from before that check: it is left out
			// rather than costing the rest.
			var usable = translations.Where(pair => AsciiTranslations.Problem(pair.Key, pair.Value) is null);
			return new AsciiFold(usable, key.Latin1);
		}, translations);
	}

	private static readonly AsciiFold Latin1Fold = new(latin1: true);

	private static readonly ConcurrentDictionary<(string Translations, bool Latin1), AsciiFold> Folds = new();

	/// <summary>
	/// <paramref name="text"/> with each intact layout block (<c>box()</c>, <c>flex()</c>, ...) laid out
	/// for this client: an automatic-width block at the width it reported, box drawing as ASCII and its text
	/// folded (<paramref name="fold"/>) for a client without UTF-8, the content alone in reading order for a
	/// screen reader, and under the player's <c>@theme</c>, which sits over the game's look and under a
	/// layout's own theme, and colours a gradient stop that names one of its colours. A Pueblo client, and an MXP client
	/// that follows <c>&lt;SEND&gt;</c>, are shown what <c>iflink()</c> keeps for clients that follow links. The browser
	/// lays blocks out itself, so this is for every other connection.
	/// </summary>
	private static MarkupText Relayout(MarkupText text, ProtocolCapabilities capabilities, ReaderLook? reader,
		Func<ImageMarkup, int, PictureCells?>? pictures, AsciiFold? fold, ReaderClock? clock = null)
	{
		if (text.Runs.IsDefaultOrEmpty) return text;

		var links = FollowsLinks(capabilities);
		var context = fold is not null || capabilities.ReadsAloud || reader is not null || pictures is not null || links || clock is not null
			? new LayoutContext
			{
				AsciiOnly = fold is not null,
				Fold = fold,
				Linear = capabilities.ReadsAloud,
				Theme = reader?.Look ?? LayoutTheme.Default,
				Tones = reader?.Tones,
				Pictures = pictures,
				Links = links,
				Clock = clock
			}
			: LayoutContext.Default;
		return BlockLayout.Relayout(text, capabilities.Width, context);
	}

	/// <summary>
	/// The cells a figure's picture takes for a client that draws it: none for a picture not held (the
	/// figure keeps its text art), otherwise as wide as it was asked for, but no wider than the picture is
	/// at one pixel a pixel or than the configured column limit, and short enough to keep within
	/// the configured row limit at its own shape.
	/// </summary>
	private static Func<ImageMarkup, int, PictureCells?> PictureCellsFor(AnsiOutputOptions options, int maxColumns, int maxRows) => (image, columns) =>
	{
		if (columns <= 0 || options.Pictures is not { } source || !source.TryGetPicture(image, out var picture)) return null;

		maxColumns = Math.Clamp(maxColumns, 1, 2000);
		maxRows = Math.Clamp(maxRows, 1, 1000);
		var size = (source as RenderPictureSource)?.OriginalSize(image) ?? (picture.Width, picture.Height);
		var natural = Math.Max(1, (size.Width + options.CellWidth - 1) / options.CellWidth);
		var cells = PictureCells.Fit(size.Width, size.Height, Math.Min(Math.Min(columns, natural), maxColumns),
			options.CellWidth, options.CellHeight);
		if (cells.Rows <= maxRows) return cells;

		var narrower = (int)Math.Floor((double)maxRows * size.Width * options.CellHeight / ((double)size.Height * options.CellWidth));
		return narrower < 1 ? null : PictureCells.Fit(size.Width, size.Height, narrower, options.CellWidth, options.CellHeight);
	};

	/// <summary>
	/// What an ANSI client is sent: colour at <paramref name="depth"/>, the terminal features it has, and the
	/// pictures <paramref name="pictures"/> holds when it draws them.
	/// </summary>
	private static AnsiOutputOptions AnsiOptionsFor(ProtocolCapabilities capabilities, AnsiColorDepth depth,
		RenderPictureSource? pictures) =>
		new(depth, capabilities.Format == OutputFormat.Ansi
			|| capabilities.Format == OutputFormat.Mxp && !MxpDrawsImages(capabilities.MxpSupported)
			? capabilities.Features : TerminalFeatures.None)
		{
			Terminal = capabilities.Terminal,
			Pictures = pictures,
			CellWidth = capabilities.CellWidth > 0 ? capabilities.CellWidth : 10,
			CellHeight = capabilities.CellHeight > 0 ? capabilities.CellHeight : 20
		};

	/// <summary>
	/// The registry for an ANSI client: shared across connections sent the same colour and features, and made
	/// for the one render when it draws pictures, since the picture source belongs to that render.
	/// </summary>
	private static MarkupRegistry AnsiWireFor(AnsiOutputOptions options) =>
		options.Pictures is not null
			? MarkupRegistry.Default.WithAnsiOutput(options)
			: AnsiWires.GetOrAdd((options.ColorDepth, options.Features),
				static key => MarkupRegistry.Default.WithAnsiOutput(new AnsiOutputOptions(key.Depth, key.Features)));

	private static readonly ConcurrentDictionary<(AnsiColorDepth Depth, TerminalFeatures Features), MarkupRegistry> AnsiWires = new();

	/// <summary>A reader's theme: its colours, for <c>tone()</c>, and the layout theme it makes.</summary>
	private sealed record ReaderLook(ThemePalette Palette, LayoutTheme Look)
	{
		/// <summary>Its colour for each theme colour a gradient stop names; a stop keeps its own where the theme has none.</summary>
		public Func<ThemeRole, IColorMarkup?> Tones { get; } = role => Palette[role] is { } color ? AnsiTheme.Paint(color) : null;
	}

	/// <summary>Each theme a player has set, as the look it makes, or null for one that no longer reads.</summary>
	private static readonly ConcurrentDictionary<string, ReaderLook?> ReaderThemes = new(StringComparer.Ordinal);

	/// <summary>The look <paramref name="theme"/> makes, or null for none.</summary>
	private static ReaderLook? ReaderTheme(string? theme)
	{
		if (string.IsNullOrWhiteSpace(theme)) return null;
		// A handful of themes are in use at once; past that, start again rather than grow without bound.
		if (ReaderThemes.Count > 256) ReaderThemes.Clear();
		return ReaderThemes.GetOrAdd(theme, static spec =>
		{
			// The engine sends only themes that read, but a theme is the player's own text: one that
			// fails here, however it fails, leaves their output in the game's theme rather than stopping it.
			try
			{
				return ThemePalette.TryParse(spec, out var palette, out _) ? new ReaderLook(palette!, palette!.ToLayoutTheme()) : null;
			}
			catch (Exception)
			{
				return null;
			}
		});
	}

	/// <summary>
	/// The colour this connection is sent, from <see cref="TerminalCapabilityReader.ResolveColorStyle"/>, the
	/// calculation the engine also uses for <c>terminfo()</c> and <c>SOCKSET</c>, so what goes on the wire and
	/// what the player is told cannot drift apart.
	/// <para>
	/// A player flag and a negotiated terminal capability are both claims that the client can display
	/// something, so they are unioned: whichever says yes wins, and the deepest rung either of them reaches is
	/// the one used. Neither can veto the other, because a flag that is <i>not</i> set is indistinguishable from
	/// one nobody has thought about. Refusing colour is <c>SOCKSET colorstyle</c>'s job, and a pin from it
	/// overrides everything, including the screen-reader default.
	/// </para>
	/// </summary>
	private static AnsiColorDepth ColorDepthFor(ProtocolCapabilities capabilities, PlayerOutputPreferences? preferences) =>
		TerminalCapabilityReader.ResolveColorStyle(
			capabilities.ColorStylePin,
			new TerminalCapabilities(
				Ansi: capabilities.SupportsAnsi,
				Xterm256: capabilities.SupportsXterm256,
				Truecolor: capabilities.SupportsTruecolor,
				Utf8: capabilities.Utf8,
				ScreenReader: capabilities.ReadsAloud),
			preferences is null
				? null
				: new PlayerColorFlags(preferences.AnsiEnabled, preferences.ColorEnabled,
					preferences.Xterm256Enabled, preferences.TruecolorEnabled)) switch
		{
			ColorStyles.Plain => AnsiColorDepth.None,
			ColorStyles.Hilite => AnsiColorDepth.Attributes,
			ColorStyles.Xterm256 => AnsiColorDepth.Xterm256,
			ColorStyles.Truecolor => AnsiColorDepth.TrueColor,
			_ => AnsiColorDepth.Standard
		};

	/// <summary>
	/// The registry that renders Pueblo at <paramref name="depth"/>. Pueblo has its own links, so a link's
	/// colour part is written without OSC 8. Built on first use because <see cref="MarkupRegistry.Default"/> is installed at
	/// startup, after this type loads, and shared, since a registry is immutable.
	/// </summary>
	private static MarkupRegistry WireFor(AnsiColorDepth depth) =>
		WiresByDepth.GetOrAdd(depth, static depth => MarkupRegistry.Default.WithAnsiOutput(depth, hyperlinks: false));

	private static readonly ConcurrentDictionary<AnsiColorDepth, MarkupRegistry> WiresByDepth = new();

	/// <summary>The break a Pueblo client reads as the end of a line.</summary>
	private const string PuebloLineBreak = "<BR>";

	/// <summary>
	/// One registry per set of answers and colour depth, since a registry is immutable and connections that
	/// answered the same thing — which most clients of the same make do — can share one.
	/// </summary>
	private static readonly ConcurrentDictionary<(string? Supported, AnsiColorDepth Depth), MarkupRegistry> MxpWires = new();

	/// <summary>
	/// The registry for an MXP connection whose client answered <paramref name="supported"/>: the elements it
	/// named and nothing else, every line opened in secure mode (which an MXP client needs before it reads the
	/// tags on that line), and colour at <paramref name="depth"/>. A sound it did not answer about writes
	/// nothing, and a frame it did not answer about leaves the text that would have gone in it where the player
	/// can read it.
	/// </summary>
	/// <param name="supported">
	/// The elements the client said it renders, space separated. Empty while the question is outstanding
	/// or when the client never answered. Null when it was never asked — a connection negotiated before
	/// this server asked — in which case every element is written, which is what such a client is owed.
	/// </param>
	/// <param name="depth">The colour the connection is sent.</param>
	private static MarkupRegistry MxpWireFor(string? supported, AnsiColorDepth depth) =>
		MxpWires.GetOrAdd((supported, depth), static key =>
		{
			var registry = key.Supported is null
				? MarkupRegistry.Default
				: MarkupRegistry.Default.WithMxp(new HashSet<string>(
					key.Supported.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase).Contains);

			return registry.WithMxpSecureLines().WithAnsiOutput(key.Depth, hyperlinks: false);
		});

	/// <summary>
	/// Normalizes line endings to \r\n and trims any trailing newline (mirrors the legacy
	/// NotifyService behavior that previously produced telnet bytes).
	/// </summary>
	private static string NormalizeLineEnding(string text)
	{
		var trimmed = text.TrimEnd('\r', '\n');

		if (!trimmed.Contains('\n'))
		{
			return trimmed;
		}

		// Each line gives up the \r a CRLF already left on it, so the join never doubles the pair. A \r
		// that precedes anything else is ordinary text.
		return string.Join("\r\n", trimmed.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line));
	}
}
