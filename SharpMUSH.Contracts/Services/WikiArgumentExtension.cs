using System.Text;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SharpMUSH.Library.Services;

/// <summary>
/// <c>{{name}}</c> or <c>{{name|default}}</c> in a page's text: where an embed of the page puts the value it passes
/// (<c>::: embed Templates:Seal who="Ana"</c>). Read on its own, the page shows the default, or the name in a dim box.
/// </summary>
public sealed class WikiArgumentInline : LeafInline
{
	/// <summary>The value's name: letters, digits, <c>_</c> and <c>-</c>.</summary>
	public required string Name { get; init; }

	/// <summary>What the page shows when no value is passed; null when there is none.</summary>
	public string? Default { get; init; }
}

/// <summary>Reads <c>{{name}}</c> and <c>{{name|default}}</c> into <see cref="WikiArgumentInline"/> and renders it for a browser.</summary>
public sealed class WikiArgumentExtension : IMarkdownExtension
{
	public void Setup(MarkdownPipelineBuilder pipeline)
	{
		// Before the attribute parser, which also opens on '{'.
		if (!pipeline.InlineParsers.Contains<WikiArgumentParser>())
			pipeline.InlineParsers.Insert(0, new WikiArgumentParser());
	}

	public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
	{
		if (renderer is HtmlRenderer html && !html.ObjectRenderers.Contains<WikiArgumentHtmlRenderer>())
			html.ObjectRenderers.Insert(0, new WikiArgumentHtmlRenderer());
	}
}

/// <summary>The values an embed passes, put into the embedded text where its <c>{{name}}</c> marks stand.</summary>
public static class WikiArguments
{
	/// <summary>The longest name.</summary>
	public const int MaxNameLength = 32;

	/// <summary>
	/// <paramref name="markdown"/> with each <c>{{name}}</c> that <paramref name="values"/> names replaced by its value,
	/// as plain text: every Markdown character in it is escaped and a line break is a space, so a value cannot add a
	/// heading, a link or another embed. A mark inside code is text, not a mark, and is left as it is; a mark no value
	/// names is left to show its default. <paramref name="parse"/> must read the marks (<see cref="WikiArgumentExtension"/>).
	/// </summary>
	public static string Substitute(string markdown, IReadOnlyDictionary<string, string> values, Func<string, MarkdownDocument> parse)
	{
		if (values.Count == 0 || !markdown.Contains("{{", StringComparison.Ordinal)) return markdown;
		var marks = parse(markdown).Descendants<WikiArgumentInline>()
			.Where(mark => !mark.Span.IsEmpty && values.ContainsKey(mark.Name))
			.OrderByDescending(mark => mark.Span.Start)
			.ToList();
		var text = new StringBuilder(markdown);
		foreach (var mark in marks)
		{
			text.Remove(mark.Span.Start, mark.Span.Length);
			text.Insert(mark.Span.Start, Escape(values[mark.Name]));
		}

		return text.ToString();
	}

	/// <summary><paramref name="value"/> as Markdown that reads as exactly that text, on one line.</summary>
	public static string Escape(string value)
	{
		var text = new StringBuilder(value.Length * 2);
		foreach (var c in value)
		{
			if (c is '\r' or '\n') text.Append(' ');
			else if (char.IsAsciiLetterOrDigit(c) || c == ' ' || c > 127) text.Append(c);
			else if (char.IsControl(c)) continue;
			else text.Append('\\').Append(c);
		}

		return text.ToString();
	}
}

internal sealed class WikiArgumentParser : InlineParser
{
	public WikiArgumentParser()
	{
		OpeningCharacters = ['{'];
	}

	public override bool Match(InlineProcessor processor, ref StringSlice slice)
	{
		var start = slice.Start;
		var current = slice;
		if (current.CurrentChar != '{' || current.PeekChar() != '{') return false;
		current.SkipChar();
		current.SkipChar();

		var name = new StringBuilder();
		while (char.IsAsciiLetterOrDigit(current.CurrentChar) || current.CurrentChar is '_' or '-')
		{
			name.Append(current.CurrentChar);
			current.SkipChar();
		}

		if (name.Length is 0 or > WikiArguments.MaxNameLength || !char.IsAsciiLetter(name[0])) return false;

		string? fallback = null;
		if (current.CurrentChar == '|')
		{
			current.SkipChar();
			var text = new StringBuilder();
			while (current.CurrentChar is not ('}' or '\0' or '\n' or '\r' or '{'))
			{
				text.Append(current.CurrentChar);
				current.SkipChar();
			}

			fallback = text.ToString();
		}

		if (current.CurrentChar != '}' || current.PeekChar() != '}') return false;
		current.SkipChar();
		current.SkipChar();

		var position = processor.GetSourcePosition(start, out var line, out var column);
		processor.Inline = new WikiArgumentInline
		{
			Name = name.ToString(),
			Default = fallback,
			Span = new SourceSpan(position, position + (current.Start - start) - 1),
			Line = line,
			Column = column,
		};
		slice = current;
		return true;
	}
}

internal sealed class WikiArgumentHtmlRenderer : HtmlObjectRenderer<WikiArgumentInline>
{
	protected override void Write(HtmlRenderer renderer, WikiArgumentInline obj)
	{
		if (obj.Default is { } fallback)
		{
			renderer.WriteEscape(fallback);
			return;
		}

		if (renderer.EnableHtmlForInline) renderer.Write("<span class=\"wiki-arg\">");
		renderer.WriteEscape(obj.Name);
		if (renderer.EnableHtmlForInline) renderer.Write("</span>");
	}
}
