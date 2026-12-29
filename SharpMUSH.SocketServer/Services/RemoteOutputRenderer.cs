using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MarkupString;
using SharpMUSH.SocketServer.Models;
using SharpMUSH.Library.Markup;
using SharpMUSH.Messaging.Messages;

namespace SharpMUSH.SocketServer.Services;

/// <summary>Retries pure rendering across worker restarts; socket writes remain in this process.</summary>
public sealed class RemoteOutputRenderer : IMarkupOutputRenderer, IOutputTransformService, IDisposable
{
	private readonly HttpClient _client;
	private readonly SemaphoreSlim _concurrency = new(16);
	private readonly CancellationToken _stopping;
	private readonly ILogger<RemoteOutputRenderer> _logger;
	private readonly MsspReportHolder? _mssp;
	private readonly OutputSettingsHolder? _settings;

	public RemoteOutputRenderer(IConfiguration configuration, IHostApplicationLifetime lifetime,
		ILogger<RemoteOutputRenderer> logger, MsspReportHolder? mssp = null, OutputSettingsHolder? settings = null)
	{
		_logger = logger;
		_mssp = mssp;
		_settings = settings;
		_stopping = lifetime.ApplicationStopping;
		var endpoint = RenderingEndpoints.FromConfiguration(configuration);
		var handler = RenderingEndpoints.CreateHandler(endpoint);
		handler.EnableMultipleHttp2Connections = false;
		_client = new HttpClient(handler)
		{
			BaseAddress = RenderingEndpoints.BaseAddress(endpoint),
			DefaultRequestVersion = HttpVersion.Version20,
			DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
			Timeout = Timeout.InfiniteTimeSpan
		};
	}

	public async ValueTask<RenderedOutput> RenderAsync(string markup,
		ConnectionServerService.ConnectionData connection, bool prompt = false, CancellationToken ct = default,
		CommOutput comm = CommOutput.None)
	{
		var request = RequestFor(markup, connection, prompt, comm);
		// Measured here rather than left to the worker: Kestrel can fail with a 500 when it refuses a body part way through.
		if (request.Length > RenderingEndpoints.MaxRequestBytes)
		{
			_logger.LogError("Output for connection {Handle} was too large to render: {Bytes} bytes", connection.Handle, request.Length);
			var notice = GameNotice.Of(GameNotice.OutputTooLarge, NoticeKind.Error);
			request = RequestFor(MarkupTextSerializer.Serialize(notice), connection, prompt, comm);
		}
		return await SendAsync(request, ct);
	}

	private byte[] RequestFor(string markup, ConnectionServerService.ConnectionData connection, bool prompt, CommOutput comm) =>
		Serialize(new RenderRequest(markup, null,
			new RenderContext(connection.ConnectionType, connection.Capabilities, connection.Preferences,
				connection.Handle, connection.SessionId, _mssp?.Website,
				// Only a connection that is not sent UTF-8 uses them.
				connection.Capabilities.Utf8 ? null : _settings?.AsciiTranslations,
				_settings?.MaxPictureColumns ?? 200, _settings?.MaxPictureRows ?? 100), prompt, comm));

	private static byte[] Serialize(RenderRequest request) =>
		JsonSerializer.SerializeToUtf8Bytes(request, HttpJsonContext.Default.RenderRequest);

	public async ValueTask<byte[]> TransformAsync(byte[] rawOutput, ProtocolCapabilities capabilities,
		CancellationToken ct = default) =>
		(await SendAsync(Serialize(new RenderRequest(null, rawOutput, new RenderContext("telnet", capabilities, null,
			AsciiTranslations: capabilities.Utf8 ? null : _settings?.AsciiTranslations))), ct)).Data;

	/// <summary>
	/// The worker's answer: the bytes to write, already transformed, and the GMCP messages to send before them,
	/// which a worker from before them never sends.
	/// </summary>
	private async ValueTask<RenderedOutput> SendAsync(byte[] request, CancellationToken ct)
	{
		using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _stopping);
		await _concurrency.WaitAsync(lifetime.Token);
		try
		{
			var recovering = false;
			while (true)
			{
				using var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
				attempt.CancelAfter(TimeSpan.FromSeconds(10));
				try
				{
					using var content = new ByteArrayContent(request);
					content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
					using var response = await _client.PostAsync("/render", content, attempt.Token);
					response.EnsureSuccessStatusCode();
					var bytes = await response.Content.ReadAsByteArrayAsync(attempt.Token);
					if (recovering) _logger.LogInformation("Rendering worker recovered; resuming pending output");
					var gmcp = response.Headers.TryGetValues(ClientMediaFrames.Header, out var values)
						? ClientMediaFrames.Decode(values.FirstOrDefault())
						: null;
					return new RenderedOutput(bytes, ApplyOutputTransform: false, gmcp);
				}
				catch (HttpRequestException ex) when (ex.StatusCode is null or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway)
				{
					if (!recovering) _logger.LogWarning(ex, "Rendering worker unavailable; retaining sockets and pending output");
				}
				catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
				{
					if (!recovering) _logger.LogWarning("Rendering worker timed out; retaining sockets and pending output");
				}
				recovering = true;
				await Task.Delay(TimeSpan.FromMilliseconds(250), lifetime.Token);
			}
		}
		finally
		{
			_concurrency.Release();
		}
	}

	public void Dispose()
	{
		_client.Dispose();
		_concurrency.Dispose();
	}
}
