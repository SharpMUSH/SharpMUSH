using System.Collections.Immutable;
using MarkupString.Layout;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Models.Forms;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;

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
