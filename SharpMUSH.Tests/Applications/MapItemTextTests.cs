using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Maps;

namespace SharpMUSH.Tests.Applications;

/// <summary>How the pictures on single places are written: their names, and those a map brings.</summary>
public class MapItemTextTests
{
	[Test]
	[Arguments("tiles-scifi/frontier/wreck")]
	[Arguments("tiles-scifi/frontier/wreck:2")]
	[Arguments("tiles-scifi/frontier/blocks on beach")]
	[Arguments("own/striped-balloon")]
	public async Task ANameReadsBackTheSame(string text) => await Assert.That(TilePictureName.Read(text)!.ToString()).IsEqualTo(text);

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("grass")]
	[Arguments("frontier/wreck")]
	[Arguments("tiles-scifi/frontier/wreck:0")]
	[Arguments("tiles-scifi/frontier/wreck:two")]
	[Arguments("../../etc/passwd")]
	[Arguments("a/b/c\"d")]
	public async Task WhatNamesNoPictureIsNone(string? text) => await Assert.That(TilePictureName.Read(text)).IsNull();

	[Test]
	[Arguments("""{"picture":"/api/wiki-assets/ab/balloon.png"}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/balloon.png","tiles":2.5,"name":"Striped Balloon","frames":4}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/hall.png","depth":1.25}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/cottage.png","roof":1.5}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/isle.png","depth_picture":"/api/wiki-assets/cd/isle-depth.png","float":0.75}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/isle.png","depth":2,"depth_picture":"/api/wiki-assets/cd/isle-depth.png"}""")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/boat.png","name":"Long Boat","category":"vehicles","tags":["wooden","sea"]}""")]
	public async Task AMapsOwnPictureReadsBackTheSame(string text) => await Assert.That(MapPictureSpec.Read(text).Expect<MapPictureSpec>().Write()).IsEqualTo(text);

	[Test]
	[Arguments("https://example.com/balloon.png", "'picture' is a file of the media library")]
	[Arguments("""{"tiles":2}""", "'picture' is a file of the media library")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","tiles":7}""", "'tiles' is from 0.25 to 6.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","tiles":"two"}""", "'tiles', 'frames', 'depth', 'roof' and 'float' are numbers.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","depth":40}""", "'depth' is from 0 to 3 tiles.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","roof":7}""", "'roof' is from 0 to 6 tiles.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","roof":1,"depth":1}""", "A picture with a 'roof' has no 'depth', 'depth_picture' or 'float'.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","float":-1}""", "'float' is from 0 to 4 tiles.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","depth_picture":"b.png"}""", "'depth_picture' is a file of the media library")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","frames":3}""", "'frames' is 1, 2 or 4.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","size":3}""", "A picture has no 'size'")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","picture":"x"}""", "This names a field twice.")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","category":"boats"}""", "'category' is one of ground, water, roads, plants")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","tags":"boat"}""", "'tags' is a list of words")]
	[Arguments("""{"picture":"/api/wiki-assets/ab/b.png","tags":["long boat"]}""", "'long boat' is not a tag")]
	[Arguments("{", "This is not JSON")]
	public async Task AMistakeInAPictureIsNamed(string text, string message) => await Assert.That(MapPictureSpec.Read(text).Expect<Error<string>>().Value).Contains(message);

	[Test]
	public async Task ACategoryAndTagsDoNotChangeHowAPictureIsDrawn()
	{
		MapPictureSpec Read(string more) => MapPictureSpec.Read($$"""{"picture":"/api/wiki-assets/ab/boat.png"{{more}}}""").Expect<MapPictureSpec>();

		await Assert.That(Read(""","category":"vehicles","tags":["sea"]""").Drawn).IsEqualTo(Read("").Drawn);
	}
}
