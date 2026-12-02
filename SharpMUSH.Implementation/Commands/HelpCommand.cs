using SharpMUSH.Documentation.MarkdownToAsciiRenderer;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using CB = SharpMUSH.Library.Definitions.CommandBehavior;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Implementation.Services;

namespace SharpMUSH.Implementation.Commands;

public partial class Commands
{
	[SharpCommand(Name = "HELP", Switches = ["BRIEF", "QUERY", "SEARCH"], Behavior = CB.Default | CB.NoParse, MinArgs = 0, MaxArgs = 1, ParameterNames = ["topic"])]
	public async ValueTask<Option<CallState>> Help(IMUSHCodeParser parser, SharpCommandAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var args = parser.CurrentState.ArgumentList;
		var switches = parser.CurrentState.Switches;

		if (HelpTopicResolver == null)
		{
			await NotifyService.Notify(executor, "Help system not initialized.", executor);
			return new CallState(ErrorMessages.Returns.HelpSystemNotInitialized);
		}

		// /query - a full-text query over entry text (PennMUSH's FTS5 search); /brief lists only the names
		if (switches.Contains("QUERY"))
		{
			await HelpQueryAsync(executor, HelpCorpora.Help, args.Count == 0 ? string.Empty : args["0"].Message.ToPlainText(), switches.Contains("BRIEF"));
			return CallState.Empty;
		}

		// No arguments - show main help (PennMUSH shows the command's own entry)
		if (args.Count == 0)
		{
			var mainHelp = await HelpTopicResolver.GetExactAsync(HelpCorpora.Help, "help");
			if (mainHelp != null)
			{
				var rendered = RecursiveMarkdownHelper.RenderMarkdown(mainHelp.Markdown, mushParser: parser);
				await NotifyService.Notify(executor, rendered, executor);
			}
			else
			{
				await NotifyService.Notify(executor, "No help available. Type 'help <topic>' for help on a specific topic.", executor);
			}
			return CallState.Empty;
		}

		var topic = args["0"].Message.ToPlainText();

		// /search switch - search entry bodies for content containing the term (PennMUSH behavior)
		if (switches.Contains("SEARCH"))
		{
			var matches = await HelpTopicResolver.SearchContentAsync(HelpCorpora.Help, topic);
			if (matches.Count == 0)
			{
				await NotifyService.Notify(executor, $"No matches.", executor);
			}
			else
			{
				await NotifyService.Notify(executor, $"Matches: {string.Join(", ", matches)}", executor);
			}
			return CallState.Empty;
		}

		var isWildcard = topic.Contains('*') || topic.Contains('?');
		var resolution = await HelpTopicResolver.ResolveAsync(HelpCorpora.Help, topic);

		if (resolution is HelpEntry entry)
		{
			var rendered = RecursiveMarkdownHelper.RenderMarkdown(entry.Markdown, mushParser: parser);
			await NotifyService.Notify(executor, rendered, executor);
		}
		else if (resolution is HelpCandidates candidates)
		{
			await NotifyService.Notify(executor, $"Here are the entries which match '{topic}':", executor);
			await NotifyService.Notify(executor, string.Join(", ", candidates.Topics), executor);
		}
		else
		{
			// PennMUSH words the miss differently depending on whether the reader wildcarded.
			await NotifyService.Notify(executor, isWildcard
				? $"No entries matching '{topic}' were found."
				: $"No entry for '{topic}'.", executor);
		}

		return CallState.Empty;
	}

	/// <summary>PennMUSH's <c>/query</c> switch of <c>help</c>, <c>news</c> and <c>ahelp</c>, over <paramref name="corpus"/>.</summary>
	private async ValueTask HelpQueryAsync(AnySharpObject executor, string corpus, string query, bool brief)
	{
		if (string.IsNullOrWhiteSpace(query))
		{
			await NotifyService.Notify(executor, "What do you want to search for?", executor);
			return;
		}

		// A query FTS5 could not read finds nothing in PennMUSH, which says so the same way.
		var matches = HelpQuery.Parse(query) switch
		{
			HelpQuery parsed => await parsed.SearchAsync(HelpTopicResolver, corpus),
			_ => []
		};
		if (matches.Count == 0)
		{
			await NotifyService.Notify(executor, "No matches.", executor);
		}
		else if (brief)
		{
			await NotifyService.Notify(executor, $"Matches: {string.Join(", ", matches.Select(match => match.Topic))}", executor);
		}
		else
		{
			foreach (var match in matches)
			{
				await NotifyService.Notify(executor,
					MString.Concat([MString.Wrap(Ansi.Create(bold: true), match.Topic), MString.Plain(": "), match.Snippet]), executor);
			}
		}
	}
}
