using System.Net;
using System.Text;
using MarkupString.Layout;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.Utilities;
using SharpMUSH.RenderingWorker.Services;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.SocketServer.Services;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// What the rendering worker sends a terminal beyond colour: links where the terminal reads them, and
/// pictures drawn in a figure's cells where it draws them, sent to each connection once.
/// </summary>
public class TerminalFeatureRenderingTests
{
	/// <summary>A 1x1 opaque PNG.</summary>
	private static readonly byte[] Png = Convert.FromBase64String(
		"iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

	/// <summary>A 4x2 GIF of two frames: red for 100ms, then blue for 250ms.</summary>
	private static readonly byte[] MovingGif = Convert.FromBase64String(
		"R0lGODlhBAACAIEAAP8AAAAAAAAAAAAAACH/C05FVFNDQVBFMi4wAwEAAAAh+QQACgAAACwAAAAABAACAAAIBwABCBwoMCAAIfkEARkAAQAsAAAAAAQAAgCBAAD/AAAAAAAAAAAACAcAAQgcKDAgADs=");

	private static readonly byte[] WebP = Convert.FromBase64String(
		"UklGRh4AAABXRUJQVlA4TBIAAAAvAQAAEA8Q87//D/wPBxnR/wA=");

	private const string KittyStart = "\u001b_G";
	private const string KittyPlaceholder = "\U0010EEEE";

	private sealed class PictureHandler(HttpStatusCode status, byte[]? picture = null) : HttpMessageHandler
	{
		public int Requests;
		public Uri? LastAddress;

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref Requests);
			LastAddress = request.RequestUri;
			return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(picture ?? Png) });
		}
	}

	private static RenderContext Context(ProtocolCapabilities capabilities, string session = "s") =>
		new("telnet", capabilities, null, Handle: 7, SessionId: session);

	private static string FigureMarkup(string source) => MarkupTextSerializer.Serialize(ServerLayout.Build(
		new Figure(new ImageMarkup(source, "a cat"), MarkupText.Plain("(=^.^=)")), 40, ServerLayout.DefaultLook));

	private static async Task<string> RenderAsync(MarkupOutputRenderer renderer, string markup, RenderContext context) =>
		Encoding.UTF8.GetString((await renderer.RenderAsync(markup, context)).Data);

	[Test]
	public async Task WebPDecodesToStraightRgba()
	{
		var picture = TerminalPictureStore.Decode(WebP);
		await Assert.That(picture.Width).IsEqualTo(2);
		await Assert.That(picture.Height).IsEqualTo(1);
		await Assert.That(picture.Rgba.Span.SequenceEqual(new byte[] { 255, 0, 0, 128, 0, 0, 255, 255 })).IsTrue();
	}

	[Test]
	public async Task InvalidWebPIsRejected()
	{
		await Assert.That(() => TerminalPictureStore.Decode(WebP[..20])).Throws<InvalidDataException>();
	}

	[Test]
	[Arguments(TerminalGraphics.Iterm2, "\u001b]1337;")]
	[Arguments(TerminalGraphics.Sixel, "\u001bP")]
	public async Task MxpWithoutImageFallsBackToTerminalGraphics(string graphics, string sequence)
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.OK, WebP));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(Format: OutputFormat.Mxp, MxpSupported: "SOUND", SupportsTruecolor: true,
			Pins: new TerminalPins(Graphics: graphics)));
		var output = await RenderAsync(renderer, FigureMarkup("https://pictures.example/cat.webp"), context);
		await Assert.That(output).Contains(sequence).And.DoesNotContain("<IMAGE");
	}

	/// <summary>
	/// MudForge on a one-click install: MXP without IMAGE, so the terminal draws the game's own picture, and no
	/// <c>Rendering:ImageBaseAddress</c>. The picture is fetched from the game's web address.
	/// </summary>
	[Test]
	[Arguments(TerminalGraphics.Iterm2, "\u001b]1337;")]
	[Arguments(TerminalGraphics.Sixel, "\u001bP")]
	public async Task MxpWithoutImage_DrawsTheGamesOwnPictureFromItsWebsite(string graphics, string sequence)
	{
		var guarded = new PictureHandler(HttpStatusCode.OK, WebP);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, guarded);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = new RenderContext("telnet", new ProtocolCapabilities(Format: OutputFormat.Mxp, MxpSupported: "SOUND",
			SupportsTruecolor: true, Pins: new TerminalPins(Graphics: graphics)), null, Handle: 7, SessionId: "s",
			Website: "https://game.example");

		var output = await RenderAsync(renderer, FigureMarkup("/assets/cat.webp"), context);

		await Assert.That(output).Contains(sequence).And.DoesNotContain("<IMAGE");
		await Assert.That(guarded.LastAddress?.AbsoluteUri).IsEqualTo("https://game.example/assets/cat.webp");
	}

	[Test]
	public async Task ARelativeAddress_IsFetchedFromTheWebsiteThroughTheGuard()
	{
		var guarded = new PictureHandler(HttpStatusCode.OK);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, guarded);

		store.TryGet("/assets/cat.png", "https://game.example/", out _, out var pending);
		if (pending is not null) await pending;

		await Assert.That(guarded.LastAddress?.AbsoluteUri).IsEqualTo("https://game.example/assets/cat.png");
		await Assert.That(store.TryGet("/assets/cat.png", "https://game.example/", out var picture, out _)).IsTrue();
		await Assert.That(picture).IsNotNull();
		await Assert.That(store.TryGet("//elsewhere.example/cat.png", "https://game.example/", out _, out var other)).IsFalse();
		await Assert.That(other is null).IsTrue().Because("\"//host\" names another host, not one of the game's pictures");
	}

	[Test]
	public async Task TheImageBaseAddress_WinsOverTheWebsite()
	{
		var guarded = new PictureHandler(HttpStatusCode.OK);
		var local = new PictureHandler(HttpStatusCode.OK);
		using var store = new TerminalPictureStore("http://game.internal:8080/", 1 << 20,
			NullLogger<TerminalPictureStore>.Instance, guarded, local);

		store.TryGet("/assets/cat.png", "https://game.example/", out _, out var pending);
		if (pending is not null) await pending;

		await Assert.That(local.LastAddress?.AbsoluteUri).IsEqualTo("http://game.internal:8080/assets/cat.png");
		await Assert.That(guarded.Requests).IsEqualTo(0);
	}

	[Test]
	public async Task Kitty_SendsThePictureOnceThenOnlyItsPlaceholders()
	{
		var handler = new PictureHandler(HttpStatusCode.OK);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(SupportsTruecolor: true, Pins: new TerminalPins(Graphics: TerminalGraphics.Kitty)));
		var markup = FigureMarkup("https://pictures.example/cat.png");

		var first = await RenderAsync(renderer, markup, context);
		var second = await RenderAsync(renderer, markup, context);
		var otherConnection = await RenderAsync(renderer, markup, Context(context.Capabilities, session: "other"));

		await Assert.That(first).Contains(KittyStart).And.Contains(KittyPlaceholder);
		await Assert.That(second).DoesNotContain(KittyStart).And.Contains(KittyPlaceholder);
		await Assert.That(otherConnection).Contains(KittyStart).Because("each terminal holds its own images");
		await Assert.That(handler.Requests).IsEqualTo(1).Because("the picture is fetched once for everyone");
	}

	[Test]
	[Arguments(TerminalGraphics.Kitty, false, "a=f", false)]
	[Arguments(TerminalGraphics.Kitty, true, "a=f", true)]
	[Arguments(TerminalGraphics.Iterm2, false, "R0lGOD", false)]
	[Arguments(TerminalGraphics.Iterm2, true, "R0lGOD", true)]
	public async Task AMovingPicture_PlaysOnlyWithAnimationOn(string graphics, bool animation, string moving, bool plays)
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.OK, MovingGif));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(SupportsTruecolor: true,
			Pins: new TerminalPins(Graphics: graphics, Animation: animation)));

		var text = await RenderAsync(renderer, FigureMarkup("https://pictures.example/cat.gif"), context);

		await Assert.That(text.Contains(moving)).IsEqualTo(plays);
		await Assert.That(text).DoesNotContain("(=^.^=)").Because("the first frame is drawn either way");
	}

	[Test]
	public async Task TurningAnimationOnOrOff_SendsThePictureAgain()
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.OK, MovingGif));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var markup = FigureMarkup("https://pictures.example/cat.gif");
		RenderContext With(bool animation) => Context(new ProtocolCapabilities(SupportsTruecolor: true,
			Pins: new TerminalPins(Graphics: TerminalGraphics.Kitty, Animation: animation)));

		var still = await RenderAsync(renderer, markup, With(false));
		var moving = await RenderAsync(renderer, markup, With(true));
		var stillAgain = await RenderAsync(renderer, markup, With(false));

		await Assert.That(still).Contains(KittyStart).And.DoesNotContain("a=f");
		await Assert.That(moving).Contains("a=f").Because("the terminal holds the still picture, not its frames");
		await Assert.That(stillAgain).Contains(KittyStart).And.DoesNotContain("a=f")
			.Because("the still picture replaces the moving one, which would otherwise keep playing");
	}

	[Test]
	public async Task AMovingPicture_CountsEveryFrameAgainstTheCache()
	{
		var picture = TerminalPictureStore.Decode(MovingGif);

		await Assert.That(TerminalPictureStore.SizeOf(picture)).IsEqualTo(2L * 4 * 2 * 4);
	}

	[Test]
	public async Task APictureThatCannotBeFetched_IsItsTextArt()
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.NotFound));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(Pins: new TerminalPins(Graphics: TerminalGraphics.Kitty)));

		var text = await RenderAsync(renderer, FigureMarkup("https://pictures.example/missing.png"), context);

		await Assert.That(text).Contains("(=^.^=)").And.DoesNotContain(KittyPlaceholder);
	}

	[Test]
	public async Task ARelativeAddress_IsNotFetchedWithoutAnImageBaseAddress()
	{
		var handler = new PictureHandler(HttpStatusCode.OK);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);

		await Assert.That(store.TryGet("/pictures/cat.png", out _, out var pending)).IsFalse();
		await Assert.That(pending is null).IsTrue();
		await Assert.That(handler.Requests).IsEqualTo(0);
	}

	[Test]
	public async Task OnlyTheGamesExactOrigin_IsFetchedWithoutTheGuard()
	{
		var guarded = new PictureHandler(HttpStatusCode.OK);
		var local = new PictureHandler(HttpStatusCode.OK, WebP);
		using var store = new TerminalPictureStore("http://game.example:8080/", 1 << 20,
			NullLogger<TerminalPictureStore>.Instance, guarded, local);

		foreach (var source in new[]
			{
				"/pictures/cat.png", "https://game.example:8080/cat.png", "http://game.example:9000/cat.png",
				"http://game.example/cat.png"
			})
		{
			store.TryGet(source, out _, out var pending);
			if (pending is not null) await pending;
		}

		await Assert.That(local.Requests).IsEqualTo(1).Because("only the relative address is on the game's origin");
		await Assert.That(guarded.Requests).IsEqualTo(3).Because("another scheme or port is someone else's server");
	}

	/// <summary>A game WebP is decoded directly, without requiring the portal's PNG endpoint.</summary>
	[Test]
	public async Task AGameWebpPicture_IsFetchedDirectly()
	{
		var local = new PictureHandler(HttpStatusCode.OK, WebP);
		using var store = new TerminalPictureStore("http://game.example:8080/", 1 << 20,
			NullLogger<TerminalPictureStore>.Instance, new PictureHandler(HttpStatusCode.OK), local);

		store.TryGet("/assets/cat.webp", out _, out var pending);
		if (pending is not null) await pending;

		await Assert.That(local.LastAddress?.AbsoluteUri).IsEqualTo("http://game.example:8080/assets/cat.webp");
		await Assert.That(store.TryGet("/assets/cat.webp", out var picture, out _)).IsTrue();
		await Assert.That(picture).IsNotNull();
	}

	[Test]
	public async Task FailedAddresses_AreForgottenPastTheLimit()
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.NotFound));

		for (var i = 0; i < TerminalPictureStore.MaxFailures + 50; i++)
		{
			store.TryGet($"https://pictures.example/{i}.png", out _, out var pending);
			if (pending is not null) await pending;
		}

		await Assert.That(store.AddressCount).IsLessThanOrEqualTo(TerminalPictureStore.MaxFailures + 1);
	}

	/// <summary>An 80x40 opaque PNG: eight cells by two at the default cell size.</summary>
	private static readonly byte[] WidePng = Convert.FromBase64String(
		"iVBORw0KGgoAAAANSUhEUgAAAFAAAAAoCAIAAADmAupWAAAAQ0lEQVR42u3PMQ0AAAgDsMmZfxXIwgUPTWqgmfaVCAsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsL31p8N6zEucp5cQAAAABJRU5ErkJggg==");

	private static string ArtlessFigureMarkup(string source) => MarkupTextSerializer.Serialize(ServerLayout.Build(
		new Figure(new ImageMarkup(source, "a cat"), MarkupText.Empty), 40, ServerLayout.DefaultLook));

	/// <summary>
	/// An MXP client draws the picture itself, but in the cells the figure keeps for it: those are the picture's
	/// shape once the server knows its size, rather than one line of its description.
	/// </summary>
	[Test]
	public async Task Mxp_AFigureKeepsCellsOfThePicturesShape()
	{
		var handler = new PictureHandler(HttpStatusCode.OK, WidePng);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());

		var text = await RenderAsync(renderer, ArtlessFigureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities(Format: OutputFormat.Mxp)));

		var lines = text.Split("\r\n");
		await Assert.That(lines.Length).IsEqualTo(2).Because("the picture is two cells tall");
		await Assert.That(lines[0]).Contains("<IMAGE cat.png");
		await Assert.That(lines[0]).Contains("W=8c H=2c").Because("the client draws the picture over the cells kept for it");
		await Assert.That(lines.Count(line => line.Contains("<IMAGE"))).IsEqualTo(1);
		await Assert.That(handler.Requests).IsEqualTo(1);
	}

	[Test]
	[Arguments(200, 100, 300, "W=200c H=100c")]
	[Arguments(120, 80, 300, "W=120c H=60c")]
	[Arguments(200, 40, 300, "W=80c H=40c")]
	[Arguments(200, 100, 100, "W=100c H=50c")]
	public async Task Mxp_LargeFigureRespectsConfiguredBoundsAndClientWidth(int columns, int rows, int width, string expected)
	{
		using var bitmap = new SkiaSharp.SKBitmap(4000, 4000);
		bitmap.Erase(SkiaSharp.SKColors.Red);
		using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
		using var store = new TerminalPictureStore(null, 128L << 20, NullLogger<TerminalPictureStore>.Instance,
			new PictureHandler(HttpStatusCode.OK, encoded.ToArray()));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var markup = MarkupTextSerializer.Serialize(ServerLayout.Build(
			new Figure(new ImageMarkup("https://pictures.example/large.png", "large"), MarkupText.Empty),
			300, ServerLayout.DefaultLook));
		var text = await RenderAsync(renderer, markup, Context(new ProtocolCapabilities(Format: OutputFormat.Mxp, Width: width)) with
		{
			MaxPictureColumns = columns,
			MaxPictureRows = rows
		});
		await Assert.That(text).Contains(expected);
	}

	[Test]
	public async Task Mxp_AClientThatDoesNotDrawImages_FetchesNothing()
	{
		var handler = new PictureHandler(HttpStatusCode.OK, WidePng);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());

		var text = await RenderAsync(renderer, ArtlessFigureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities(Format: OutputFormat.Mxp, MxpSupported: "SEND")));

		await Assert.That(text).Contains("[a cat]");
		await Assert.That(handler.Requests).IsEqualTo(0);
	}

	/// <summary>
	/// The game's own picture is at an address relative to the portal, which an MXP or Pueblo client cannot
	/// fetch, so it is shown the figure's art instead, even when the server can measure the picture.
	/// </summary>
	[Test]
	[Arguments(OutputFormat.Mxp, "<IMAGE")]
	[Arguments(OutputFormat.Pueblo, "<img")]
	public async Task ARelativePicture_ShowsAClientThatFetchesPicturesTheArt(OutputFormat format, string element)
	{
		var handler = new PictureHandler(HttpStatusCode.OK, WidePng);
		using var store = new TerminalPictureStore("https://game.example/", 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());

		var text = await RenderAsync(renderer, FigureMarkup("/assets/cat.png"), Context(new ProtocolCapabilities(Format: format)));

		await Assert.That(text).Contains("(=^.^=)");
		await Assert.That(text).DoesNotContain(element);
		await Assert.That(handler.Requests).IsEqualTo(0);
	}

	/// <summary>With <c>mud_url</c> set, the game's own picture is sent at it.</summary>
	[Test]
	[Arguments(OutputFormat.Mxp)]
	[Arguments(OutputFormat.Pueblo)]
	public async Task ARelativePicture_IsSentAtTheGamesWebAddress(OutputFormat format)
	{
		var context = new RenderContext("telnet", new ProtocolCapabilities(Format: format), null, Handle: 7, SessionId: "s",
			Website: "https://game.example");

		var text = await RenderAsync(new MarkupOutputRenderer(), FigureMarkup("/assets/cat.png"), context);

		await Assert.That(text).Contains("https://game.example/assets/");
		await Assert.That(text).Contains(format == OutputFormat.Mxp ? "<IMAGE" : "<img");
	}

	/// <summary>An MXP or Pueblo client is sent a WebP picture of the game's as PNG, which it can read.</summary>
	[Test]
	[Arguments(OutputFormat.Mxp, "<IMAGE cat.webp.png URL=https://game.example/pictures/png/assets/")]
	[Arguments(OutputFormat.Pueblo, "https://game.example/pictures/png/assets/cat.webp.png")]
	public async Task AGameWebpPicture_IsSentAsPng(OutputFormat format, string expected)
	{
		var context = new RenderContext("telnet", new ProtocolCapabilities(Format: format), null, Handle: 7, SessionId: "s",
			Website: "https://game.example");

		var text = await RenderAsync(new MarkupOutputRenderer(), FigureMarkup("/assets/cat.webp"), context);

		await Assert.That(text).Contains(expected);
	}

	[Test]
	[Arguments("https://pictures.example/cat.png", null, "https://pictures.example/cat.png")]
	[Arguments("/assets/cat.png", null, null)]
	[Arguments("/assets/cat.png", "https://game.example", "https://game.example/assets/cat.png")]
	[Arguments("/assets/cat.png", "https://game.example/portal/", "https://game.example/assets/cat.png")]
	[Arguments("cat.png", "https://game.example/", "https://game.example/cat.png")]
	[Arguments("/assets/cat.webp", "https://game.example", "https://game.example/pictures/png/assets/cat.webp.png")]
	[Arguments("https://pictures.example/cat.webp", null, "https://pictures.example/cat.webp")]
	[Arguments("//elsewhere.example/cat.png", "https://game.example", null)]
	[Arguments("/assets/cat.png", "telnet://game.example", null)]
	[Arguments("file:///etc/passwd", "https://game.example", null)]
	public async Task WhereAClientFetchesAPicture(string source, string? website, string? expected) =>
		await Assert.That(ClientFetchedPictures.Resolve(source, website)).IsEqualTo(expected);

	[Test]
	[Arguments(OutputFormat.Mxp, "<IMAGE")]
	[Arguments(OutputFormat.Pueblo, "<img")]
	public async Task AnAbsolutePicture_IsStillSentToAClientThatFetchesPictures(OutputFormat format, string element)
	{
		var text = await RenderAsync(new MarkupOutputRenderer(), FigureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities(Format: format)));

		await Assert.That(text).Contains(element);
	}

	[Test]
	public async Task NoPictureFeature_LeavesTheArtAndFetchesNothing()
	{
		var handler = new PictureHandler(HttpStatusCode.OK);
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, handler);
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());

		var text = await RenderAsync(renderer, FigureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities()));

		await Assert.That(text).Contains("(=^.^=)");
		await Assert.That(handler.Requests).IsEqualTo(0);
	}

	private static string InlinePictureMarkup(string source) => MarkupTextSerializer.Serialize(MarkupText.Concat([
		MarkupText.Plain("See "), MarkupText.Image(source, "a cat"), MarkupText.Plain(" here.")]));

	/// <summary>A terminal that draws no pictures is sent a picture's address in place of its description.</summary>
	[Test]
	public async Task NoPictureFeature_SendsAnInlinePicturesAddress()
	{
		var text = await RenderAsync(new MarkupOutputRenderer(), InlinePictureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities()));

		await Assert.That(text).IsEqualTo("See https://pictures.example/cat.png here.");
	}

	/// <summary>A figure with no art is its description to a terminal, sent as the address; the game's own at <c>mud_url</c>.</summary>
	[Test]
	public async Task NoPictureFeature_SendsAnArtlessFiguresAddressAtTheGamesWebAddress()
	{
		var context = new RenderContext("telnet", new ProtocolCapabilities(), null, Handle: 7, SessionId: "s",
			Website: "https://game.example");

		var text = await RenderAsync(new MarkupOutputRenderer(), ArtlessFigureMarkup("/assets/cat.webp"), context);

		await Assert.That(text.Trim()).IsEqualTo("https://game.example/pictures/png/assets/cat.webp.png");
	}

	private const string LongDescription = "a grey cat asleep on the warm roof of the old mill while the rain clouds gather over the hills behind it";

	/// <summary>A description that takes several lines is one picture, so its address is sent once, and the box around it stays whole.</summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task NoPictureFeature_SendsTheAddressOfAWrappedDescriptionOnce(bool figure)
	{
		var image = new ImageMarkup("https://pictures.example/cat.png", LongDescription);
		Block picture = figure
			? new Figure(image, MarkupText.Empty)
			: new TextBlock(MarkupText.Image(image.Source, LongDescription));
		var box = ServerLayout.Panel(MarkupText.Plain("Mill"), picture, new TextBlock(MarkupText.Plain("The mill is quiet.")));

		var text = await RenderAsync(new MarkupOutputRenderer(), MarkupTextSerializer.Serialize(ServerLayout.Build(box, 60, ServerLayout.DefaultLook)),
			Context(new ProtocolCapabilities()));
		var lines = text.TrimEnd().Split('\n', StringSplitOptions.TrimEntries);

		await Assert.That(lines.Count(line => line.Contains("https://pictures.example/cat.png"))).IsEqualTo(1);
		await Assert.That(lines.Length).IsEqualTo(4).Because(text);
		await Assert.That(lines.Select(line => line.Length).Distinct().Count()).IsEqualTo(1).Because(text);
		await Assert.That(text).DoesNotContain("cat asleep").And.Contains("The mill is quiet.");
	}

	/// <summary>What stands beside the rest of a description stays, also when it has no letters.</summary>
	[Test]
	[Arguments("(=^.^=)")]
	[Arguments("███")]
	public async Task NoPictureFeature_KeepsArtBesideAWrappedDescription(string art)
	{
		var image = new ImageMarkup("https://pictures.example/cat.png", LongDescription);
		var rows = Enumerable.Range(0, 2).Select(row => MarkupText.Concat([
			MarkupText.Wrap(image with { Row = new PictureRow(row, 2, 10) { IsDescription = true } }, "a grey cat"),
			MarkupText.Plain(row == 0 ? " (o.o)\n" : " " + art)]));

		var text = await RenderAsync(new MarkupOutputRenderer(), MarkupTextSerializer.Serialize(MarkupText.Concat([.. rows])),
			Context(new ProtocolCapabilities()));

		await Assert.That(text).IsEqualTo("https://pictures.example/cat.png (o.o)\r\n           " + art);
	}

	/// <summary>A picture that begins on a line with the rest of another one's description keeps its whole address.</summary>
	[Test]
	public async Task NoPictureFeature_KeepsAnotherPicturesAddressBesideAWrappedDescription()
	{
		var cat = new ImageMarkup("https://pictures.example/cat.png", LongDescription);
		MarkupText Row(int row, string words) =>
			MarkupText.Wrap(cat with { Row = new PictureRow(row, 2, 5) { IsDescription = true } }, words);
		var markup = MarkupText.Concat([Row(0, "a cat"), MarkupText.Plain("\n"),
			MarkupText.Image("https://pictures.example/bar.png", "|"), Row(1, "sleeps")]);

		var text = await RenderAsync(new MarkupOutputRenderer(), MarkupTextSerializer.Serialize(markup), Context(new ProtocolCapabilities()));

		await Assert.That(text.TrimEnd()).IsEqualTo("https://pictures.example/cat.png\r\nhttps://pictures.example/bar.png");
	}

	/// <summary>A description with a line break in it is one picture, also where the same picture follows it.</summary>
	[Test]
	public async Task NoPictureFeature_SendsTheAddressOfADescriptionWithALineBreakOnce()
	{
		var cat = MarkupText.Image("https://pictures.example/cat.png", "a grey cat\non the roof of the mill");
		var markup = MarkupText.Concat([cat, MarkupText.Plain("\n"), cat, MarkupText.Plain("\nThe mill is quiet.")]);

		var text = await RenderAsync(new MarkupOutputRenderer(), MarkupTextSerializer.Serialize(markup), Context(new ProtocolCapabilities()));

		await Assert.That(text).IsEqualTo("https://pictures.example/cat.png\r\nThe mill is quiet.");
	}

	/// <summary>The same picture on two rows of a list is two pictures.</summary>
	[Test]
	public async Task NoPictureFeature_SendsTheAddressOfEveryRowsPicture()
	{
		var icon = MarkupText.Image("https://pictures.example/cat.png", "a cat");
		var markup = MarkupTextSerializer.Serialize(MarkupText.Concat([icon, MarkupText.Plain(" Tom\n"), icon, MarkupText.Plain(" Kit")]));

		var text = await RenderAsync(new MarkupOutputRenderer(), markup, Context(new ProtocolCapabilities()));

		await Assert.That(text).IsEqualTo("https://pictures.example/cat.png Tom\r\nhttps://pictures.example/cat.png Kit");
	}

	/// <summary>Without <c>mud_url</c> there is no address to send for the game's own picture, so its description stays.</summary>
	[Test]
	public async Task NoPictureFeature_KeepsTheDescriptionOfAnAddressItCannotOpen()
	{
		var text = await RenderAsync(new MarkupOutputRenderer(), InlinePictureMarkup("/assets/cat.png"),
			Context(new ProtocolCapabilities()));

		await Assert.That(text).IsEqualTo("See a cat here.");
	}

	/// <summary>A screen reader gets the description, unless <c>SOCKSET alttext</c> says otherwise either way.</summary>
	[Test]
	[Arguments(false, null, "https://pictures.example/cat.png")]
	[Arguments(true, null, "a cat")]
	[Arguments(false, true, "a cat")]
	[Arguments(true, false, "https://pictures.example/cat.png")]
	public async Task AltText_FollowsTheScreenReaderUnlessPinned(bool screenReader, bool? altText, string expected)
	{
		var text = await RenderAsync(new MarkupOutputRenderer(), InlinePictureMarkup("https://pictures.example/cat.png"),
			Context(new ProtocolCapabilities(ScreenReader: screenReader, Pins: new TerminalPins(AltText: altText))));

		await Assert.That(text).IsEqualTo($"See {expected} here.");
	}

	[Test]
	public async Task Links_FollowTheConnectionsFeatures()
	{
		var line = MarkupText.Concat([
			MarkupText.Wrap(AnsiMarkup.Create(linkUrl: "https://example.com/"), "site"),
			MarkupText.Plain(" "),
			MarkupText.Wrap(AnsiMarkup.Create(linkUrl: "look", linkKind: LinkKind.Command), "look")]);
		var markup = MarkupTextSerializer.Serialize(line);
		var renderer = new MarkupOutputRenderer();

		var plain = Encoding.UTF8.GetString(renderer.Render(markup, Context(new ProtocolCapabilities())).Data);
		var linked = Encoding.UTF8.GetString(renderer.Render(markup,
			Context(new ProtocolCapabilities(Pins: new TerminalPins(Hyperlinks: true, CommandLinks: true)))).Data);

		await Assert.That(plain).DoesNotContain("\u001b]8;").And.DoesNotContain("\u001b]68;");
		await Assert.That(linked).Contains("\u001b]8;;https://example.com/").And.Contains("\u001b]68;1;SEND;look");
	}

	[Test]
	[Arguments("8.8.8.8", true)]
	[Arguments("2606:4700:4700::1111", true)]
	[Arguments("127.0.0.1", false)]
	[Arguments("10.1.2.3", false)]
	[Arguments("172.20.0.5", false)]
	[Arguments("192.168.1.1", false)]
	[Arguments("169.254.169.254", false)]
	[Arguments("100.64.0.1", false)]
	[Arguments("::1", false)]
	[Arguments("fd00::1", false)]
	[Arguments("fe80::1", false)]
	[Arguments("::ffff:127.0.0.1", false)]
	public async Task OnlyPublicAddressesAreFetched(string address, bool allowed) =>
		await Assert.That(TerminalPictureStore.IsPublic(IPAddress.Parse(address))).IsEqualTo(allowed);

	[Test]
	public async Task Decode_ShrinksALargePictureKeepingItsShape()
	{
		var rgba = new byte[1024 * 256 * 4];
		Array.Fill<byte>(rgba, 255);

		var (width, height, pixels) = TerminalPictureStore.Shrink(1024, 256, rgba, TerminalPictureStore.MaxStoredSide);

		await Assert.That(width).IsEqualTo(512);
		await Assert.That(height).IsEqualTo(128);
		await Assert.That(pixels.Length).IsEqualTo(512 * 128 * 4);
		await Assert.That(pixels.All(b => b == 255)).IsTrue();
		await Assert.That(TerminalPictureStore.Decode(Png).Width).IsEqualTo(1);
	}

	[Test]
	public async Task AGifOfSeveralFrames_IsAMovingPicture()
	{
		var picture = TerminalPictureStore.Decode(MovingGif);

		await Assert.That(picture.Frames.Count).IsEqualTo(2);
		await Assert.That(picture.Frames.Select(frame => frame.Duration.TotalMilliseconds)).IsEquivalentTo(new[] { 100.0, 250.0 });
		await Assert.That(picture.Frames[0].Rgba.Span[..4].ToArray()).IsEquivalentTo(new byte[] { 255, 0, 0, 255 });
		await Assert.That(picture.Frames[1].Rgba.Span[..4].ToArray()).IsEquivalentTo(new byte[] { 0, 0, 255, 255 });
		await Assert.That(TerminalPictureStore.Decode(Png).Frames).IsEmpty();
	}

	/// <summary>
	/// A card whose middle section, a <c>ifpicture()</c> holding a rule and a figure, is for a client that draws the
	/// picture inside the box; the rest of the card is for everyone.
	/// </summary>
	private static string CardMarkup(string source) => MarkupTextSerializer.Serialize(ServerLayout.Build(
		new Frame(new Stack([
			MarkupText.Plain("Name: Ada"),
			new Pictured(new Stack([new Rule(MarkupText.Plain("Picture")), new Figure(new ImageMarkup(source, "a cat"), MarkupText.Plain("(=^.^=)"))])),
			MarkupText.Plain("Age: 30"),
		])), 40, ServerLayout.DefaultLook));

	[Test]
	[Arguments(TerminalGraphics.Kitty, KittyStart)]
	[Arguments(TerminalGraphics.Iterm2, "\u001b]1337;")]
	[Arguments(TerminalGraphics.Sixel, "\u001bP")]
	public async Task APictureSection_IsDrawnInTheBoxByATerminalThatDrawsPictures(string graphics, string sequence)
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, new PictureHandler(HttpStatusCode.OK));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(SupportsTruecolor: true, Pins: new TerminalPins(Graphics: graphics)));

		var output = await RenderAsync(renderer, CardMarkup("https://pictures.example/cat.png"), context);

		await Assert.That(output).Contains(sequence).And.Contains("Picture").And.Contains("Name: Ada").And.Contains("Age: 30");
	}

	[Test]
	public async Task APictureSection_IsLeftOutOfTheBoxForAPictureItCannotFetch()
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, new PictureHandler(HttpStatusCode.NotFound));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(SupportsTruecolor: true, Pins: new TerminalPins(Graphics: TerminalGraphics.Kitty)));

		var output = await RenderAsync(renderer, CardMarkup("https://pictures.example/cat.png"), context);

		await Assert.That(output).DoesNotContain("Picture").And.DoesNotContain("(=^.^=)").And.Contains("Age: 30");
	}

	[Test]
	public async Task APictureSection_IsDrawnForAnMxpClientThatDrawsImage()
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, new PictureHandler(HttpStatusCode.OK));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(Format: OutputFormat.Mxp, MxpSupported: "IMAGE"));

		var output = await RenderAsync(renderer, CardMarkup("https://pictures.example/cat.png"), context);

		await Assert.That(output).Contains("<IMAGE").And.Contains("Picture");
	}

	/// <summary>
	/// Pueblo writes a picture on a line of its own, which breaks the box round it (BeipMU), and a terminal without
	/// pictures would get the art or an address in the box: neither is sent the section, and the box keeps its shape.
	/// </summary>
	[Test]
	[Arguments(OutputFormat.Pueblo)]
	[Arguments(OutputFormat.Ansi)]
	[Arguments(OutputFormat.Mxp)]
	public async Task APictureSection_IsLeftOutForAClientThatCannotDrawItInTheBox(OutputFormat format)
	{
		using var store = new TerminalPictureStore(null, 1 << 20, NullLogger<TerminalPictureStore>.Instance, new PictureHandler(HttpStatusCode.OK));
		var renderer = new MarkupOutputRenderer(store, new ConnectionPictures());
		var context = Context(new ProtocolCapabilities(Format: format, MxpSupported: "SOUND"));

		var output = await RenderAsync(renderer, CardMarkup("https://pictures.example/cat.png"), context);

		await Assert.That(output).DoesNotContain("Picture").And.DoesNotContain("cat.png").And.DoesNotContain("(=^.^=)");
		await Assert.That(output).Contains("Name: Ada").And.Contains("Age: 30");
	}

	/// <summary>A card whose last section, an <c>iflink()</c> holding a rule and a line of actions, is for a client that follows links.</summary>
	private static string LinkCardMarkup() => MarkupTextSerializer.Serialize(ServerLayout.Build(
		new Frame(new Stack([
			MarkupText.Plain("Count me in."),
			new MarkupString.Layout.Linked(new Stack([new Rule(), MarkupText.Plain("Reply · Forward")])),
		])), 40, ServerLayout.DefaultLook));

	[Test]
	[Arguments(OutputFormat.Pueblo, null)]
	[Arguments(OutputFormat.Mxp, "SEND")]
	[Arguments(OutputFormat.Mxp, null)]
	public async Task ALinkSection_IsShownToAClientThatFollowsLinks(OutputFormat format, string? mxpSupported)
	{
		var context = Context(new ProtocolCapabilities(Format: format, MxpSupported: mxpSupported));

		var output = await RenderAsync(new MarkupOutputRenderer(), LinkCardMarkup(), context);

		await Assert.That(output).Contains("Count me in.").And.Contains("Forward");
	}

	[Test]
	[Arguments(OutputFormat.Ansi, null)]
	[Arguments(OutputFormat.Mxp, "SOUND")]
	public async Task ALinkSection_IsLeftOutForAClientThatFollowsNoLinks(OutputFormat format, string? mxpSupported)
	{
		var context = Context(new ProtocolCapabilities(Format: format, MxpSupported: mxpSupported));

		var output = await RenderAsync(new MarkupOutputRenderer(), LinkCardMarkup(), context);

		await Assert.That(output).Contains("Count me in.").And.DoesNotContain("Forward");
	}
}
