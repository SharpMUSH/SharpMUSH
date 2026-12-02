using System.Diagnostics;
using System.Net.Http.Json;
using SharpMUSH.Client.Models.Applications;

namespace SharpMUSH.Client.Services.Applications;

/// <summary>
/// Logs the HTTP requests an application makes, while this browser logs that application's traffic: the request,
/// the answer, how long it took and, for a softcode route (<c>/http/…</c>), the trace the server took of it.
/// </summary>
/// <remarks>
/// It sits outside <see cref="AccountSessionBearerHandler"/>, so it never sees the session token, and it shows no
/// headers at all. Values of fields the application marks private are masked by the console before anything is shown.
/// </remarks>
public sealed class ApplicationTrafficHandler(IAppTrafficConsole console) : DelegatingHandler
{
	/// <summary>The header that asks the server for a request's softcode trace, and in the answer names it.</summary>
	public const string TraceHeader = "X-SharpMUSH-Trace";

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		if (ApplicationTraffic.Current is not { } traffic || !console.IsOn(traffic.App))
			return await base.SendAsync(request, cancellationToken);

		string? sent = null;
		if (request.Content is { } content)
		{
			await content.LoadIntoBufferAsync(cancellationToken);
			sent = await content.ReadAsStringAsync(cancellationToken);
		}

		var softcode = IsSoftcodeRoute(request.RequestUri);
		if (softcode) request.Headers.TryAddWithoutValidation(TraceHeader, "1");
		var title = $"{request.Method} {request.RequestUri?.PathAndQuery}";
		var started = Stopwatch.GetTimestamp();
		HttpResponseMessage response;
		try
		{
			response = await base.SendAsync(request, cancellationToken);
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
		{
			_ = WriteAsync(traffic, new AppTrafficEntry(traffic.App, "http", "out",
				$"{title} · {Milliseconds(started)} ms · not answered", sent, Note: ex.Message, Problem: true));
			throw;
		}

		var elapsed = Milliseconds(started);
		await response.Content.LoadIntoBufferAsync(cancellationToken);
		var received = await response.Content.ReadAsStringAsync(cancellationToken);
		var traceId = response.Headers.TryGetValues(TraceHeader, out var ids) ? ids.FirstOrDefault() : null;
		var status = (int)response.StatusCode;
		var entry = new AppTrafficEntry(traffic.App, "http", "out", $"{title} · {status} · {elapsed} ms", sent, received,
			Problem: !response.IsSuccessStatusCode);
		_ = softcode ? TracedAsync(traffic, entry, request.RequestUri!, traceId) : WriteAsync(traffic, entry);
		return response;
	}

	/// <summary>Writes <paramref name="entry"/> with the request's softcode trace, read back from the server.</summary>
	private async Task TracedAsync(ApplicationTraffic traffic, AppTrafficEntry entry, Uri route, string? traceId)
	{
		if (traceId is null)
		{
			await WriteAsync(traffic, entry with { Note = "No softcode trace: the server takes one only for a signed-in character." });
			return;
		}

		AppTrafficEntry traced;
		try
		{
			using var read = new HttpRequestMessage(HttpMethod.Get, new Uri(route, $"/api/http-traces/{Uri.EscapeDataString(traceId)}"));
			using var answer = await base.SendAsync(read, CancellationToken.None);
			var trace = answer.IsSuccessStatusCode ? await answer.Content.ReadFromJsonAsync<TraceAnswer>() : null;
			traced = trace switch
			{
				null => entry with { Note = "The softcode trace could not be read back." },
				{ Lines.Count: 0 } => entry with
				{
					Note = "The softcode trace is empty: it shows only objects your character controls, and this request ran on none."
				},
				_ => entry with { Trace = trace.Lines, TraceOutputs = trace.Outputs, TraceTruncated = trace.Truncated }
			};
		}
		catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException)
		{
			traced = entry with { Note = "The softcode trace could not be read back." };
		}

		await WriteAsync(traffic, traced);
	}

	/// <summary>Writes <paramref name="entry"/> once the application's private fields are known.</summary>
	private async Task WriteAsync(ApplicationTraffic traffic, AppTrafficEntry entry)
	{
		IReadOnlyCollection<string> keys;
		try
		{
			keys = await traffic.PrivateKeys;
		}
		catch (Exception)
		{
			// The schema read failed, so no field is known to be private; the log says nothing it was not sent.
			keys = [];
		}

		console.Write(entry with { PrivateKeys = keys });
	}

	private static long Milliseconds(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

	/// <summary>Whether <paramref name="uri"/> is the game's softcode HTTP surface, the one the server traces.</summary>
	public static bool IsSoftcodeRoute(Uri? uri) =>
		uri is { IsAbsoluteUri: true } && uri.AbsolutePath.StartsWith("/http/", StringComparison.OrdinalIgnoreCase);

	private sealed record TraceAnswer(IReadOnlyList<string> Lines, IReadOnlyList<int>? Outputs, bool Truncated);
}

/// <summary>The keys of the fields a schema document marks <c>"private": true</c>.</summary>
public static class SchemaPrivateFields
{
	public static IReadOnlyCollection<string> Of(PortalSchemaDocument? document) =>
		document?.Pages is not { } pages
			? []
			: pages.SelectMany(page => page.Sections ?? [])
				.SelectMany(section => Elements(section.Elements))
				.Where(element => element is { Private: true, Key: { Length: > 0 } })
				.Select(element => element.Key!)
				.ToHashSet(StringComparer.Ordinal);

	private static IEnumerable<SchemaElement> Elements(IEnumerable<SchemaElement>? elements) =>
		(elements ?? []).SelectMany(element => (IEnumerable<SchemaElement>)
			[element, .. Elements(element.ItemFields), .. (element.ItemVariants?.Values ?? []).SelectMany(Elements)]);
}
