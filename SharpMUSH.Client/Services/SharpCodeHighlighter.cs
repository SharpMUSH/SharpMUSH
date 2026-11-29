using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Colours the <c>```sharp</c> blocks of Markdown the portal renders in the browser (a wiki page, the help
/// drawer, the welcome text) the way a help page's are coloured: the server reads the code with the game's
/// parser (<c>POST api/help/highlight</c>) and <c>js/sharp-code.js</c> puts each answer in its block. The
/// colours are the theme's syntax tokens (<c>.sx-*</c> in <c>mush-syntax.css</c>).
/// </summary>
public sealed class SharpCodeHighlighter(IHttpClientFactory httpClientFactory, IJSRuntime js, ILogger<SharpCodeHighlighter> logger)
{
	/// <summary>The blocks the server colours in one request (<c>HelpController.HighlightBlockLimit</c>).</summary>
	private const int BlocksPerRequest = 64;

	/// <summary>The longest block the server colours (<c>HelpController.HighlightBlockLength</c>); a longer one stays plain.</summary>
	private const int LongestBlock = 16 * 1024;

	private record HighlightRequest(IReadOnlyList<string> Blocks);

	private record HighlightResponse(IReadOnlyList<string?> Html);

	private int _batch;

	/// <summary>
	/// Colours every <c>sharp</c> block under <paramref name="root"/> not coloured yet. A block the server
	/// cannot colour stays as it is; nothing here fails the page.
	/// </summary>
	public Task ApplyAsync(ElementReference root) => ApplyAsync((object)root);

	/// <summary>As <see cref="ApplyAsync(ElementReference)"/>, in every element <paramref name="containers"/> (a CSS selector) names.</summary>
	public Task ApplyAsync(string containers) => ApplyAsync((object)containers);

	private async Task ApplyAsync(object root)
	{
		try
		{
			var batch = Interlocked.Increment(ref _batch);
			var blocks = await js.InvokeAsync<string[]>("SharpMUSH.SharpCode.collect", root, batch);
			if (blocks is not { Length: > 0 })
			{
				return;
			}

			// A block too long to send keeps its place with no answer, so the others still line up.
			var html = new string?[blocks.Length];
			var sent = Enumerable.Range(0, blocks.Length).Where(i => blocks[i].Length <= LongestBlock).ToArray();
			foreach (var chunk in sent.Chunk(BlocksPerRequest))
			{
				var answers = await HighlightAsync([.. chunk.Select(i => blocks[i])]);
				for (var n = 0; n < chunk.Length; n++)
				{
					html[chunk[n]] = answers[n];
				}
			}
			await js.InvokeVoidAsync("SharpMUSH.SharpCode.apply", root, batch, html);
		}
		catch (JSException ex)
		{
			logger.LogWarning(ex, "Colouring sharp code blocks failed");
		}
		catch (JSDisconnectedException)
		{
			// The page went away before the answer came back.
		}
	}

	private async Task<IReadOnlyList<string?>> HighlightAsync(string[] blocks) =>
		await httpClientFactory.CreateClient("api").PostApiAsync<HighlightRequest, HighlightResponse>(
				"api/help/highlight", new HighlightRequest(blocks), "The server returned no highlighted code.") switch
		{
			HighlightResponse { Html.Count: var count } response when count == blocks.Length => response.Html,
			_ => new string?[blocks.Length]
		};
}
