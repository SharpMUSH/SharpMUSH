using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Plugins.Scene.Models;

namespace SharpMUSH.Tests.ScenePlugin;

/// <summary>Reading a pose action's <c>ACTION`&lt;KEY&gt;</c> JSON, the button a package puts beside each pose.</summary>
public class PoseActionsTests
{
	private static T Expect<T>(System.Runtime.CompilerServices.IUnion union) => union.Value switch
	{
		T value => value,
		var other => throw new InvalidOperationException($"Expected a {typeof(T).Name}, but the result was {other}.")
	};

	[Test]
	public async Task EveryFieldIsRead()
	{
		var action = Expect<PoseAction>(PoseActions.Read("FAVOURITE",
			"""{"label":"Favourite this pose","on_label":"Take it back","icon":"star","off_icon":"star_border","state":"http/highlights/scene","toggle":"http/highlights/toggle"}"""));

		await Assert.That(action).IsEqualTo(new PoseAction("favourite", "Favourite this pose", "Take it back", "star", "star_border",
			"http/highlights/scene", "http/highlights/toggle"));
	}

	[Test]
	public async Task WithoutAnOnLabelTheLabelStands()
	{
		var action = Expect<PoseAction>(PoseActions.Read("pin", """{"label":"Pin","state":"http/pins/scene","toggle":"http/pins/toggle"}"""));

		await Assert.That(action.OnLabel).IsEqualTo("Pin");
		await Assert.That(action.Icon).IsEmpty();
		await Assert.That(action.OffIcon).IsEmpty();
	}

	[Test]
	[Arguments("""{"state":"http/a/s","toggle":"http/a/t"}""", "label is required")]
	[Arguments("""{"label":"A","toggle":"http/a/t"}""", "state and toggle are required")]
	[Arguments("""{"label":"A","state":"http/a/s"}""", "state and toggle are required")]
	[Arguments("""{"label":"A","state":"/api/accounts","toggle":"http/a/t"}""", "routes on the game's HTTP handler")]
	[Arguments("""{"label":"A","state":"https://example.com/x","toggle":"http/a/t"}""", "routes on the game's HTTP handler")]
	[Arguments("""{"label":"A","state":"http/../api/x","toggle":"http/a/t"}""", "routes on the game's HTTP handler")]
	[Arguments("""{"label":"A","icon":"<b>","state":"http/a/s","toggle":"http/a/t"}""", "icon must be a Material icon name")]
	[Arguments("""{"label":"A","off_icon":"Star Border","state":"http/a/s","toggle":"http/a/t"}""", "off_icon must be a Material icon name")]
	[Arguments("""{"label":"A","colour":"red","state":"http/a/s","toggle":"http/a/t"}""", "'colour' is not a field")]
	[Arguments("""{"label":1,"state":"http/a/s","toggle":"http/a/t"}""", "label must be text")]
	[Arguments("""["label"]""", "not a JSON object")]
	[Arguments("""{"label":""", "not JSON")]
	public async Task WhatDoesNotReadSaysWhy(string json, string reason)
		=> await Assert.That(Expect<Error<string>>(PoseActions.Read("a", json)).Value).Contains(reason);

	[Test]
	public async Task AKeyIsALowerCaseWord()
		=> await Assert.That(Expect<Error<string>>(PoseActions.Read("two words", """{"label":"A","state":"http/a/s","toggle":"http/a/t"}""")).Value)
			.Contains("key");
}
