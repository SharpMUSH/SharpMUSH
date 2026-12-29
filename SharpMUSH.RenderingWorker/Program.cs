using MarkupString.Mxp;
using MarkupString.Pueblo;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using System.Net.Sockets;
using SharpMUSH.Library.Markup;
using SharpMUSH.RenderingWorker.Services;
using SharpMUSH.SocketServer.Services;

namespace SharpMUSH.RenderingWorker;

public static class Program
{
	public static async Task Main(string[] args)
	{
		if (args.Contains("--healthcheck"))
		{
			var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
			Environment.ExitCode = await IsHealthyAsync(RenderingEndpoints.FromConfiguration(configuration)) ? 0 : 1;
			return;
		}
		await using var app = CreateApplication(args);
		await app.RunAsync();
	}

	public static WebApplication CreateApplication(string[] args, string? socketPath = null)
	{
		if (!MarkupRegistry.IsConfigured)
			MarkupRegistry.Default = MarkupRegistry.Empty.WithAnsi().WithHtml().WithMxp().WithPueblo().WithListSeparators();

		var builder = WebApplication.CreateBuilder(args);
		builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
		RenderingEndpoint endpoint = socketPath is not null
			? new RenderSocket(socketPath)
			: RenderingEndpoints.FromConfiguration(builder.Configuration);
		if (endpoint is RenderSocket socket)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(socket.Path))!);
			RemoveStaleSocket(socket.Path);
		}
		builder.WebHost.ConfigureKestrel(options =>
		{
			options.Limits.MaxRequestBodySize = RenderingEndpoints.MaxRequestBytes;
			switch (endpoint)
			{
				case RenderSocket unix:
					options.ListenUnixSocket(unix.Path, listen => listen.Protocols = HttpProtocols.Http2);
					break;
				case RenderAddress address:
					// Every interface, IPv6 included: the hosts that run the worker apart reach it over private IPv6.
					options.ListenAnyIP(address.Uri.Port, listen => listen.Protocols = HttpProtocols.Http2);
					break;
			}
		});
		builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, HttpJsonContext.Default));
		builder.Services.AddSingleton<TerminalPictureStore>();
		builder.Services.AddSingleton<ConnectionPictures>();
		builder.Services.AddSingleton(sp => new MarkupOutputRenderer(
			sp.GetRequiredService<TerminalPictureStore>(), sp.GetRequiredService<ConnectionPictures>()));
		var app = builder.Build();
		app.MapGet("/health", () => Results.Ok());
		var droppedFramesLogged = 0;
		app.MapPost("/render", async (RenderRequest request, MarkupOutputRenderer renderer, HttpResponse response, CancellationToken ct) =>
		{
			if (request.Context is null || request.Context.Capabilities is null ||
				(request.Markup is null) == (request.Data is null))
				return Results.BadRequest();
			var rendered = request.Markup is not null
				? await renderer.RenderAsync(request.Markup, request.Context, request.Prompt, ct, request.Comm)
				: new RenderedOutput(request.Data!, true);
			var bytes = rendered.ApplyOutputTransform
				? OutputTransformService.Transform(rendered.Data, request.Context.Capabilities, request.Context.AsciiTranslations)
				: rendered.Data;
			// Beside the body rather than in it: a socket server that does not read it still gets the text. Capped, so
			// a line full of sounds can never make the response one the socket server refuses.
			if (rendered.Gmcp is { Count: > 0 } frames)
			{
				if (ClientMediaFrames.Encode(frames, out var dropped) is { } header) response.Headers[ClientMediaFrames.Header] = header;
				if (dropped > 0 && Interlocked.Exchange(ref droppedFramesLogged, 1) == 0)
				{
					app.Logger.LogWarning(
						"A line held more GMCP media messages than fit beside it: {Dropped} of {Count} were not sent. Logged once",
						dropped, frames.Count);
				}
			}
			return Results.Bytes(bytes, "application/octet-stream");
		});
		return app;
	}

	public static async Task<bool> IsHealthyAsync(RenderingEndpoint endpoint)
	{
		using var handler = RenderingEndpoints.CreateHandler(endpoint);
		using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
		using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(RenderingEndpoints.BaseAddress(endpoint), "/health"))
		{
			Version = System.Net.HttpVersion.Version20,
			VersionPolicy = HttpVersionPolicy.RequestVersionExact
		};
		try
		{
			using var response = await client.SendAsync(request);
			return response.IsSuccessStatusCode;
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
		{
			return false;
		}
	}

	private static void RemoveStaleSocket(string path)
	{
		if (!File.Exists(path)) return;
		using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
		try
		{
			probe.Connect(new UnixDomainSocketEndPoint(path));
		}
		catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionRefused or SocketError.AddressNotAvailable)
		{
			// SIGKILL leaves the filesystem entry behind, although no process owns the listener.
			File.Delete(path);
			return;
		}
		throw new IOException($"A rendering worker already owns {path}.");
	}
}
