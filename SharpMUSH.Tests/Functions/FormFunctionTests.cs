using System.Collections.Immutable;
using MarkupString.Layout;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.Core;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Messaging.Messages;
using SharpMUSH.Messaging.NATS;

namespace SharpMUSH.Tests.Functions;

/// <summary>
/// Forms: <c>field()</c>, <c>form()</c> and <c>formtrigger()</c>, the forms the world keeps, and sending one back as the
/// portal's form frame does.
/// </summary>
public class FormFunctionTests
{
	[ClassDataSource<ServerWebAppFactory>(Shared = SharedType.PerTestSession)]
	public required ServerWebAppFactory WebAppFactoryArg { get; init; }

	private IMUSHCodeParser FunctionParser => WebAppFactoryArg.FunctionParser;

	private async Task<MString> Eval(string code) =>
		await FunctionParser.EvaluateAsync(MarkupText.Plain(code));

	private static string Drawn(MString text) =>
		string.Join("\n", BlockLayout.Relayout(text, 50, LayoutContext.Default).ToPlainText().Split('\n').Select(line => line.TrimEnd()));

	private static string IdIn(MString form) =>
		System.Text.RegularExpressions.Regex.Match(Drawn(form), "@fill ([0-9a-f]{8})").Groups[1].Value;

	[Test]
	[Arguments("field(text,Name)", "{\"kind\":\"text\",\"label\":\"Name\"}")]
	[Arguments("field(choice,Faction,Crown|Guild,{{\"required\":true}})", "{\"kind\":\"choice\",\"label\":\"Faction\",\"choices\":[\"Crown\",\"Guild\"],\"required\":true}")]
	[Arguments("field(number,Age,{{\"min\":16,\"max\":99}})", "{\"kind\":\"number\",\"label\":\"Age\",\"min\":16,\"max\":99}")]
	[Arguments("field(colour,Eyes)", "#-1 UNKNOWN FIELD KIND")]
	[Arguments("field(text,)", "#-1 A FIELD NEEDS A LABEL")]
	[Arguments("field(choice,Faction)", "#-1 A CHOICE FIELD NEEDS CHOICES")]
	[Arguments("field(text,Code,{{\"hint\":\"Two letters.\",\"width\":4}})", "{\"kind\":\"text\",\"label\":\"Code\",\"hint\":\"Two letters.\",\"width\":4}")]
	[Arguments("field(choice,Post,Harbour Watch|Guild Hall,{{\"values\":\"watch|guild\"}})",
		"{\"kind\":\"choice\",\"label\":\"Post\",\"choices\":[\"Harbour Watch\",\"Guild Hall\"],\"values\":[\"watch\",\"guild\"]}")]
	[Arguments("field(text,Name,{{\"check\":\"Desk/CHECK.NAME\"}})", "{\"kind\":\"text\",\"label\":\"Name\",\"check\":\"Desk/CHECK.NAME\"}")]
	[Arguments("field(text,Name,{{\"values\":\"a\"}})", "#-1 ONLY A CHOICE FIELD TAKES VALUES")]
	[Arguments("field(choice,Post,A|B,{{\"values\":\"a\"}})", "#-1 VALUES MUST MATCH CHOICES")]
	[Arguments("field(text,Name,{{\"check\":\"Desk\"}})", "#-1 A CHECK IS AN OBJECT/ATTRIBUTE")]
	[Arguments("field(text,Name,{{\"width\":0}})", "#-1 LAYOUT OPTION WIDTH: ARGUMENT OUT OF RANGE")]
	public async Task Field_IsJsonOrAnError(string code, string expected)
		=> await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(expected);

	[Test]
	public async Task Form_IsACardOfItsFieldsInWords_AndAWayToFillItIn()
	{
		var form = await Eval("form(+apply %0=%1,Apply,{{\"title\":\"Apply\"}},,field(text,Name,{{\"required\":true}}),field(choice,Faction,Crown|Guild))");
		var drawn = Drawn(form);
		var id = IdIn(form);

		await Assert.That(id).IsNotEmpty();
		await Assert.That(drawn).Contains("Apply").And.Contains("Name (required)").And.Contains("Faction: Crown or Guild");
		await Assert.That(drawn).Contains($"Type @fill {id} to fill it in.");
		await Assert.That(form.Render(MarkupFormat.Html)).Contains($"<form class=\"ms-form\" data-form=\"{id}\"");
	}

	[Test]
	public async Task Form_PointsAtItsOwnFillCommand_WithItsIdAfterIt()
	{
		var form = await Eval("form(+join %0,Join,,+join/fill,field(text,Name))");
		var drawn = Drawn(form);
		var id = System.Text.RegularExpressions.Regex.Match(drawn, "\\+join/fill ([0-9a-f]{8})").Groups[1].Value;

		await Assert.That(id).IsNotEmpty();
		await Assert.That(drawn).Contains($"Type +join/fill {id} to fill it in.").And.DoesNotContain("@fill");
		await Assert.That(Drawn(await Eval("form(+join %0,Join,,,field(text,Name))"))).Contains($"@fill {id}")
			.Because("the fill command is how the form is shown, not part of the form");
	}

	[Test]
	public async Task Form_KeepsTheSameFormUnderTheSameId()
	{
		var first = IdIn(await Eval("form(+same %0,Go,,,field(text,One))"));
		var again = IdIn(await Eval("form(+same %0,Go,{{\"title\":\"Looks only\"}},,field(text,One))"));
		var other = IdIn(await Eval("form(+other %0,Go,,,field(text,One))"));

		await Assert.That(again).IsEqualTo(first);
		await Assert.That(other).IsNotEqualTo(first);
		var kept = await WebAppFactoryArg.Services.GetRequiredService<IMediator>().Send(new GetFormQuery(first));
		await Assert.That(kept is SharpForm { Action: FormCommand { Command: "+same %0" } }).IsTrue();
	}

	[Test]
	[Arguments("form(+x,,,,field(text,A))", "#-1 A FORM NEEDS A BUTTON")]
	[Arguments("form(+x,Go,,,plain)", "#-1 FORM FIELDS COME FROM FIELD()")]
	[Arguments("form(+x,Go,,,field(text,A),plain)", "#-1 FORM FIELDS COME FROM FIELD()")]
	[Arguments("form(,Go,,,field(text,A))", "#-1 A FORM NEEDS A COMMAND")]
	[Arguments("formtrigger(me/NOTHERE_FORMTEST,Go,,,field(text,A))", "#-1 NO SUCH ATTRIBUTE")]
	public async Task Form_RefusesWhatItCannotKeep(string code, string expected)
		=> await Assert.That((await Eval(code)).ToPlainText()).IsEqualTo(expected);

	[Test]
	public async Task FormTrigger_NeedsControlOfTheObject()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(services, services.GetRequiredService<IMediator>(), "FormTrig");
		await Eval("&FORMTEST_POST #1=@pemit %#=posted");

		var result = await WebAppFactoryArg.FunctionParserFor(player)
			.FunctionParse(MarkupText.Plain("formtrigger(#1/FORMTEST_POST,Go,,,field(text,A))"));

		await Assert.That(result!.Message!.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED");
	}

	[Test]
	public async Task SendingAForm_RunsItsCommandAsThePlayer_WithTheAnswers()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			services.GetRequiredService<IConnectionService>(), "FormSend");
		var word = TestIsolationHelpers.GenerateUniqueName("Answer");
		var id = IdIn(await Eval("form(@pemit me=Sent %0 from %1,Send,,,field(text,Name,{{\"required\":true}}),field(choice,Where,Guild|Docks))"));
		var forms = services.GetRequiredService<FormService>();

		await forms.SendAsync(player.Handle, null, id, [$"{word} & co", "docks"]);

		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"Sent {word} & co from Docks");
	}

	[Test]
	public async Task AFrameFromAnEarlierConnection_IsDropped()
	{
		var services = WebAppFactoryArg.Services;
		var connections = services.GetRequiredService<IConnectionService>();
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			connections, "FormStale");
		var session = TestIsolationHelpers.GenerateUniqueName("Session");
		connections.Get(player.Handle)!.Metadata["SessionId"] = session;
		var word = TestIsolationHelpers.GenerateUniqueName("Frame");
		var id = IdIn(await Eval($"form(@pemit me={word} %0,Send,,,field(text,Name))"));
		var forms = services.GetRequiredService<FormService>();

		await forms.SendAsync(player.Handle, $"{session}-old", id, ["stale"]);
		await forms.SendAsync(player.Handle, session, id, ["current"]);

		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"{word} current");
		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef)).DoesNotContain($"{word} stale");
	}

	[Test]
	public async Task AFormSentUnderAnEarlierBinding_IsDropped()
	{
		var services = WebAppFactoryArg.Services;
		var connections = services.GetRequiredService<IConnectionService>();
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			connections, "FormBound");
		var word = TestIsolationHelpers.GenerateUniqueName("Bound");
		var id = IdIn(await Eval($"form(@pemit me={word} %0,Send,,,field(text,Name))"));
		var form = (await services.GetRequiredService<IMediator>().Send(new GetFormQuery(id))).Expect<SharpForm>();
		var character = (await services.GetRequiredService<IMediator>().Send(new GetObjectNodeQuery(player.DbRef))).Expect<AnySharpObject>();
		var forms = services.GetRequiredService<FormService>();

		await forms.SubmitAsync(player.Handle, null, new IConnectionService.BindingLifetime(), character, form, ["stale"]);
		await forms.SubmitAsync(player.Handle, null, connections.Get(player.Handle)!.Binding, character, form, ["current"]);

		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"{word} current");
		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef)).DoesNotContain($"{word} stale");
	}

	[Test]
	public async Task AQueuedFormAction_RunsOnlyIfItsSessionStillHoldsTheConnection()
	{
		var services = WebAppFactoryArg.Services;
		var connections = services.GetRequiredService<IConnectionService>();
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			connections, "FormQueued");
		var word = TestIsolationHelpers.GenerateUniqueName("Queued");
		var scheduler = services.GetRequiredService<ITaskScheduler>();
		ParserState Bound(IConnectionService.BindingLifetime binding) => ParserState.RootFor(player.DbRef) with
		{
			Executor = player.DbRef,
			Enactor = player.DbRef,
			Handle = player.Handle,
			ConnectionBinding = binding,
		};

		await scheduler.AdmitCommandList(MarkupText.Plain($"@pemit me={word} stale"), Bound(new IConnectionService.BindingLifetime()));
		await scheduler.AdmitCommandList(MarkupText.Plain($"@wait 0=@pemit me={word} current"), Bound(connections.Get(player.Handle)!.Binding));

		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"{word} current");
		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef)).DoesNotContain($"{word} stale");
	}

	[Test]
	public async Task APortal_IsToldWhetherItsFormWasSentOrRefused()
	{
		var services = WebAppFactoryArg.Services;
		var connections = services.GetRequiredService<IConnectionService>();
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			connections, "FormStatus");
		connections.Update(player.Handle, "ConnectionType", "websocket");
		var word = TestIsolationHelpers.GenerateUniqueName("Status");
		var id = IdIn(await Eval($"form(@pemit me={word} %0,Send,,,field(text,Name,{{{{\"required\":true}}}}))"));
		var forms = services.GetRequiredService<FormService>();

		await using var nats = new NatsConnection(new NatsOpts
		{
			Url = $"nats://localhost:{WebAppFactoryArg.NatsTestServer.Instance.GetMappedPublicPort(4222)}"
		});
		var subject = NatsSubjects.For(typeof(WebSocketOutputMessage), services.GetRequiredService<NatsOptions>().SubjectPrefix);
		await using var published = await nats.SubscribeCoreAsync(subject, serializer: CompressingNatsSerializer<WebSocketOutputMessage>.Default);
		await nats.PingAsync();

		await forms.SendAsync(player.Handle, null, id, [""]);
		await forms.SendAsync(player.Handle, null, id, ["Wren"]);

		var frames = new List<string>();
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
		await foreach (var message in published.Msgs.ReadAllAsync(timeout.Token))
		{
			if (message.Data is not { } output || output.Handle != player.Handle) continue;
			frames.Add(output.Data);
			if (frames.Count == 2) break;
		}

		await Assert.That(frames).IsEquivalentTo(new[]
		{
			WebSocketOobEnvelope.Build(WebSocketOobEnvelope.FormPackage, $"{{\"id\":\"{id}\",\"status\":\"refused\"}}"),
			WebSocketOobEnvelope.Build(WebSocketOobEnvelope.FormPackage, $"{{\"id\":\"{id}\",\"status\":\"sent\"}}"),
		}, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	[Test]
	public async Task AChoiceWithValues_SendsTheValue_AndShowsTheWords()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			services.GetRequiredService<IConnectionService>(), "FormValue");
		var word = TestIsolationHelpers.GenerateUniqueName("Post");
		var form = await Eval($"form(@pemit me={word} %0,Send,,,field(choice,Post,Harbour Watch|Guild Hall,{{{{\"values\":\"watch|guild\"}}}}))");

		await Assert.That(Drawn(form)).Contains("Post: Harbour Watch or Guild Hall");
		await services.GetRequiredService<FormService>().SendAsync(player.Handle, null, IdIn(form), ["harbour watch"]);

		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"{word} watch");
	}

	[Test]
	public async Task AFieldsCheck_RefusesWhatItAnswers_AndLetsTheRestThrough()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			services.GetRequiredService<IConnectionService>(), "FormCheck");
		var word = TestIsolationHelpers.GenerateUniqueName("Checked");
		await Eval("attrib_set(#1/FORMTEST_CHECK,lit([if(strmatch(%0,Bad*),That name is taken.)]))");
		var id = IdIn(await Eval($"form(@pemit me={word} %0,Send,,,field(text,Name,{{{{\"check\":\"#1/FORMTEST_CHECK\"}}}}))"));
		var forms = services.GetRequiredService<FormService>();

		await forms.SendAsync(player.Handle, null, id, ["Badger"]);
		await Assert.That(() => WebAppFactoryArg.Notifications.ForHandle(player.Handle))
			.WaitsFor(lines => lines.Contains("That name is taken."), timeout: TimeSpan.FromSeconds(5), pollingInterval: TimeSpan.FromMilliseconds(50));

		await forms.SendAsync(player.Handle, null, id, ["Wren"]);
		await WebAppFactoryArg.Notifications.WaitForAsync(player.DbRef, $"{word} Wren");
		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef)).DoesNotContain($"{word} Badger");
	}

	[Test]
	public async Task AFormsCheck_NeedsControlOfItsObject()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerAsync(services, services.GetRequiredService<IMediator>(), "FormCheckPerm");
		await Eval("attrib_set(#1/FORMTEST_CHECK2,ok)");

		var result = await WebAppFactoryArg.FunctionParserFor(player)
			.FunctionParse(MarkupText.Plain("form(+x %0,Go,,,field(text,A,{{\"check\":\"#1/FORMTEST_CHECK2\"}}))"));

		await Assert.That(result!.Message!.ToPlainText()).IsEqualTo("#-1 PERMISSION DENIED");
	}

	[Test]
	public async Task AFormsLock_RefusesWhoeverFailsIt()
	{
		var services = WebAppFactoryArg.Services;
		var player = await TestIsolationHelpers.CreateTestPlayerWithHandleAsync(services, services.GetRequiredService<IMediator>(),
			services.GetRequiredService<IConnectionService>(), "FormLock");
		var word = TestIsolationHelpers.GenerateUniqueName("Locked");
		var id = IdIn(await Eval($"form(@pemit me={word} %0,Send,{{{{\"lock\":\"FLAG^WIZARD\"}}}},,field(text,Name))"));

		await services.GetRequiredService<FormService>().SendAsync(player.Handle, null, id, ["Wren"]);

		await Assert.That(() => WebAppFactoryArg.Notifications.ForHandle(player.Handle))
			.WaitsFor(lines => lines.Contains(FormService.LockedOut), timeout: TimeSpan.FromSeconds(5), pollingInterval: TimeSpan.FromMilliseconds(50));
		await Assert.That(WebAppFactoryArg.Notifications.For(player.DbRef)).DoesNotContain($"{word} Wren");
		await Assert.That((await Eval("form(+x %0,Go,{{\"lock\":\"(((\"}},,field(text,A))")).ToPlainText()).IsEqualTo("#-1 INVALID LOCK");
	}

	[Test]
	public async Task FillingInAForm_ShowsTheHint_AndSendsTheValues()
	{
		var form = new SharpForm("t", "Go", [
			new FormField(FormFieldKind.Choice, "Post") { Choices = ["Harbour Watch", "Guild Hall"], Hint = "Where you report." },
		], new FormCommand("+post %0"), new DBRef(1))
		{ Rules = [new FieldRule { Values = ["watch", "guild"] }] };
		var fill = FormFill.Start(form);

		await Assert.That(FormService.Prompt(fill)).IsEqualTo("Post (1 of 1). Choose 1 Harbour Watch, 2 Guild Hall. Where you report.");
		await Assert.That(FormService.Prompt(fill with { Index = 1, Values = ["Guild Hall"] })).StartsWith("Send it as: +post guild");
		await Assert.That(FormService.Prompt(FormFill.Start(form with { Fields = [new FormField(FormFieldKind.Text, "Desc") { Value = "Tall." }] })))
			.IsEqualTo("Desc (1 of 1). Now: Tall.");
	}

	[Test]
	public async Task AnEditForm_StartsWithWhatIsStored_QuotesAndAll()
	{
		await Eval("attrib_set(me/FORMTEST_DESC,A \"tall\" figure\\, in grey.)");
		var form = await Eval("form(&FORMTEST_DESC me=%0,Save,,,field(text,Short description,json(object,value,json(string,get(me/FORMTEST_DESC)))))");

		await Assert.That(form.Render(MarkupFormat.Html)).Contains("value=\"A &quot;tall&quot; figure, in grey.\"");
	}

	[Test]
	public async Task FormLooks_ReachThePortal()
	{
		var html = (await Eval("form(+x %0,Go,{{\"button\":\"error\",\"labels\":\"beside\"}},,field(text,Code,{{\"hint\":\"Two letters.\",\"width\":4}}))"))
			.Render(MarkupFormat.Html);

		await Assert.That(html).Contains("ms-form-beside").And.Contains("tone-error").And.Contains("Two letters.").And.Contains("4ch");
		await Assert.That((await Eval("form(+x %0,Go,{{\"button\":\"nope\"}},,field(text,A))")).ToPlainText()).IsEqualTo("#-1 UNKNOWN TONE");
	}

	[Test]
	public async Task AStatus_MarksTheFormOnThePage_AndIsNotPartOfItsId()
	{
		var marked = await Eval("form(+x %0,Go,{{\"status\":\"completed\"}},,field(text,A))");
		var plain = await Eval("form(+x %0,Go,,,field(text,A))");

		await Assert.That(marked.Render(MarkupFormat.Html)).Contains("data-form-status=\"completed\"").And.Contains("ms-form-status-completed");
		await Assert.That(marked.ToPlainText()).IsEqualTo(plain.ToPlainText());
		await Assert.That((await Eval("decompose(form(+x %0,Go,{{\"status\":\"completed\"}},,field(text,A)))")).ToPlainText()).Contains("\"status\":\"completed\"");
	}

	[Test]
	public async Task SendingAForm_TheGameChecksTheAnswers()
	{
		var form = new SharpForm("t", "Go", [
			new FormField(FormFieldKind.Text, "Name") { Required = true },
			new FormField(FormFieldKind.Number, "Age") { Min = 16, Max = 99 },
			new FormField(FormFieldKind.Choice, "Where") { Choices = ["Guild", "Docks"] },
			new FormField(FormFieldKind.Check, "Armed"),
		], new FormCommand("+x"), new DBRef(1));

		await Assert.That(FormService.Check(form, [null, "20", "Guild", null]) is Error<string> { Value: "That form needs Name." }).IsTrue();
		await Assert.That(FormService.Check(form, ["Wren", "12", "Guild", null]) is Error<string> { Value: "Age must be a whole number from 16 to 99." }).IsTrue();
		await Assert.That(FormService.Check(form, ["Wren", "20", "Moon", null]) is Error<string> { Value: "Where must be one of Guild or Docks." }).IsTrue();
		await Assert.That(FormService.Check(form, ["Wren", "", "docks", "1"]) is ImmutableArray<string> answers
			&& answers.SequenceEqual(["Wren", "", "Docks", "1"])).IsTrue();
	}

	[Test]
	public async Task ARequiredTickBox_MustBeTicked()
	{
		var form = new SharpForm("t", "Go", [new FormField(FormFieldKind.Check, "I agree") { Required = true }], new FormCommand("+x"), new DBRef(1));

		await Assert.That(FormService.Check(form, [null]) is Error<string> { Value: "That form needs a yes to I agree." }).IsTrue();
		await Assert.That(FormService.Check(form, ["1"]) is ImmutableArray<string> ticked && ticked.SequenceEqual(["1"])).IsTrue();
		await Assert.That(Drawn(await Eval("form(+x %0,Go,,,field(check,I agree,{{\"required\":true}}))"))).Contains("I agree (must be yes)");
	}

	[Test]
	public async Task ARequiredText_OfOnlyControlCharacters_IsMissing()
	{
		var form = new SharpForm("t", "Go", [new FormField(FormFieldKind.Text, "Name") { Required = true }], new FormCommand("+x"), new DBRef(1));

		await Assert.That(FormService.Check(form, ["\u0000\u0007"]) is Error<string> { Value: "That form needs Name." }).IsTrue();
	}

	[Test]
	public async Task AFilledCommand_WritesLineBreaksAsPercentR()
		=> await Assert.That(FormService.Fill("+note %0=%1", ["Lamps", "one\ntwo"])).IsEqualTo("+note Lamps=one%rtwo");
}
