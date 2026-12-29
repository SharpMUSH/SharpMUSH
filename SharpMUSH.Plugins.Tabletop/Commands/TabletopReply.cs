using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Markup;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Tabletop.Game;

namespace SharpMUSH.Plugins.Tabletop.Commands;

/// <summary>
/// Answers a command. The answer goes to the enactor, and not to the object whose softcode runs it: that is whoever typed the
/// <c>+tabletop</c> that led to it. What was done is told to the one it was done as, too.
/// </summary>
/// <param name="notify">Writes to people.</param>
/// <param name="enactor">Who led to the command: <c>%#</c>.</param>
/// <param name="quiet">Whether only what went wrong is told.</param>
public sealed class TabletopReply(INotifyService notify, AnySharpObject enactor, bool quiet)
{
	/// <summary>Who does what the command does; null for a command that names nobody.</summary>
	public AnySharpObject? Who { get; set; }

	/// <summary>The stage the command is about, whose name its lines begin with; null for the tabletop.</summary>
	public TabletopStage? About { get; set; }

	private string? Source => About is { } stage ? TabletopNotice.Source(stage) : null;

	public async ValueTask<Option<CallState>> ShowAsync(MString text, AnySharpObject? reader = null)
	{
		await notify.Notify(reader ?? enactor, text);
		return new CallState("");
	}

	public async ValueTask<Option<CallState>> WarnAsync(string text, string? result = null)
	{
		await notify.Notify(enactor, TabletopNotice.Of(text, NoticeKind.Warn, Source));
		return new CallState(result ?? $"#-1 {text}");
	}

	public async ValueTask<Option<CallState>> SayAsync(string text, string result = "")
	{
		if (quiet) return new CallState(result);
		var line = TabletopNotice.Of(text, About is null ? NoticeKind.Ok : NoticeKind.Info, Source);
		await notify.Notify(enactor, line);
		if (Who is { } who && who.Object().DBRef != enactor.Object().DBRef) await notify.Notify(who, line);
		return new CallState(result);
	}

	/// <summary>Says why it was refused, or what <paramref name="said"/> makes of it; without that, the lines everyone on the stage reads are enough.</summary>
	public ValueTask<Option<CallState>> DoneAsync(Result<TabletopGame> result, Func<TabletopGame, (string Text, string Result)>? said = null) => result switch
	{
		Error<string> error => WarnAsync(error.Value),
		TabletopGame game => SaidAsync(said?.Invoke(game)),
	};

	/// <inheritdoc cref="DoneAsync(Result{TabletopGame}, Func{TabletopGame, ValueTuple{string, string}})"/>
	public ValueTask<Option<CallState>> DoneAsync(Result<TabletopStage> result, Func<TabletopStage, (string Text, string Result)>? said = null)
	{
		switch (result)
		{
			case Error<string> error: return WarnAsync(error.Value);
			case TabletopStage stage:
				About = stage;
				return SaidAsync(said?.Invoke(stage));
			default: return ValueTask.FromResult<Option<CallState>>(new CallState(""));
		}
	}

	private ValueTask<Option<CallState>> SaidAsync((string Text, string Result)? said) =>
		said is var (text, result) ? SayAsync(text, result) : ValueTask.FromResult<Option<CallState>>(new CallState(""));
}
