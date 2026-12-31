using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Tests.Integration;

/// <summary>
/// The routes the portal's Boards page reads and posts to, on the HTTP handler, called the way the
/// portal calls them: the schema, the data and the sidebar for an address, and the act action.
/// </summary>
public partial class BBoardsIntegrationTests
{
	private async Task<string> Objid(TestIsolationHelpers.TestPlayer player) => await God($"think [objid(#{player.DbRef.Number})]");

	private async Task<JsonElement> Http(string method, string path, string body, TestIsolationHelpers.TestPlayer? viewer)
	{
		var dispatcher = WebAppFactoryArg.Services.GetRequiredService<IHttpHandlerCommandDispatcher>();
		DBRef? who = viewer is null ? null : DBRef.Parse(await Objid(viewer));
		var response = (await dispatcher.DispatchAsync(method, path, body, [], IHttpHandlerCommandDispatcher.UnknownAddress, who))
			.Expect<HttpHandlerResult>();
		await Assert.That(response.Status).IsEqualTo(200).Because(response.Body);
		await Assert.That(response.ContentType).StartsWith("application/json").Because(response.Body);
		await WebAppFactoryArg.QueueBarrierAsync();
		return JsonDocument.Parse(response.Body).RootElement.Clone();
	}

	private async Task<JsonElement> Act(TestIsolationHelpers.TestPlayer viewer, object body) =>
		await Http("POST", "/boards/act", JsonSerializer.Serialize(body), viewer);

	/// <summary>The rows of data field <paramref name="field"/>.</summary>
	private static JsonElement[] Rows(JsonElement data, string field) =>
		data.GetProperty("fields").GetProperty(field).GetProperty("value").EnumerateArray().ToArray();

	private static string Field(JsonElement row, string name) =>
		row.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ToString() : string.Empty;

	/// <summary>Every element of every section of a schema, as one list.</summary>
	private static JsonElement[] Elements(JsonElement schema) =>
		schema.GetProperty("pages")[0].GetProperty("sections").EnumerateArray()
			.SelectMany(s => s.GetProperty("elements").EnumerateArray()).ToArray();

	/// <summary>The number path of top-level board <paramref name="name"/>, from the index page as the viewer sees it.</summary>
	private async Task<(string Path, string Key)> BoardRow(TestIsolationHelpers.TestPlayer viewer, string name)
	{
		var index = await Http("GET", "/boards/data?at=", "", viewer);
		var row = Rows(index, "boards").Single(r => Field(r, "name") == name);
		return (Field(row, "path"), Field(row, "key"));
	}

	/// <summary>
	/// A reader the board's post lock keeps out is told why on the board's page and gets the reason, not a
	/// form, on the new-post page for that board; a refused post through the act action says it too.
	/// </summary>
	[Test]
	public async Task ThePortalSaysWhyAReaderMayNotPost()
	{
		var admin = await Player("BbwWhyA", "bboard-admin");
		var mira = await Player("BbwWhyM");
		var board = await Board(admin, "BbwWhy");
		await As(admin, $"+bblock {board}/post=role^approved");
		var (path, key) = await BoardRow(mira, board);
		var reason = $"Permission denied. Posting on {path} {board} needs the approved role.";

		var page = Elements(await Http("GET", $"/boards/schema?at={path}", "", mira));
		await Assert.That(page.Select(e => Field(e, "value"))).Contains(reason);
		await Assert.That(page.Select(e => Field(e, "label"))).DoesNotContain("New post");

		var form = await Http("GET", $"/boards/schema?at=new&board={path}", "", mira);
		await Assert.That(Field(form, "kind")).IsEqualTo("view");
		await Assert.That(Elements(form).Select(e => Field(e, "value"))).Contains(reason);

		var refused = await Act(mira, new { op = "post", board = key, title = "Nope", text = "No.", format = "md" });
		await Assert.That(refused.ToString()).Contains(reason);
	}

	/// <summary>
	/// The portal follows a category's locks as the commands do, and lets board admins, and nobody else, change those
	/// locks on a page of their own.
	/// </summary>
	[Test]
	public async Task ThePortalShowsAndChangesACategorysLocks()
	{
		var admin = await Player("BbwCatA", "bboard-admin");
		var mira = await Player("BbwCatM");
		var board = await Board(admin, "BbwCat");
		var category = TestIsolationHelpers.GenerateUniqueName("BbwHead");
		await As(admin, $"+bbcategory/create {category}");
		await As(admin, $"+bbcategory {board}={category}");
		var (path, key) = await BoardRow(mira, board);

		await Assert.That((await Http("GET", $"/boards/schema?at={path}", "", mira)).ToString()).DoesNotContain(category)
			.Because("a category only heads the lists of boards; it is no part of a board's path");

		static string[] Links(JsonElement nav) => nav.GetProperty("groups").EnumerateArray()
			.SelectMany(g => g.GetProperty("items").EnumerateArray()).Select(i => Field(i, "path")).ToArray();
		await Assert.That(Links(await Http("GET", "/boards/nav", "", admin))).Contains("/apps/boards/categories");
		await Assert.That(Links(await Http("GET", "/boards/nav", "", mira))).DoesNotContain("/apps/boards/categories");

		JsonElement Row(JsonElement data) => Rows(data, "categories").Single(r => Field(r, "name") == category);
		var row = Row(await Http("GET", "/boards/data?at=categories", "", admin));
		await Assert.That(Field(row, "boards")).IsEqualTo("1");
		await Assert.That(Field(row, "post")).IsEqualTo("(not set)");
		var categoryKey = Field(row, "key");
		var page = $"categories/{categoryKey}";
		await Assert.That((await Http("GET", "/boards/data?at=categories", "", mira)).ToString()).DoesNotContain(category);
		await Assert.That((await Http("GET", $"/boards/schema?at={page}", "", mira)).ToString())
			.Contains("Only board admins can see this page.").And.DoesNotContain(category);
		var refused = await Act(mira, new { op = "categorylocks", category = categoryKey, lock_post = "#true" });
		await Assert.That(refused.ToString()).Contains("Only board admins may do that.");

		var bad = await Act(admin, new { op = "categorylocks", category = categoryKey, lock_post = "role^^&" });
		await Assert.That(bad.GetProperty("errors").GetProperty("lock_post").GetString()).Contains("didn't take");
		var saved = await Act(admin, new
		{
			op = "categorylocks",
			category = categoryKey,
			lock_read = "",
			lock_post = "role^approved",
			lock_comment = "role^approved",
			lock_moderate = ""
		});
		await Assert.That(saved.GetProperty("ok").GetBoolean()).IsTrue().Because(saved.ToString());
		await Assert.That(saved.GetProperty("message").GetString()).IsEqualTo($"Category {category}: post and comment locks saved.");
		var form = Elements(saved.GetProperty("schema"));
		await Assert.That(Field(form.Single(e => Field(e, "key") == "lock_post"), "default")).IsEqualTo("ROLE^approved");
		await Assert.That(form.Select(e => Field(e, "value"))).Contains($"- [{path} {board}](/apps/boards/{path})");
		await Assert.That(await As(mira, $"+bbpost {board}/Nope=No.")).Contains("needs the approved role.");
		await Assert.That(Elements(await Http("GET", $"/boards/schema?at={path}", "", mira)).Select(e => Field(e, "value")))
			.Contains($"Permission denied. Posting on {path} {board} needs the approved role.");

		var cleared = await Act(admin, new { op = "categorylocks", category = categoryKey, lock_post = "" });
		await Assert.That(cleared.GetProperty("message").GetString()).IsEqualTo($"Category {category}: post lock saved.");
		row = Row(await Http("GET", "/boards/data?at=categories", "", admin));
		await Assert.That(Field(row, "post")).IsEqualTo("(not set)");
		await Assert.That(Field(row, "comment")).IsEqualTo("ROLE^approved").Because("a lock that is not posted stays");

		var notLetters = await Act(admin, new { op = "categorylocks", category = categoryKey, prefix = "W1" });
		await Assert.That(notLetters.GetProperty("errors").GetProperty("prefix").GetString()).Contains("A prefix is 1 to 8 letters");
		var prefixed = await Act(admin, new { op = "categorylocks", category = categoryKey, prefix = "Bbwcat" });
		await Assert.That(prefixed.GetProperty("message").GetString()).IsEqualTo($"Category {category}: prefix saved.");
		await Assert.That((await BoardRow(mira, board)).Path).IsEqualTo("Bbwcat1");
		await Assert.That((await Http("GET", "/boards/schema?at=bbwcat1", "", mira)).ToString()).Contains(board);
		await Assert.That(Links(await Http("GET", "/boards/nav", "", mira))).Contains("/apps/boards/Bbwcat1");
		await Assert.That(Field(Row(await Http("GET", "/boards/data?at=categories", "", admin)), "prefix")).IsEqualTo("Bbwcat");
		await Act(admin, new { op = "categorylocks", category = categoryKey, prefix = "" });
		await Assert.That((await BoardRow(mira, board)).Path).IsEqualTo(path);

		var ownedBoard = await Board(admin, "BbwOwned");
		var boards = (await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("bboards"))
			.Single(o => o.Ref == "bboards").Objid;
		await God($"@trigger/inline/spoof/args {boards}/INC`API`CATEGORY=board,{(await BoardRow(admin, ownedBoard)).Key},owner,{category},name,{category}");
		var namesakes = Rows(await Http("GET", "/boards/data?at=categories", "", admin), "categories")
			.Where(r => Field(r, "name") == category).Select(r => Field(r, "key")).ToArray();
		await Assert.That(namesakes.Length).IsEqualTo(2).Because("another package may make a category with a name staff already use");
		await Act(admin, new { op = "categorylocks", category = namesakes.Single(k => k != categoryKey), lock_post = "role^approved" });
		var locks = Rows(await Http("GET", "/boards/data?at=categories", "", admin), "categories").ToDictionary(r => Field(r, "key"), r => Field(r, "post"));
		await Assert.That(locks[categoryKey]).IsEqualTo("(not set)").Because("the lock goes on the category whose page was sent");
		await Assert.That(locks[namesakes.Single(k => k != categoryKey)]).IsEqualTo("ROLE^approved");

		await Act(admin, new { op = "categorylocks", category = categoryKey, lock_read = "role^approved" });
		await Assert.That(Rows(await Http("GET", "/boards/data?at=", "", mira), "boards").Select(r => Field(r, "name"))).DoesNotContain(board);
		await Assert.That((await Act(mira, new { op = "post", board = key, title = "Nope", text = "No.", format = "md" })).GetProperty("ok").GetBoolean()).IsFalse();
		await Assert.That((await Http("GET", $"/boards/schema?at={path}", "", mira)).ToString()).DoesNotContain(board);
	}

	/// <summary>
	/// Each page that lists boards makes about the same number of function calls for every board, however many there are,
	/// so a game can have a hundred before one reaches the limit on them.
	/// </summary>
	[Test]
	public async Task ABoardAddsFewFunctionCallsToThePagesThatListBoards()
	{
		var admin = await Player("BbwCostA", "bboard-admin");
		var mira = await Player("BbwCostM");
		var viewer = await Objid(mira);
		var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("bboards");
		var boards = objects.Single(o => o.Ref == "bboards").Objid;
		var store = objects.Single(o => o.Ref == "store").Objid;
		var pages = new Dictionary<string, string>
		{
			["the portal's boards"] = $"u({boards}/WEB`DATA`INDEX,{viewer})",
			["the portal's What's new"] = $"u({boards}/WEB`DATA`UNREAD,{viewer})",
			["the portal's sidebar"] = $"u({boards}/WEB`NAV,{viewer})",
			["the portal's new post"] = $"u({boards}/WEB`SCHEMA`NEW,{viewer},)",
			["+bbread"] = $"u({boards}/FUN`SCREEN`INDEX,{viewer})",
			["+bbread/all"] = $"u({boards}/FUN`SCREEN`TREE,{store},{viewer},,all)",
			["+bbscan"] = $"iter(u({boards}/FUN`SCAN`BOARDS,{store},{viewer}),u({boards}/FUN`SCAN`LINE,%i0,{viewer}))"
		};
		async Task<Dictionary<string, int>> Calls()
		{
			var calls = new Dictionary<string, int>();
			foreach (var (page, code) in pages)
				calls[page] = int.Parse((await God($"think [null({code})]%?")).Split(' ')[0]);
			return calls;
		}

		var category = TestIsolationHelpers.GenerateUniqueName("BbwCost");
		await As(admin, $"+bbcategory/create {category}");
		// A new character may post on none of the starting boards, and the new post page then shows why instead of its form.
		await As(admin, $"+bbcategory {await Board(admin, "BbwCost")}={category}");
		await Assert.That(await God($"think [u({boards}/WEB`SCHEMA`NEW,{viewer},)]")).DoesNotContain("There is no board you may post on.");
		// Other tests make boards at the same time, so the boards that came are counted, not only this test's six.
		async Task<int> Boards() => int.Parse(await God($"think words(u({boards}/FUN`STORE`VISIBLEBOARDS,{store},{viewer},1))"));
		var boardsBefore = await Boards();
		var before = await Calls();
		for (var i = 0; i < 6; i++)
		{
			var board = await Board(admin, "BbwCost");
			await As(admin, $"+bbcategory {board}={category}");
			await As(admin, $"+bbpost {board}/News=Something new.");
		}
		var after = await Calls();
		var added = await Boards() - boardsBefore;
		foreach (var page in pages.Keys)
			await Assert.That((after[page] - before[page]) / added).IsBetween(1, 220).Because($"{page} went from {before[page]} to {after[page]} calls");
	}

	/// <summary>The kept order of boards is worked out again when a board moves to another category or is made.</summary>
	[Test]
	public async Task TheOrderOfBoardsFollowsEachChange()
	{
		var admin = await Player("BbwOrdA", "bboard-admin");
		var objects = await WebAppFactoryArg.Services.GetRequiredService<IPackageRegistryService>().GetPackageObjectsAsync("bboards");
		var boards = objects.Single(o => o.Ref == "bboards").Objid;
		var store = objects.Single(o => o.Ref == "store").Objid;
		var first = TestIsolationHelpers.GenerateUniqueName("BbwOrdOne");
		var second = TestIsolationHelpers.GenerateUniqueName("BbwOrdTwo");
		await As(admin, $"+bbcategory/create {first}");
		await As(admin, $"+bbcategory/create {second}");
		async Task<string[]> Order() =>
			(await God($"think [iter(u({boards}/FUN`STORE`BOARDS,{store}),if(strmatch(name(%i0),BbwOrd*),name(%i0)))]")).Split(' ', StringSplitOptions.RemoveEmptyEntries);

		var a = await Board(admin, "BbwOrdA");
		await As(admin, $"+bbcategory {a}={first}");
		var b = await Board(admin, "BbwOrdB");
		await As(admin, $"+bbcategory {b}={second}");
		await Assert.That(await Order()).IsEquivalentTo(new[] { a, b }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		await As(admin, $"+bbcategory {a}={second}");
		await As(admin, $"+bbcategory {b}={first}");
		await Assert.That(await Order()).IsEquivalentTo(new[] { b, a }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
		var c = await Board(admin, "BbwOrdC");
		await As(admin, $"+bbcategory {c}={first}");
		await Assert.That(await Order()).IsEquivalentTo(new[] { b, c, a }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
	}

	/// <summary>+bbread/all says what a player may do on each board, also when only one board of a category has a lock of its own.</summary>
	[Test]
	public async Task TheListOfAllBoardsSaysWhatEachBoardAllows()
	{
		var admin = await Player("BbwMayA", "bboard-admin");
		var mira = await Player("BbwMayM");
		var category = TestIsolationHelpers.GenerateUniqueName("BbwMay");
		await As(admin, $"+bbcategory/create {category}");
		var names = new List<string>();
		foreach (var prefix in new[] { "BbwMayOne", "BbwMayTwo", "BbwMayThree" })
		{
			names.Add(await Board(admin, prefix));
			await As(admin, $"+bbcategory {names[^1]}={category}");
		}
		await As(admin, $"+bblock {names[1]}/post=role^approved");
		async Task<string> Line(string board) => (await As(mira, "+bbread/all")).Split('\n').Single(l => l.Contains(board));
		await Assert.That(await Line(names[0])).Contains("post, comment");
		await Assert.That(await Line(names[1])).DoesNotContain("post").And.Contains("comment");
		await Assert.That(await Line(names[2])).Contains("post, comment");
		await As(admin, $"+bbcategory/lock {category}/post=role^approved");
		await Assert.That(await Line(names[0])).DoesNotContain("post").And.Contains("comment");
	}

	[Test]
	public async Task ThePortalPostsCommentsAndRepliesAndReadsThemBackAsConversations()
	{
		await EnsureInstalledAsync("bboards-app");
		var app = (await WebAppFactoryArg.Services.GetRequiredService<IApplicationRegistryService>().GetApplicationAsync("boards"))
			.Expect<SharpMUSH.Library.Models.Portal.Applications.RegisteredApplication>();
		await Assert.That(app.SchemaUrl).IsEqualTo("http/boards/schema?at={path}");
		await Assert.That(app.NavUrl).IsEqualTo("http/boards/nav");
		var admin = await Player("BbwAdm", "bboard-admin");
		var mira = await Player("BbwMira");
		var board = await Board(admin, "BbwTalk");
		var (path, key) = await BoardRow(mira, board);

		var paths = Rows(await Http("GET", "/boards/data?at=", "", admin), "boards").Select(r => Field(r, "path")).ToArray();
		await Assert.That(paths.Distinct().Count()).IsEqualTo(paths.Length).Because(string.Join(" ", paths));
		await Assert.That(paths).DoesNotContain("0");

		var indexSchema = await Http("GET", "/boards/schema?at=", "", mira);
		await Assert.That(indexSchema.GetProperty("title").GetString()).IsEqualTo("Boards");
		var nav = await Http("GET", "/boards/nav", "", mira);
		var navLabels = nav.GetProperty("groups").EnumerateArray()
			.SelectMany(g => g.GetProperty("items").EnumerateArray()).Select(i => Field(i, "label")).ToArray();
		await Assert.That(navLabels).Contains("What's new").And.Contains($"{path} {board}");

		var posted = await Act(mira, new { op = "post", board = key, title = "From the web", text = "Hello [add(1,2)] 50%", format = "md" });
		await Assert.That(posted.GetProperty("ok").GetBoolean()).IsTrue().Because(posted.ToString());
		var postUrl = posted.GetProperty("redirect").GetString()!;
		await Assert.That(postUrl).StartsWith($"/apps/boards/{path}/");
		var postPath = postUrl["/apps/boards/".Length..];
		var adminRow = Rows(await Http("GET", "/boards/data?at=", "", admin), "boards").Single(r => Field(r, "name") == board);
		await Assert.That(Field(adminRow, "new")).IsEqualTo("1 new");
		var unread = Rows(await Http("GET", "/boards/data?at=unread", "", admin), "boards");
		await Assert.That(unread.Select(r => Field(r, "name"))).Contains(board)
			.Because("the unread page lists the boards with something new and nothing empty between them");
		await Assert.That(await As(admin, $"+bbread {postPath}")).Contains("Hello [add(1,2)] 50%")
			.Because("a post from the portal is the same post +bbread shows, never evaluated");

		var thread = await Http("GET", $"/boards/schema?at={postPath}", "", mira);
		var buttons = Elements(thread).Where(e => Field(e, "kind") == "button").ToArray();
		var follow = buttons.First(b => Field(b, "label") == "Follow").GetProperty("values");
		var postKey = Field(follow, "post");

		var commented = await Act(admin, new { op = "comment", post = postKey, text = "First comment", format = "md", at = postPath });
		await Assert.That(commented.GetProperty("ok").GetBoolean()).IsTrue().Because(commented.ToString());
		await Assert.That(commented.GetProperty("data").ToString()).Contains("First comment")
			.Because("a comment answers with the page drawn again");
		await Act(admin, new { op = "comment", post = postKey, text = "Second comment", format = "md", at = postPath });

		var data = await Http("GET", $"/boards/data?at={postPath}", "", mira);
		var rows = Rows(data, "comments");
		await Assert.That(Field(rows[0], "author")).IsEqualTo($"[1] {admin.Name}");
		await Assert.That(Field(rows[0], "unread")).IsEqualTo("True").Because("mira has not read it");
		await Assert.That(rows[0].GetProperty("links")[0].GetProperty("href").GetString())
			.IsEqualTo($"/apps/boards/{postPath}/1");

		var conv = await Http("GET", $"/boards/schema?at={postPath}/1", "", mira);
		var reply = Elements(conv).Single(e => Field(e, "label") == "Post reply").GetProperty("values");
		var replied = await Act(mira, new { op = "reply", post = Field(reply, "post"), comment = Field(reply, "comment"), text = "An answer", format = "md", at = $"{postPath}/1" });
		await Assert.That(replied.GetProperty("ok").GetBoolean()).IsTrue().Because(replied.ToString());

		rows = Rows(await Http("GET", $"/boards/data?at={postPath}", "", mira), "comments");
		await Assert.That(rows.Select(r => Field(r, "body")).ToArray())
			.IsEquivalentTo(new[] { "First comment", "An answer", "Second comment" }, TUnit.Assertions.Enums.CollectionOrdering.Matching)
			.Because("a reply sits under the comment it answers");
		await Assert.That(Field(rows[1], "group")).IsEqualTo(Field(rows[0], "group"));
		await Assert.That(Field(rows[1], "reply_to")).IsEmpty().Because("it answers the top of its own conversation");
		await Assert.That(Field(rows[2], "group")).IsNotEqualTo(Field(rows[0], "group"));
		await Assert.That(Field(rows[0], "unread")).IsEqualTo("False").Because("reading the last page marked the post read");

		var empty = await Act(mira, new { op = "comment", post = postKey, text = "  ", format = "md", at = postPath });
		await Assert.That(empty.GetProperty("ok").GetBoolean()).IsFalse();
		await Assert.That(empty.GetProperty("errors").GetProperty("text").GetString()).IsEqualTo("Write something first.");
		var bogus = await Act(mira, new { op = "explode" });
		await Assert.That(bogus.GetProperty("errors").GetProperty("_global").GetString()).IsEqualTo("There is no explode action.");
	}

	[Test]
	public async Task AMushCommentKeepsItsColourAndTheReadLockHidesTheBoard()
	{
		var admin = await Player("BbwAdm", "bboard-admin");
		var mira = await Player("BbwMira");
		var board = await Board(admin, "BbwInk");
		var post = await Post(admin, board, "Colour", "Plain text.");
		await As(admin, $"+bbcomment/mush {post}=[ansi(r,Red)] words");

		var rows = Rows(await Http("GET", $"/boards/data?at={post}", "", mira), "comments");
		await Assert.That(Field(rows[0], "format")).IsEqualTo("mstring");
		var markup = MarkupString.MarkupTextSerializer.Deserialize(Field(rows[0], "body"));
		await Assert.That(markup.ToPlainText()).IsEqualTo("Red words");
		await Assert.That(markup.Render(MarkupString.MarkupFormat.Ansi)).Contains("\e[").Because("the colour survives the JSON");

		var mine = await Post(mira, board, "Mine", "plain");
		await As(mira, $"+bbedit/all/mush {mine}=\\[ansi(g,Green)\\] by \\[name(me)\\]");
		var text = Elements(await Http("GET", $"/boards/schema?at={mine}&edit=1", "", admin)).Single(e => Field(e, "key") == "text");
		await Assert.That(Field(text, "default")).IsEmpty()
			.Because("someone else's SharpMUSH text is not copied into a moderator's form, where saving would run it as them");
		await Assert.That(Field(text, "help")).Contains("Someone else wrote this");
		text = Elements(await Http("GET", $"/boards/schema?at={mine}&edit=1", "", mira)).Single(e => Field(e, "key") == "text");
		await Assert.That(Field(text, "default")).IsEqualTo(@"\[ansi\(g\,Green\)\] by \[name\(me\)\]")
			.Because("typed text was evaluated as it was typed, so the form holds code that gives the same text back");

		await As(admin, $"+bblock {board}/read=#false");
		var index = await Http("GET", "/boards/data?at=", "", mira);
		await Assert.That(Rows(index, "boards").Any(r => Field(r, "name") == board)).IsFalse();
		var refused = await Act(mira, new { op = "comment", post = Field(Rows(await Http("GET", $"/boards/data?at={post}", "", admin), "comments")[0].GetProperty("actions")[0].GetProperty("values"), "post"), text = "sneaky", format = "md" });
		await Assert.That(refused.GetProperty("ok").GetBoolean()).IsFalse().Because(refused.ToString());
	}

	[Test]
	public async Task ALargeThreadPagesByConversationAndADeepOneLinksToTheRest()
	{
		var admin = await Player("BbwAdm", "bboard-admin");
		var board = await Board(admin, "BbwBig");
		var post = await Post(admin, board, "Busy", new string('x', 6000));
		for (var i = 1; i <= 20; i++)
		{
			await As(admin, $"+bbcomment {post}=Comment {i} {new string('y', 500)}");
		}

		for (var i = 1; i <= 8; i++)
		{
			await As(admin, $"+bbreply {post}/1=Reply {i}");
		}

		var page1 = Rows(await Http("GET", $"/boards/data?at={post}", "", admin), "comments");
		var groups = page1.Select(r => Field(r, "group")).Distinct().Count();
		await Assert.That(groups).IsEqualTo(15).Because("a page holds 15 conversations");
		var first = page1.Where(r => Field(r, "group") == Field(page1[0], "group")).ToArray();
		await Assert.That(first.Length).IsEqualTo(6).Because("the top comment and its first five replies");
		await Assert.That(Field(first[^1], "children_hidden")).IsEqualTo("3");
		await Assert.That(Field(first[^1], "more")).IsEqualTo($"/apps/boards/{post}/1");

		var page2 = Rows(await Http("GET", $"/boards/data?at={post}&page=2", "", admin), "comments");
		await Assert.That(page2.Select(r => Field(r, "group")).Distinct().Count()).IsEqualTo(5);
		var schema = await Http("GET", $"/boards/schema?at={post}&page=2", "", admin);
		await Assert.That(schema.ToString()).Contains("Page 2 of 2");

		var mira = await Player("BbwMira");
		await Http("GET", $"/boards/data?at={post}", "", mira);
		var opened = Rows(await Http("GET", $"/boards/data?at={post}/1", "", mira), "comments");
		await Assert.That(opened.Where(r => r.GetProperty("unread").GetBoolean()).Select(r => Field(r, "body")))
			.IsEquivalentTo(["Reply 6", "Reply 7", "Reply 8"]).Because("a page marks only the replies it shows");

		var key = Field(Rows(await Http("GET", $"/boards/data?at={post}", "", admin), "comments")[0].GetProperty("actions")[0].GetProperty("values"), "post");
		var marker = TestIsolationHelpers.GenerateUniqueName("Last");
		var commented = await Act(admin, new { op = "comment", post = key, text = marker, format = "md", at = post, page = "1" });
		await Assert.That(commented.GetProperty("data").ToString()).Contains(marker)
			.Because("a new comment answers with the last page, where it lands");

		var conv = Rows(await Http("GET", $"/boards/data?at={post}/1", "", admin), "comments");
		await Assert.That(conv.Length).IsEqualTo(9).Because("the conversation page shows every reply");
	}
}
