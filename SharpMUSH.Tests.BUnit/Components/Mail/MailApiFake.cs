using System.Net;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using NSubstitute;
using SharpMUSH.Client.Services;
using SharpMUSH.Library.API;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components.Mail;

/// <summary>
/// The slice of <c>api/mail</c> the Mail section reads: two folders, an INBOX with two unread
/// messages and one read, a SENT folder with one, and one message sent to two players. Reading a message marks it read, as the server does.
/// </summary>
public sealed class MailApiFake : HttpMessageHandler
{
	private List<MailService.MailSummary> _inbox =
	[
		new(1, "Tomas Reyes", "The ledger", DateTimeOffset.UnixEpoch, Read: false, Urgent: false, "INBOX"),
		new(2, "Wren Halloway", "Calendar of Feasts", DateTimeOffset.UnixEpoch, Read: false, Urgent: true, "INBOX", Message: Message),
		new(3, "Ilsa Varn", "Lanterns", DateTimeOffset.UnixEpoch, Read: true, Urgent: false, "INBOX"),
	];

	private List<MailService.MailSummary> _sent =
	[
		new(1, "Ilsa Varn", "Re: The ledger", DateTimeOffset.UnixEpoch, Read: true, Urgent: false, "SENT"),
	];

	private string[] _folders = ["INBOX", "SENT"];

	/// <summary>What the character sent (<c>api/mail/sent</c>): one message to two players, one of whom read it.</summary>
	private List<MailService.SentMail> _sentMail =
	[
		new(7, ["Tomas Reyes", "Wren Halloway"], "Lantern route", DateTimeOffset.UnixEpoch, Urgent: false, ReadBy: 1),
	];

	public const string SentBody = "Take the river path.";

	/// <summary>The character the tab acts as first, whose mailbox the fields above are.</summary>
	public static readonly AccountAuthService.CharacterSummary First = new(313, 1, "Ilsa Varn", "PLAYER", IsActing: true);

	/// <summary>The character <see cref="SwitchCharacter"/> switches to.</summary>
	public static readonly AccountAuthService.CharacterSummary Second = new(314, 1, "Wren Halloway", "PLAYER", IsActing: true);

	/// <summary>The command terminal's OOB store, where <c>mail.new</c> arrives.</summary>
	public OobChannelStore Oob { get; } = new();

	/// <summary>The account session the Mail section reads its acting character from.</summary>
	public IAccountAuthState Auth { get; } = Substitute.For<IAccountAuthState>();

	/// <summary>
	/// When set, a message read is answered — against the mailbox as it stood when the request arrived —
	/// only once this completes: a read still in flight across a character switch.
	/// </summary>
	public TaskCompletionSource? HoldReads { get; set; }

	/// <summary>The account's Notices preference: whether new-mail pop-ups close by themselves.</summary>
	public bool MailFades { get; set; } = true;

	/// <summary>Whether the Notices preference can be read; false answers it 404.</summary>
	public bool NoticesReadable { get; set; } = true;

	/// <summary>When set, the Notices preference is answered only once this completes.</summary>
	public TaskCompletionSource? HoldNotices { get; set; }

	/// <summary>Completes when the Notices preference is asked for.</summary>
	public TaskCompletionSource NoticesAsked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

	/// <summary>When set, a folder list is answered only once this completes.</summary>
	public TaskCompletionSource? HoldLists { get; set; }

	public MailApiFake() => Auth.ActiveCharacter.Returns(First);

	/// <summary>
	/// The first inbox message is deleted somewhere else (another tab, <c>@mail</c> in the game): every message after it
	/// moves up a number, and the page's list does not know yet.
	/// </summary>
	public void DeleteFirstElsewhere() => _inbox = [.. _inbox.Skip(1).Select((row, i) => row with { Number = i + 1 })];

	/// <summary>Empties the inbox, before the page first reads it.</summary>
	public void EmptyInbox() => _inbox = [];

	/// <summary>
	/// The tab switches to another character. The server binds every later request to the new one, so
	/// from here on it answers with that character's mailbox — folders INBOX and PLOTS, one unread
	/// message — and the account session announces the change.
	/// </summary>
	public void SwitchCharacter()
	{
		_folders = ["INBOX", "PLOTS"];
		_inbox = [new(1, "Mara Quill", "Second bell", DateTimeOffset.UnixEpoch, Read: false, Urgent: false, "INBOX")];
		_sent = [];
		_sentMail = [];
		Auth.ActiveCharacter.Returns(Second);
		Auth.ActiveCharacterChanged += Raise.Event<Action>();
	}

	public const string Body = "Meet me by the second bell.";

	/// <summary>The conversation message 2 of the inbox is in: Wren wrote to Ilsa and Tomas, and Ilsa replied.</summary>
	public static readonly Guid Thread = Guid.Parse("019ac4f2-6b1e-7c3d-9a8f-2d4e5f6a7b8c");

	/// <summary>The id of message 2 of the first character's inbox, which a reply to it carries.</summary>
	public static readonly Guid Message = Guid.Parse("019ac4f2-6b1e-7c3d-9a8f-000000000002");
	public static readonly Guid FirstMessage = Guid.Parse("019ac4f2-6b1e-7c3d-9a8f-000000000001");

	/// <summary>Every request answered, as its method and its path with the query, without the leading slash.</summary>
	public List<string> Requests { get; } = [];

	/// <summary>Every reply posted, as its path and body.</summary>
	public List<(string Path, string Body)> Replies { get; } = [];

	/// <summary>A message arrives in the inbox, and the game pushes <c>mail.new</c> for it, as comm-feed does.</summary>
	public void Deliver(MailService.MailSummary message)
	{
		_inbox = [.. _inbox, message];
		Oob.Set(MailWatch.NewMailPackage, System.Text.Json.JsonSerializer.Serialize(new
		{
			v = 2,
			number = message.Number,
			from = message.From,
			subject = message.Subject,
			urgent = message.Urgent
		}));
	}

	/// <summary>Every list or folder request the fake has answered, to prove a change was applied without one.</summary>
	public int ListRequests { get; private set; }

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		// Answered now, held after: a held read is the previous mailbox's, whatever happens meanwhile.
		var (response, isRead) = Answer(request);
		if (isRead && HoldReads is { } hold) await hold.Task;
		if (request.RequestUri!.AbsolutePath == "/api/mail" && request.Method == HttpMethod.Get && HoldLists is { } lists) await lists.Task;
		if (request.RequestUri.AbsolutePath == "/api/preferences/portal.notices" && HoldNotices is { } notices)
		{
			NoticesAsked.TrySetResult();
			await notices.Task;
		}

		return response;
	}

	/// <summary>The response, and whether the request was a message read.</summary>
	private (HttpResponseMessage Response, bool IsRead) Answer(HttpRequestMessage request)
	{
		var path = request.RequestUri!.AbsolutePath.TrimStart('/');
		var query = request.RequestUri.Query;
		lock (Requests) Requests.Add($"{request.Method} {request.RequestUri.PathAndQuery.TrimStart('/')}");

		if (request.Method == HttpMethod.Get && path is "api/mail/folders" or "api/mail") ListRequests++;
		if (request.Method == HttpMethod.Get && path == "api/mail/folders") return (Json(_folders), false);
		if (request.Method == HttpMethod.Get && path == "api/preferences/portal.notices" && NoticesReadable)
			return (Json(new PreferenceGroupResponse("portal.notices", "portal", "account", "Notices", string.Empty,
				new Dictionary<string, JsonElement> { ["mail_fades"] = JsonSerializer.SerializeToElement(MailFades) }, [], null)), false);
		if (request.Method == HttpMethod.Get && path == "api/mail") return (Json(query.Contains("folder=SENT") ? _sent : _inbox), false);
		if (request.Method == HttpMethod.Get && path == "api/mail/sent") return (Json(_sentMail), false);
		if (request.Method == HttpMethod.Get && path.StartsWith("api/mail/sent/", StringComparison.Ordinal)
			&& long.TryParse(path["api/mail/sent/".Length..], out var sentId)
			&& _sentMail.FirstOrDefault(m => m.Id == sentId) is { } sentRow)
			return (Json(new MailService.SentMailMessage(sentRow.Id, sentRow.To, sentRow.Subject, SentBody, sentRow.DateSent,
				sentRow.Urgent, sentRow.ReadBy)), false);

		if (request.Method == HttpMethod.Get && path == $"api/mail/thread/{Thread}")
			return (Json<List<MailService.MailThreadEntry>>(
			[
				new(2, "INBOX", "Wren Halloway", ["Ilsa Varn", "Tomas Reyes"], "Calendar of Feasts", DateTimeOffset.UnixEpoch, Urgent: true, Sent: false),
				new(null, null, "Ilsa Varn", ["Wren Halloway"], "Re: Calendar of Feasts", DateTimeOffset.UnixEpoch.AddHours(1), Urgent: false, Sent: true, Depth: 1),
			]), false);

		var parts = path.Split('/');
		if (request.Method == HttpMethod.Post && parts is ["api", "mail", _, _, "reply"])
		{
			Replies.Add((path, request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()));
			return (Json(new { sent = true }), false);
		}

		if (parts is ["api", "mail", var folderName, var numberText] && int.TryParse(numberText, out var number))
		{
			var folder = folderName == "SENT" ? _sent : folderName == "INBOX" ? _inbox : null;
			var index = folder?.FindIndex(m => m.Number == number) ?? -1;
			if (folder is not null && index >= 0)
			{
				var row = folder[index];
				// As the server does: a message named by id is refused when its number now holds another. A row given no id
				// reads as FirstMessage, as the read below answers.
				if (System.Web.HttpUtility.ParseQueryString(query)["message"] is { } named && Guid.Parse(named) != (row.Message ?? FirstMessage))
					return (new HttpResponseMessage(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { error = "That message has moved." }) }, false);
				if (request.Method == HttpMethod.Delete)
				{
					folder.RemoveAt(index);
					return (new HttpResponseMessage(HttpStatusCode.NoContent), false);
				}

				folder[index] = row with { Read = true };
				// Message 2 of the first character's inbox went to two players, and is in a conversation.
				var threaded = folderName == "INBOX" && number == 2 && row.From == "Wren Halloway";
				return (Json(new MailService.MailMessage(row.Number, row.From, row.Subject, Body, row.DateSent, row.Urgent, true, folderName,
					To: threaded ? ["Ilsa Varn", "Tomas Reyes"] : [First.Name], Thread: threaded ? Thread : null, Message: threaded ? Message : FirstMessage)), true);
			}
		}

		return (new HttpResponseMessage(HttpStatusCode.NotFound), false);
	}

	private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

	/// <summary>Registers the fake behind a real <see cref="MailService"/>, a terminal in the given state, and the rest.</summary>
	public static MailApiFake Install(TrackingBunitContext ctx, bool connected = true)
	{
		var fake = new MailApiFake();
		var client = ctx.Track(new HttpClient(fake) { BaseAddress = new Uri("https://localhost:8081/") });
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(client);
		var terminal = Substitute.For<ITerminalService>();
		terminal.IsConnected.Returns(connected);
		terminal.OobChannels.Returns(fake.Oob);
		var mail = new MailService(factory, fake.Auth);
		ctx.Services
			.AddMudServices()
			.AddSingleton(factory)
			.AddSingleton(terminal)
			.AddSingleton(fake.Auth)
			.AddSingleton(mail)
			.AddSingleton(new MailWatch(mail, terminal, fake.Auth))
			.AddSingleton<SidebarCollapseService>()
			.AddEchoLocalizer();
		ctx.JSInterop.Mode = JSRuntimeMode.Loose;
		ctx.AddAuthorization().SetAuthorized("headwiz");
		return fake;
	}
}
