using SharpMUSH.Client.Models;

namespace SharpMUSH.Client.Services;

/// <summary>
/// Runs the player's highlight rules (<see cref="HighlightRules"/>) over the play terminal's lines: gives every
/// server line a rule matches its look, marks and rewrites (<see cref="HighlightHtml"/>), hides it when a rule
/// says to, and plays the sound or raises the notification once per frame. Then plays the notification sound for
/// the line's kind (<see cref="NotificationSounds"/>): a page, a channel line, or anything else. And marks the tab
/// unread (<see cref="TabBadge"/>) for it.
/// </summary>
/// <remarks>
/// <para>The look is applied to every line that comes through the terminal, the screen a reload restores
/// included, so a highlight survives a reload. A sound or a notification plays only for a line from a numbered frame
/// the session has not alerted for before (<see cref="TerminalResumeSlot.TryClaimAlert"/>): a restored screen carries
/// no frame number, a replay after a reconnect or a reload skips the frames already claimed, and earlier lines
/// brought back from the kept log come through as not live (<see cref="ITerminalService.MarkEarlier"/>).</para>
/// <para>One frame can hold several lines. A frame raises one rule alert, from its first line a rule alerts for, and
/// one kind's sound, from its first line with one. A kind's sound is left out for a line whose rule plays a sound of
/// its own or hides it, and for lines that arrive just after the player sent something (<see cref="Sent"/>), which are
/// mostly the game echoing it back.</para>
/// <para>A frame marks the tab once for each kind of line in it, from the first such line a rule does not hide. The
/// script leaves the tab alone while it is in front.</para>
/// </remarks>
/// <param name="rules">Resolved on the first server line, so building the terminal does not build the account's services.</param>
/// <param name="sounds">The notification sounds; none, and only the rules alert.</param>
/// <param name="shown">Whether the terminal's character is the one the tab shows; none, and it always is.</param>
/// <param name="badge">The tab's unread mark; none, and the tab is never marked.</param>
public sealed class TerminalHighlights(
	Lazy<IHighlightMatcherSource> rules,
	Lazy<TerminalAlerts> alerts,
	Lazy<INotificationSoundSource>? sounds = null,
	Func<bool>? shown = null,
	TimeProvider? time = null,
	Lazy<ITabBadge>? badge = null)
{
	/// <summary>How long after the player sends a line the game's lines play no kind's sound.</summary>
	public static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(2);

	private readonly TimeProvider _time = time ?? TimeProvider.System;

	// The frame this terminal last claimed: its later lines may still alert, each kind once.
	private long _claimed;
	private long _ruleAlerted;
	private long _cued;
	// The frame each kind of line last marked the tab for: page, channel, the rest.
	private readonly long[] _badged = new long[3];
	private long _sentAt = long.MinValue;

	/// <summary>
	/// The server started a fresh session, whose frames number from 1 again: the frames this terminal claimed and
	/// alerted for were the old session's, and a new frame with the same number is still new.
	/// </summary>
	public void Restarted()
	{
		_claimed = _ruleAlerted = _cued = 0;
		Array.Clear(_badged);
	}

	/// <summary>The player sent a line: what comes back in the next moments is mostly its echo, and plays no kind's sound.</summary>
	public void Sent() => _sentAt = _time.GetTimestamp();

	/// <summary>Marks <paramref name="line"/> and alerts for it, as the rules and the sounds say.</summary>
	/// <param name="live">The line just arrived from the server, rather than being shown again.</param>
	/// <param name="slot">Where the session keeps the frame it last alerted for, when it keeps one.</param>
	/// <param name="who">The character the terminal plays, for the notification's title.</param>
	public void Apply(TerminalLine line, bool live, TerminalResumeSlot? slot, string? who)
	{
		if (line.Source != TerminalLineSource.Server) return;
		var matcher = rules.Value.Matcher;
		var hit = !matcher.IsEmpty && matcher.Match(line.Text, line.Comm) is HighlightHit found ? found : null;
		if (hit is not null) Mark(line, hit);
		if (!live || line.Seq <= 0) return;

		var settings = sounds?.Value.Current ?? NotificationSoundSettings.Default;
		// Another tab showing the character sounds and notifies for this line; this tab still marks its own tab.
		var alerting = hit is { } rule && (rule.Sound != SoundChoice.None || rule.Notify) && _ruleAlerted != line.Seq
			&& !line.HeardElsewhere ? hit : null;
		var cues = settings.For(line.Comm) != SoundChoice.None && _cued != line.Seq && !line.HeardElsewhere
			&& hit is not ({ Hide: true } or { Sound: not SoundChoice.None }) && !JustSent();
		var marks = badge?.Value.Current.On is true && _badged[BadgeSlot(line.Comm)] != line.Seq && hit is not { Hide: true };
		if ((alerting is null && !cues && !marks) || !Claim(line.Seq, slot)) return;

		if (alerting is not null)
		{
			_ruleAlerted = line.Seq;
			_ = alerts.Value.AlertAsync(alerting, line.Text, who, settings.Volume);
		}

		if (cues)
		{
			_cued = line.Seq;
			_ = alerts.Value.CueAsync(line.Comm, settings, shown);
		}

		if (marks)
		{
			_badged[BadgeSlot(line.Comm)] = line.Seq;
			badge!.Value.Note(line.Comm);
		}
	}

	private static int BadgeSlot(TerminalLineComm comm) => comm switch
	{
		TerminalLineComm.Page => 0,
		TerminalLineComm.Channel => 1,
		_ => 2
	};

	private static void Mark(TerminalLine line, HighlightHit hit)
	{
		line.Highlight = hit.Line;
		line.Hidden = hit.Hide;
		// A line whose shown text is not its plain text (a picture, a drawn table) takes no marks: none can be placed.
		if (!hit.KeepsText && HighlightHtml.Apply(line.Html, line.Text, hit) is string marked) line.MarkedHtml = marked;
	}

	private bool JustSent() => _sentAt != long.MinValue && _time.GetElapsedTime(_sentAt) < EchoWindow;

	private bool Claim(long seq, TerminalResumeSlot? slot)
	{
		// A frame claimed already is this terminal's: its later lines may still alert, as the frame's first did not.
		if (seq == _claimed) return true;
		// A fresh session numbers from 1 again, so with no slot any frame but the one claimed is new.
		if (slot is { Revoked: false } && !slot.TryClaimAlert(seq)) return false;
		_claimed = seq;
		return true;
	}
}
