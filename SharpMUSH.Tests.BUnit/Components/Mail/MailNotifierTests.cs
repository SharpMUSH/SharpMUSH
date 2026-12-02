using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using SharpMUSH.Client.Components.Mail;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.Models.Packages;

namespace SharpMUSH.Tests.BUnit.Components.Mail;

/// <summary>
/// A new-mail pop-up closes by itself after <see cref="NoticePreferences.MailFadeAfter"/>, unless the player turned off
/// the Notices preference that lets it; then it stays until it is closed.
/// </summary>
public class MailNotifierTests : TrackingBunitContext
{
	/// <summary>Time that moves only when the test says: each tick fires the timers waiting then, and records how long each waited.</summary>
	private sealed class ManualTime : TimeProvider
	{
		private readonly List<(TimerCallback Callback, object? State)> _waiting = [];

		public List<TimeSpan> Waits { get; } = [];

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			lock (_waiting)
			{
				_waiting.Add((callback, state));
				Waits.Add(dueTime);
			}

			return new Stopped();
		}

		public void Tick()
		{
			(TimerCallback Callback, object? State)[] due;
			lock (_waiting)
			{
				due = [.. _waiting];
				_waiting.Clear();
			}

			foreach (var (callback, state) in due) callback(state);
		}

		private sealed class Stopped : ITimer
		{
			public bool Change(TimeSpan dueTime, TimeSpan period) => true;

			public void Dispose()
			{
			}

			public ValueTask DisposeAsync() => ValueTask.CompletedTask;
		}
	}

	private readonly ManualTime _time = new();

	private (MailApiFake Fake, ISnackbar Snackbar) Arrange(bool fades, bool readable = true)
	{
		var fake = MailApiFake.Install(this);
		fake.MailFades = fades;
		fake.NoticesReadable = readable;
		Services.AddSingleton<TimeProvider>(_time);
		Render<MudSnackbarProvider>();
		Render<MailNotifier>();
		return (fake, Services.GetRequiredService<ISnackbar>());
	}

	private async Task DeliverAsync(MailApiFake fake, ISnackbar snackbar)
	{
		fake.Deliver(new(4, "Mara Quill", "Second bell", DateTimeOffset.UnixEpoch, Read: false, Urgent: false, "INBOX"));
		await WaitUntilAsync(() => snackbar.ShownSnackbars.Any());
		await Assert.That(snackbar.ShownSnackbars).IsNotEmpty().Because("the new-mail pop-up appeared");
	}

	private static async Task WaitUntilAsync(Func<bool> condition, Action? meanwhile = null)
	{
		var until = DateTime.UtcNow.AddSeconds(5);
		while (!condition() && DateTime.UtcNow < until)
		{
			meanwhile?.Invoke();
			await Task.Delay(20);
		}
	}

	/// <summary>Lets every timer the pop-up starts run out, for as long as it keeps starting them.</summary>
	private Task RunTimersOutAsync(ISnackbar snackbar) => WaitUntilAsync(() => !snackbar.ShownSnackbars.Any(), _time.Tick);

	[Test]
	public async Task WithMailFadesOff_ThePopUpStaysUntilClosed()
	{
		var (fake, snackbar) = Arrange(fades: false);
		await DeliverAsync(fake, snackbar);

		await RunTimersOutAsync(snackbar);

		await Assert.That(snackbar.ShownSnackbars.Select(s => s.Message)).Contains("MailNewFromSubject(Mara Quill, Second bell)");
		await Assert.That(_time.Waits).DoesNotContain(NoticePreferences.MailFadeAfter);
	}

	[Test]
	public async Task WithMailFadesOn_ThePopUpClosesAfterTenSeconds()
	{
		var (fake, snackbar) = Arrange(fades: true);
		await DeliverAsync(fake, snackbar);

		await RunTimersOutAsync(snackbar);

		await Assert.That(snackbar.ShownSnackbars).IsEmpty();
		await Assert.That(_time.Waits).Contains(NoticePreferences.MailFadeAfter)
			.Because("it waits ten seconds before it starts to close");
	}

	[Test]
	public async Task WhenThePreferenceCannotBeRead_ThePopUpClosesAsByDefault()
	{
		var (fake, snackbar) = Arrange(fades: false, readable: false);
		await DeliverAsync(fake, snackbar);

		await RunTimersOutAsync(snackbar);

		await Assert.That(snackbar.ShownSnackbars).IsEmpty();
	}

	/// <summary>A message announced while the tab switches character is not shown to the next character.</summary>
	[Test]
	public async Task AMessageForThePreviousCharacter_IsNotShown()
	{
		var fake = MailApiFake.Install(this);
		var hold = fake.HoldNotices = new TaskCompletionSource();
		Services.AddSingleton<TimeProvider>(_time);
		Render<MudSnackbarProvider>();
		Render<MailNotifier>();
		var snackbar = Services.GetRequiredService<ISnackbar>();

		fake.Deliver(new(4, "Mara Quill", "Second bell", DateTimeOffset.UnixEpoch, Read: false, Urgent: false, "INBOX"));
		await fake.NoticesAsked.Task.WaitAsync(TimeSpan.FromSeconds(5));
		fake.SwitchCharacter();
		hold.SetResult();
		// Nothing to wait for when nothing comes: give the held notice time to finish, then look.
		await Task.Delay(TimeSpan.FromMilliseconds(200));

		await Assert.That(snackbar.ShownSnackbars).IsEmpty();
	}

	[Test]
	public async Task WithMailFadesOn_TheUnreadCountStays()
	{
		var (fake, snackbar) = Arrange(fades: true);
		var watch = Services.GetRequiredService<MailWatch>();
		await watch.RefreshAsync();
		await DeliverAsync(fake, snackbar);

		await RunTimersOutAsync(snackbar);

		await Assert.That(watch.InboxUnread).IsEqualTo(3);
	}
}
