using Microsoft.AspNetCore.Components;
using NSubstitute;
using Bunit;
using MarkupString;
using MarkupString.Ansi;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using SharpMUSH.Client.Components.Scenes;
using SharpMUSH.Client.Models;
using SharpMUSH.Tests.BUnit.Resources;

namespace SharpMUSH.Tests.BUnit.Components.Play;

/// <summary>
/// README §5.4 story row (boards 01, 05): a 44px portrait, the name in its colour and the time, then
/// the pose; an OOC pose is the band (§4.10); names of the others are mentions. Each pose draws as its type's
/// presentation says, and carries the type for a staff stylesheet.
/// </summary>
public class StoryPoseTests : TrackingBunitContext
{
	public StoryPoseTests()
	{
		Services.AddLocalization();
		Services.AddMudServices();
		JSInterop.Mode = JSRuntimeMode.Loose;
	}

	private static ScenePoseView Pose(string author = "Tomas Reyes", string showAs = "", IReadOnlyList<string>? tags = null,
		string markup = "leans on a stack of crates", bool deleted = false, int edits = 1, string type = "ic",
		IReadOnlyDictionary<string, string>? meta = null) =>
		new("P1", "42", "#312", author, showAs, "#1201", "Lower Docks", "pose", tags ?? [], meta ?? new Dictionary<string, string>(),
			new DateTimeOffset(2026, 9, 30, 17, 2, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), deleted, markup, markup, edits, null, null, null,
			type);

	/// <summary>The scene package's ooc type: a band in the muted tone.</summary>
	private static readonly PoseTypeInfo Ooc = new("ooc", "OOC", "band", "muted", "", false, false, 20);

	private IRenderedComponent<StoryPose> RenderOoc(ScenePoseView pose, Action<ComponentParameterCollectionBuilder<StoryPose>>? more = null) =>
		Render<StoryPose>(p =>
		{
			p.Add(x => x.Pose, pose).Add(x => x.PoseType, Ooc);
			more?.Invoke(p);
		});

	[Test]
	public async Task APose_HasItsPortrait_TheNameInItsColour_TheTime_AndTheText()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.ImageUrl, "/api/wiki-assets/t/tomas.jpg").Add(x => x.Color, "#ffb454"));
		await Assert.That(cut.Find("img.story-portrait").GetAttribute("src")).IsEqualTo("/api/wiki-assets/t/tomas.jpg");
		await Assert.That(cut.Find(".story-name").TextContent).IsEqualTo("Tomas Reyes");
		await Assert.That(cut.Find(".story-name").GetAttribute("style")).Contains("color:#ffb454");
		await Assert.That(cut.Find(".story-time").TextContent)
			.IsEqualTo(DateTimeOffset.FromUnixTimeMilliseconds(Pose().CreatedAt).ToLocalTime().ToString("HH:mm"));
		await Assert.That(cut.Find(".story-body").TextContent).IsEqualTo("leans on a stack of crates");
	}

	[Test]
	public async Task TheNameCard_IsTheAuthors_AndAPersonaOpensNone()
	{
		var own = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()));
		var persona = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(showAs: "Mysterious Stranger")));

		await Assert.That(own.FindComponent<SharpMUSH.Client.Components.Characters.NameCard>().Instance.CharacterName).IsEqualTo("Tomas Reyes");
		await Assert.That(persona.Find(".story-name").TextContent).IsEqualTo("Mysterious Stranger");
		await Assert.That(persona.FindComponent<SharpMUSH.Client.Components.Characters.NameCard>().Instance.CharacterName).IsEqualTo(string.Empty);
	}

	[Test]
	public async Task WithoutAPicture_ThePortraitIsInitials_OnTheNamesTint()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.ImageUrl, "javascript:alert(1)"));
		await Assert.That(cut.FindAll("img").Count).IsEqualTo(0);
		await Assert.That(cut.Find(".story-portrait--initials").TextContent).IsEqualTo("TR");
		await Assert.That(cut.Find(".story-name").GetAttribute("style")).IsNull()
			.Because("with no colour sent the name takes the default");
	}

	[Test]
	public async Task AnOocPose_IsTheBand_WithThePictureUnderTheOocWord()
	{
		var cut = RenderOoc(Pose(author: "Wren Halloway", type: "ooc", markup: "brb, making tea"),
			p => p.Add(x => x.ImageUrl, "/w.jpg").Add(x => x.Color, "#6aa7ff"));
		await Assert.That(cut.Find(".kit-ooc-tile img.kit-ooc-picture").GetAttribute("src")).EndsWith("/w.jpg");
		await Assert.That(cut.Find(".kit-ooc-tag").TextContent).IsEqualTo("OOC");
		await Assert.That(cut.Find(".kit-ooc-name").TextContent).IsEqualTo("Wren Halloway");
		await Assert.That(cut.Find(".kit-ooc-text").TextContent).IsEqualTo("brb, making tea");
		await Assert.That(cut.FindAll(".kit-ooc-initials").Count).IsEqualTo(0);
	}

	[Test]
	public async Task AnOocPose_WithoutAPicture_HasInitialsInPlaceOfThePortrait()
	{
		var cut = RenderOoc(Pose(author: "Wren Halloway", type: "ooc", markup: "brb, making tea"));
		await Assert.That(cut.Find(".kit-ooc .kit-ooc-initials").TextContent).IsEqualTo("WH");
		await Assert.That(cut.FindAll("img").Count).IsEqualTo(0);
	}

	/// <summary>
	/// The <c>ooc</c> command records <c>Name: words</c>; the band already names the speaker, so it shows the
	/// words. A posed OOC line keeps its name, which is part of the sentence.
	/// </summary>
	[Test]
	[Arguments("Wren Halloway: brb, making tea", "brb, making tea")]
	[Arguments("Wren Halloway waves.", "Wren Halloway waves.")]
	[Arguments("Tomas: hi", "Tomas: hi")]
	public async Task AnOocBand_DropsTheSpeakersNameFromWhatWasSaid(string recorded, string shown)
	{
		var cut = RenderOoc(Pose(author: "Wren Halloway", type: "ooc", markup: recorded));
		await Assert.That(cut.Find(".kit-ooc-text").TextContent).IsEqualTo(shown);
	}

	[Test]
	public async Task APersona_ShowsItsOwnName()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(author: "Alice", showAs: "Mysterious Stranger")));
		await Assert.That(cut.Find(".story-name").TextContent).IsEqualTo("Mysterious Stranger");
	}

	[Test]
	public async Task EditedAndDeleted_AreMarked()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(deleted: true, edits: 3)));
		await Assert.That(cut.Find(".story-row").ClassList).Contains("story-row--deleted");
		await Assert.That(cut.FindAll(".story-edited").Count).IsEqualTo(1);
	}

	[Test]
	public async Task YourOwnPose_HasEdit_WhichSavesTheWholeText()
	{
		(string PoseId, string Text)? saved = null;
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.CanEdit, true)
			.Add(x => x.OnEdit, e => saved = e));
		var edit = cut.Find("button.story-edit-btn");
		await Assert.That(edit.GetAttribute("aria-label")).IsEqualTo("Edit");
		await edit.ClickAsync();
		await Assert.That(cut.Find("textarea.story-editor-input").GetAttribute("value")).IsEqualTo("leans on a stack of crates");
		await Assert.That(cut.FindAll(".story-body").Count).IsEqualTo(0).Because("the text is being edited in its place");

		await cut.Find("textarea.story-editor-input").InputAsync("leans on the crates, waiting.");
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(saved).IsEqualTo(("P1", @"leans on the crates\, waiting."))
			.Because("the box is the pose as shown, and goes back as decompose() writes it");
		await Assert.That(cut.FindAll(".story-editor").Count).IsEqualTo(0);
	}

	[Test]
	public async Task YourOwnOocPose_HasEditToo()
	{
		(string PoseId, string Text)? saved = null;
		var cut = RenderOoc(Pose(type: "ooc", markup: "brb, making tea"), p => p.Add(x => x.CanEdit, true)
			.Add(x => x.OnEdit, e => saved = e));
		await Assert.That(cut.FindAll(".story-row--ooc").Count).IsEqualTo(1);
		await cut.Find("button.story-edit-btn").ClickAsync();
		await Assert.That(cut.Find("textarea.story-editor-input").GetAttribute("value")).IsEqualTo("brb, making tea")
			.Because("the box holds the pose as it shows");
		await cut.Find("textarea.story-editor-input").InputAsync("back, tea made");
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(saved).IsEqualTo(("P1", @"back\, tea made"));
	}

	[Test]
	public async Task AnEditedOocPose_IsMarked_LikeAnyOther()
	{
		var cut = RenderOoc(Pose(type: "ooc", markup: "brb, making tea", edits: 2));
		await Assert.That(cut.FindAll(".story-row--ooc .story-edited").Count).IsEqualTo(1);
	}

	[Test]
	public async Task Cancel_OrNoChange_SendsNothing()
	{
		var calls = 0;
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.CanEdit, true).Add(x => x.OnEdit, _ => calls++));
		await cut.Find("button.story-edit-btn").ClickAsync();
		await cut.Find("textarea.story-editor-input").InputAsync("something else");
		await cut.Find("button.story-editor-cancel").ClickAsync();
		await cut.Find("button.story-edit-btn").ClickAsync();
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(calls).IsEqualTo(0);
	}

	[Test]
	public async Task SomeoneElsesPose_HasNoEdit()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()));
		await Assert.That(cut.FindAll("button.story-edit-btn").Count).IsEqualTo(0);
	}

	[Test]
	public async Task APoseEditedOnScreen_IsMarked_ForAMoment()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()));
		await Assert.That(cut.Find(".story-row").ClassList).DoesNotContain("story-row--just-edited");
		cut.Render(p => p.Add(x => x.Pose, Pose(markup: "leans on the crates, waiting.", edits: 2)));
		await Assert.That(cut.Find(".story-row").ClassList).Contains("story-row--just-edited");
		await Assert.That(cut.Find(".story-edited").TextContent.Trim()).IsEqualTo("edited");
	}

	[Test]
	public async Task WithAHandler_ThePortraitAndName_OpenTheCharacter()
	{
		string? opened = null;
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.OnCharacter, name => opened = name));
		await cut.Find("button.story-name").ClickAsync();
		await Assert.That(opened).IsEqualTo("Tomas Reyes");
		opened = null;
		await cut.Find("button.story-portrait-btn").ClickAsync();
		await Assert.That(opened).IsEqualTo("Tomas Reyes");
	}

	[Test]
	public async Task WithoutAHandler_TheNameLinksTheProfile()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()));
		await Assert.That(cut.Find("a.story-name").GetAttribute("href")).IsEqualTo("/character/Tomas%20Reyes");
	}

	[Test]
	public async Task OtherParticipants_AreMentionsInTheText()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(author: "Ilsa Varn", markup: "sets her lantern beside Tomas."))
			.Add(x => x.Mentions, [new StoryMentions.Target("Tomas Reyes", "#ffb454", false), new StoryMentions.Target("Ilsa Varn", null, true)]));
		var mention = cut.Find(".story-body a.mention");
		await Assert.That(mention.TextContent).IsEqualTo("Tomas");
		await Assert.That(cut.FindAll(".story-body a.mention").Count).IsEqualTo(1).Because("the author is not a mention in their own pose");
	}

	/// <summary>
	/// Edit shows the pose styled, colours and all, and saves it as decompose() writes it, so a save that changed
	/// only the words keeps them.
	/// </summary>
	[Test]
	public async Task Edit_ShowsThePoseStyled_AndSavesItDecomposed()
	{
		(string PoseId, string Text)? saved = null;
		var styled = MarkupText.Concat(
			MarkupText.Wrap(AnsiMarkup.Create(foreground: new AnsiColor.Standard(1, false)), "Tomas"),
			MarkupText.Plain(" leans on a stack of crates"));
		var pose = Pose() with { Content = styled.ToPlainText(), Markup = MarkupTextSerializer.Serialize(styled) };
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, pose).Add(x => x.CanEdit, true).Add(x => x.OnEdit, e => saved = e));

		await cut.Find("button.story-edit-btn").ClickAsync();
		await Assert.That(cut.Find("textarea.story-editor-input").GetAttribute("value")).IsEqualTo("Tomas leans on a stack of crates");
		await Assert.That(cut.Find(".story-editor .fi-overlay").InnerHtml).Contains("Tomas</span>")
			.Because("the layer over the field shows the name in its colour");

		await cut.Find("textarea.story-editor-input").InputAsync("Tomas leans on the crates.");
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(saved).IsEqualTo(("P1", "[ansi(r,Tomas)]%bleans on the crates."));
	}

	/// <summary>
	/// Softcode typed into the box would be posted as text; the Text | Softcode switch beside it says so, and switched,
	/// the pose goes as typed.
	/// </summary>
	[Test]
	public async Task SoftcodeTypedInTheBox_IsNoticed_AndCanBeSentAsSoftcode()
	{
		(string PoseId, string Text)? saved = null;
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.CanEdit, true).Add(x => x.OnEdit, e => saved = e));
		await cut.Find("button.story-edit-btn").ClickAsync();
		await Assert.That(cut.FindAll(".st .st-part")[0].GetAttribute("aria-checked")).IsEqualTo("true");
		await Assert.That(cut.FindAll(".st-part--hint").Count).IsEqualTo(0);

		await cut.Find("textarea.story-editor-input").InputAsync("[ansi(r,Tomas)] waves.");
		await Assert.That(cut.FindAll(".st .st-part")[1].GetAttribute("title")).Contains("[ansi(");
		await Assert.That(cut.FindAll(".st-part--hint").Count).IsEqualTo(1);
		await cut.FindAll(".st .st-part")[1].ClickAsync();
		await Assert.That(cut.FindAll(".st .st-part")[1].GetAttribute("aria-checked")).IsEqualTo("true");

		await Assert.That(cut.FindAll(".fi-overlay").Count).IsEqualTo(0).Because("a softcode box has no styled layer");
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(saved).IsEqualTo(("P1", "[ansi(r,Tomas)] waves."));
	}

	/// <summary>
	/// The layout is the type's presentation, not a tag: each draws its own shape, and every row names its type so a
	/// staff stylesheet can restyle one.
	/// </summary>
	[Test]
	[Arguments("prose", "story-row--prose", ".story-portrait-btn")]
	[Arguments("band", "story-row--band", ".kit-ooc")]
	[Arguments("message", "story-row--message", ".story-bubble")]
	[Arguments("aside", "story-row--aside", ".story-aside")]
	[Arguments("notice", "story-row--notice", ".story-notice-name")]
	public async Task EachPresentation_DrawsItsOwnLayout_AndCarriesTheType(string presentation, string rowClass, string part)
	{
		var type = new PoseTypeInfo("telepathy", "Telepathy", presentation, "", "", false, false, 30);
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(type: "telepathy")).Add(x => x.PoseType, type));
		var row = cut.Find(".story-row");
		await Assert.That(row.GetAttribute("data-pose-type")).IsEqualTo("telepathy");
		await Assert.That(row.ClassList).Contains(rowClass);
		await Assert.That(cut.FindAll(part).Count).IsEqualTo(1);
		await Assert.That(cut.Find(".story-body").TextContent).IsEqualTo("leans on a stack of crates");
	}

	[Test]
	[Arguments("aside")]
	[Arguments("notice")]
	[Arguments("message")]
	public async Task AsidesNoticesAndMessages_HaveNoPortrait(string presentation)
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(type: "x"))
			.Add(x => x.PoseType, new PoseTypeInfo("x", "X", presentation, "", "", false, false, 30)).Add(x => x.ImageUrl, "/t.jpg"));
		await Assert.That(cut.FindAll(".story-portrait-btn").Count).IsEqualTo(0);
		await Assert.That(cut.FindAll("img").Count).IsEqualTo(0);
	}

	/// <summary>The tone is a theme token on the row, the one tone() uses for that name; no tone writes none.</summary>
	[Test]
	[Arguments("muted", "--pose-tone: var(--text-dim);")]
	[Arguments("primary", "--pose-tone: var(--accent);")]
	[Arguments("warning", "--pose-tone: var(--warn);")]
	public async Task TheTone_IsACustomPropertyOnTheRow(string tone, string style)
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(type: "radio"))
			.Add(x => x.PoseType, new PoseTypeInfo("radio", "Radio", "message", tone, "radio", false, false, 30)));
		await Assert.That(cut.Find(".story-row").GetAttribute("style")).IsEqualTo(style);
		await Assert.That(cut.FindAll(".story-type-icon").Count).IsEqualTo(1);
	}

	[Test]
	public async Task AnUntonedType_LeavesTheThemesColours()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()).Add(x => x.PoseType, new PoseTypeInfo("ic", "In character", "prose", "", "", false, false, 0)));
		await Assert.That(cut.Find(".story-row").GetAttribute("style")).IsNull();
	}

	/// <summary>A pose of a type the catalogue does not list, ooc included, is prose: no tag makes a band any more.</summary>
	[Test]
	public async Task AnOocPose_OnAGameWithNoOocType_IsProse()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(type: "ooc", tags: ["ooc"], markup: "Tomas Reyes: brb")));
		await Assert.That(cut.FindAll(".kit-ooc").Count).IsEqualTo(0);
		await Assert.That(cut.Find(".story-row").ClassList).Contains("story-row--prose");
		await Assert.That(cut.Find(".story-row").GetAttribute("data-pose-type")).IsEqualTo("ooc");
		await Assert.That(cut.Find(".story-body").TextContent).IsEqualTo("Tomas Reyes: brb").Because("only a band drops the name");
	}

	/// <summary>Another type drawn as a band names itself on the tile, and drops the speaker's name as the OOC band does.</summary>
	[Test]
	public async Task ABandOfAnotherType_NamesItsTypeOnTheTile()
	{
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(author: "Wren Halloway", type: "meta", markup: "Wren Halloway: next week?"))
			.Add(x => x.PoseType, new PoseTypeInfo("meta", "Meta", "band", "info", "", false, false, 30)));
		await Assert.That(cut.Find(".kit-ooc-tag").TextContent).IsEqualTo("Meta");
		await Assert.That(cut.Find(".story-row").ClassList).DoesNotContain("story-row--ooc");
		await Assert.That(cut.Find(".kit-ooc-text").TextContent).IsEqualTo("next week?");
	}

	[Test]
	public async Task AMessage_IsHeadedByTheNameAndFrequency_AndTheReadersOwnSitsRight()
	{
		using var culture = CultureScope.For("en");
		var radio = new PoseTypeInfo("radio", "Radio", "message", "info", "radio", false, false, 30);
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(author: "Wren Halloway", type: "radio", markup: "Copy that.",
				meta: new Dictionary<string, string> { ["frequency"] = "104.5" }))
			.Add(x => x.PoseType, radio).Add(x => x.Mine, true));
		await Assert.That(cut.Find(".story-bubble-from").TextContent).IsEqualTo("Wren Halloway on 104.5");
		await Assert.That(cut.Find(".story-row").ClassList).Contains("story-row--mine");

		var other = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(author: "Tomas Reyes", type: "radio", markup: "Go ahead.")).Add(x => x.PoseType, radio));
		await Assert.That(other.Find(".story-bubble-from").TextContent).IsEqualTo("Tomas Reyes").Because("no frequency recorded, just the name");
		await Assert.That(other.Find(".story-row").ClassList).DoesNotContain("story-row--mine");
	}

	/// <summary>Editing works in every layout: the Edit opens the box in the text's place and saves the whole text.</summary>
	[Test]
	[Arguments("band")]
	[Arguments("message")]
	[Arguments("aside")]
	[Arguments("notice")]
	public async Task YourOwnPose_HasEdit_InEveryPresentation(string presentation)
	{
		(string PoseId, string Text)? saved = null;
		var cut = Render<StoryPose>(p => p.Add(x => x.Pose, Pose(type: "x", markup: "waves")).Add(x => x.CanEdit, true)
			.Add(x => x.PoseType, new PoseTypeInfo("x", "X", presentation, "", "", false, false, 30)).Add(x => x.OnEdit, e => saved = e));
		await cut.Find("button.story-edit-btn").ClickAsync();
		await Assert.That(cut.FindAll(".story-body").Count).IsEqualTo(0);
		await cut.Find("textarea.story-editor-input").InputAsync("waves again");
		await cut.Find("button.story-editor-save").ClickAsync();
		await Assert.That(saved).IsEqualTo(("P1", "waves again"));
		await Assert.That(cut.Find(".story-row").GetAttribute("data-pose-type")).IsEqualTo("x");
	}

	private sealed class ToggleHandler(Func<string, string> answer) : HttpMessageHandler
	{
		public List<string> Bodies { get; } = [];

		protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
			Bodies.Add(body);
			return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
			{
				Content = new StringContent(answer(body), System.Text.Encoding.UTF8, "application/json")
			};
		}
	}

	private static readonly PoseAction Star = new("favourite", "Favourite this pose", "Take this pose out of your favourites",
		"star", "star_border", "http/highlights/scene", "http/highlights/toggle");

	private (PoseActionStates Actions, PoseActionState Star, ToggleHandler Handler) Actions(bool may = true, bool own = false,
		string[]? ids = null, Func<string, string>? answer = null)
	{
		var handler = new ToggleHandler(answer ?? (body => body.Contains("\"on\":true")
			? """{"ok":true,"message":"","on":true}"""
			: """{"ok":true,"message":"","on":false}"""));
		var factory = NSubstitute.Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") });
		var service = new SharpMUSH.Client.Services.PoseActionsService(factory);
		var star = new PoseActionState(service, Star, new SharpMUSH.Client.Services.PoseActionsService.SceneState(may, own, ids ?? []));
		return (new PoseActionStates([star]), star, handler);
	}

	private IRenderedComponent<CascadingValue<PoseActionStates>> RenderWith(PoseActionStates actions, ScenePoseView pose, bool mine = false) =>
		Render<CascadingValue<PoseActionStates>>(p => p
			.Add(x => x.Value, actions)
			.Add(x => x.IsFixed, false)
			.AddChildContent<StoryPose>(story => story.Add(x => x.Pose, pose).Add(x => x.Mine, mine)));

	[Test]
	public async Task APoseAction_IsAButton_ThatTurnsItOnAndOff_WithTheActionsOwnLabels()
	{
		var (actions, star, handler) = Actions();
		var cut = RenderWith(actions, Pose());

		var button = cut.Find(".story-action[data-action=favourite]");
		await Assert.That(button.GetAttribute("aria-pressed")).IsEqualTo("false");
		await Assert.That(button.GetAttribute("aria-label")).IsEqualTo("Favourite this pose");

		await button.ClickAsync();
		await Assert.That(star.IsOn("P1")).IsTrue();
		button = cut.Find(".story-action");
		await Assert.That(button.GetAttribute("aria-pressed")).IsEqualTo("true");
		await Assert.That(button.GetAttribute("aria-label")).IsEqualTo("Take this pose out of your favourites");
		await Assert.That(handler.Bodies[0]).IsEqualTo("""{"pose":"P1","on":true}""");

		await cut.Find(".story-action").ClickAsync();
		await Assert.That(star.IsOn("P1")).IsFalse();
		await Assert.That(handler.Bodies[1]).IsEqualTo("""{"pose":"P1","on":false}""");
	}

	[Test]
	public async Task NoButton_WithoutActions_ForAViewerWhoMayNot_OnTheirOwnPose_OrADeletedOne()
	{
		var none = Render<StoryPose>(p => p.Add(x => x.Pose, Pose()));
		await Assert.That(none.FindAll(".story-action")).IsEmpty().Because("a game whose packages add no pose actions has no buttons");

		await Assert.That(RenderWith(Actions(may: false).Actions, Pose()).FindAll(".story-action")).IsEmpty();
		await Assert.That(RenderWith(Actions().Actions, Pose(), mine: true).FindAll(".story-action")).IsEmpty()
			.Because("this action is for other players' poses");
		await Assert.That(RenderWith(Actions(own: true).Actions, Pose(), mine: true).FindAll(".story-action").Count).IsEqualTo(1)
			.Because("this action is offered on the viewer's own poses too");
		await Assert.That(RenderWith(Actions().Actions, Pose(deleted: true)).FindAll(".story-action")).IsEmpty();
		await Assert.That(RenderWith(Actions(ids: ["P1"]).Actions, Pose(deleted: true)).FindAll(".story-action").Count).IsEqualTo(1)
			.Because("a button already on stays, so it can be turned off");
	}

	[Test]
	public async Task ARefusedPress_LeavesTheButtonAsItWas_AndSaysWhy()
	{
		var (actions, star, _) = Actions(answer: _ => """{"ok":false,"errors":{"_global":"Pose P1 was deleted."}}""");
		var cut = RenderWith(actions, Pose());

		await cut.Find(".story-action").ClickAsync();

		await Assert.That(star.IsOn("P1")).IsFalse();
		await Assert.That(actions.Refusal).IsEqualTo("Pose P1 was deleted.");
	}

	[Test]
	public async Task WithPortraitsNamesAndTimesLeftOut_APoseIsItsText_AndAScreenReaderStillHearsWhoWroteIt()
	{
		var cut = Render<CascadingValue<StoryDisplay>>(p => p
			.Add(x => x.Value, new StoryDisplay(Portraits: false, Names: false, Times: false))
			.AddChildContent<StoryPose>(pose => pose.Add(x => x.Pose, Pose()).Add(x => x.ImageUrl, "/api/wiki-assets/t/tomas.jpg")));

		await Assert.That(cut.FindAll("img.story-portrait")).IsEmpty();
		await Assert.That(cut.FindAll(".story-portrait-btn")).IsEmpty();
		await Assert.That(cut.FindAll(".story-name")).IsEmpty();
		await Assert.That(cut.FindAll(".story-time")).IsEmpty();
		await Assert.That(cut.Find(".story-head .visually-hidden").TextContent).IsEqualTo("Tomas Reyes");
		await Assert.That(cut.Find(".story-body").TextContent).IsEqualTo("leans on a stack of crates");
	}

	[Test]
	public async Task EachChoice_LeavesOutOnlyItsOwnPart()
	{
		IRenderedComponent<CascadingValue<StoryDisplay>> With(StoryDisplay display) => Render<CascadingValue<StoryDisplay>>(p => p
			.Add(x => x.Value, display)
			.AddChildContent<StoryPose>(pose => pose.Add(x => x.Pose, Pose()).Add(x => x.ImageUrl, "/api/wiki-assets/t/tomas.jpg")));

		var noPortrait = With(new StoryDisplay(false, true, true));
		await Assert.That(noPortrait.FindAll("img.story-portrait")).IsEmpty();
		await Assert.That(noPortrait.Find(".story-name").TextContent).IsEqualTo("Tomas Reyes");
		await Assert.That(noPortrait.FindAll(".story-time").Count).IsEqualTo(1);

		var noTime = With(new StoryDisplay(true, true, false));
		await Assert.That(noTime.FindAll("img.story-portrait").Count).IsEqualTo(1);
		await Assert.That(noTime.FindAll(".story-time")).IsEmpty();
	}

	[Test]
	public async Task TheReadersTextSize_ScalesEveryPresentation_AndKeepsTheTypesTone()
	{
		IRenderedComponent<CascadingValue<StoryDisplay>> With(int size, ScenePoseView pose, PoseTypeInfo? type = null) =>
			Render<CascadingValue<StoryDisplay>>(p => p
				.Add(x => x.Value, StoryDisplay.All with { TextSize = size })
				.AddChildContent<StoryPose>(row => row.Add(x => x.Pose, pose).Add(x => x.PoseType, type)));

		await Assert.That(With(100, Pose()).Find(".story-row").GetAttribute("style")).IsNull()
			.Because("the theme's size needs no property");
		await Assert.That(With(90, Pose()).Find(".story-row").GetAttribute("style")).IsEqualTo("--story-text-scale: 0.9;");
		var band = With(150, Pose(type: "ooc"), Ooc).Find(".story-row").GetAttribute("style") ?? "";
		await Assert.That(band).Contains("--pose-tone:").And.Contains("--story-text-scale: 1.5;");
	}

	[Test]
	public async Task ATextSizeOutsideTheRange_IsKeptWithinIt()
	{
		await Assert.That((StoryDisplay.All with { TextSize = 400 }).TextSize).IsEqualTo(150);
		await Assert.That((StoryDisplay.All with { TextSize = 10 }).TextSize).IsEqualTo(80);
		await Assert.That(StoryDisplay.TextSizeChoices(120)).IsEquivalentTo(new[] { 80, 90, 100, 110, 120, 125, 150 },
			TUnit.Assertions.Enums.CollectionOrdering.Matching).Because("a size set as a raw value is offered in its place");
		await Assert.That(StoryDisplay.LargerTextSize(100)).IsEqualTo(110);
		await Assert.That(StoryDisplay.SmallerTextSize(100)).IsEqualTo(90);
		await Assert.That(StoryDisplay.LargerTextSize(120)).IsEqualTo(125).Because("a raw size steps to the next size offered");
		await Assert.That(StoryDisplay.SmallerTextSize(120)).IsEqualTo(110);
		await Assert.That(StoryDisplay.LargerTextSize(150)).IsEqualTo(150).Because("the largest stays");
		await Assert.That(StoryDisplay.SmallerTextSize(80)).IsEqualTo(80).Because("the smallest stays");
	}

	[Test]
	public async Task ABand_KeepsItsTileAndName_WithTheTimeLeftOut()
	{
		var cut = Render<CascadingValue<StoryDisplay>>(p => p
			.Add(x => x.Value, new StoryDisplay(false, false, false))
			.AddChildContent<StoryPose>(pose => pose.Add(x => x.Pose, Pose(type: "ooc")).Add(x => x.PoseType, Ooc)));

		await Assert.That(cut.Find(".kit-ooc-name").TextContent).IsEqualTo("Tomas Reyes");
		await Assert.That(cut.FindAll(".kit-ooc-time")).IsEmpty();
	}
}
