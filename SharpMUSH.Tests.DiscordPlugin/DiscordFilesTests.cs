using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Plugins.Discord.Links;

namespace SharpMUSH.Tests.DiscordPlugin;

/// <summary><see cref="DiscordFiles"/> with a Discord that signs links for a day, and a clock the test moves.</summary>
public sealed class DiscordFilesBench : IDiscordMessageReader
{
	public sealed class MovingClock : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = new(2026, 11, 30, 23, 31, 30, TimeSpan.Zero);

		public override DateTimeOffset GetUtcNow() => Now;
	}

	private sealed class Options(string? website) : IOptionsWrapper<SharpMUSHOptions>
	{
		public SharpMUSHOptions CurrentValue { get; } = SharpMUSHOptions.Default() is var options
			? options with { Net = options.Net with { MudUrl = website } }
			: throw new InvalidOperationException();
	}

	public DiscordFilesBench(string? website = "https://mush.example.com/")
		=> Files = new DiscordFiles(Secrets, this, new ServiceCollection()
			.AddSingleton<IOptionsWrapper<SharpMUSHOptions>>(new Options(website)).BuildServiceProvider(), Clock, NullLogger<DiscordFiles>.Instance);

	public MovingClock Clock { get; } = new();

	public DiscordPluginHarness.MemorySecrets Secrets { get; } = new();

	public DiscordFiles Files { get; }

	/// <summary>How often Discord was asked.</summary>
	public int Asked { get; private set; }

	public bool Deleted { get; set; }

	public bool Offline { get; set; }

	/// <summary>When set, Discord answers only once this completes.</summary>
	public TaskCompletionSource? Answers { get; set; }

	public async Task<DiscordMessageLookup> FilesAsync(ulong channelId, ulong messageId, CancellationToken cancellationToken)
	{
		Asked++;
		if (Answers is { } answers) await answers.Task;
		if (Offline) throw new HttpRequestException("No route to host");
		if (Deleted) return new NotFound();
		return new DiscordMessageFiles(new Dictionary<ulong, string>
		{
			[31] = $"https://cdn.discordapp.com/attachments/{channelId}/31/map.png?ex={Clock.Now.AddDays(1).ToUnixTimeSeconds():x}&is=0&hm=0&",
		});
	}

	/// <summary>Opens an address as its reader would.</summary>
	public Task<DiscordFileLookup> OpenAsync(string address)
	{
		var parts = new Uri(new Uri("https://mush.example.com"), address).AbsolutePath[(DiscordFiles.Path.Length + 1)..].Split('/');
		return Files.OpenAsync(new DiscordFileId(ulong.Parse(parts[0]), ulong.Parse(parts[1]), ulong.Parse(parts[2])), parts[3], default);
	}
}

public class DiscordFilesTests
{
	private const string DiscordUrl = "https://cdn.discordapp.com/attachments/4242/31/map.png?ex=1&is=1&hm=1&";
	private static readonly DiscordFileId Map = new(4242, 778, 31);

	private static Task<string> AddressAsync(DiscordFilesBench bench, string name = "map.png")
		=> bench.Files.AddressAsync(Map, name, DiscordUrl, default);

	[Test]
	public async Task AnAddress_IsOnTheWebsite_AndEndsWithTheFileName()
	{
		var address = await AddressAsync(new DiscordFilesBench(), "my map (2).png");

		await Assert.That(address).StartsWith("https://mush.example.com/api/discord/files/4242/778/31/");
		await Assert.That(address).EndsWith("/my%20map%20%282%29.png");
	}

	[Test]
	public async Task WithNoWebsiteSet_AnAddress_IsAPathFromTheRoot()
		=> await Assert.That(await AddressAsync(new DiscordFilesBench(website: null))).StartsWith("/api/discord/files/4242/778/31/");

	/// <summary>A month later the same address gives a link Discord signed that day.</summary>
	[Test]
	public async Task AnOldAddress_GivesANewDiscordLink()
	{
		var bench = new DiscordFilesBench();
		var address = await AddressAsync(bench);
		var first = (await bench.OpenAsync(address)).Expect<DiscordFileLink>();

		bench.Clock.Now += TimeSpan.FromDays(30);
		var later = (await bench.OpenAsync(address)).Expect<DiscordFileLink>();

		await Assert.That(later.Url).IsNotEqualTo(first.Url);
		await Assert.That(later.Until).IsEqualTo(bench.Clock.Now.AddDays(1) - DiscordFiles.Margin);
	}

	[Test]
	public async Task DiscordIsAskedOnce_UntilShortlyBeforeTheLinkExpires()
	{
		var bench = new DiscordFilesBench();
		var address = await AddressAsync(bench);

		await bench.OpenAsync(address);
		bench.Clock.Now += TimeSpan.FromDays(1) - DiscordFiles.Margin - TimeSpan.FromSeconds(1);
		await bench.OpenAsync(address);
		await Assert.That(bench.Asked).IsEqualTo(1);

		bench.Clock.Now += TimeSpan.FromSeconds(1);
		await bench.OpenAsync(address);
		await Assert.That(bench.Asked).IsEqualTo(2);
	}

	[Test]
	public async Task ManyViewersAtOnce_ShareOneRequest()
	{
		var bench = new DiscordFilesBench { Answers = new TaskCompletionSource() };
		var address = await AddressAsync(bench);

		var viewers = Enumerable.Range(0, 1000).Select(_ => bench.OpenAsync(address)).ToArray();
		bench.Answers.SetResult();

		foreach (var link in await Task.WhenAll(viewers)) link.Expect<DiscordFileLink>();
		await Assert.That(bench.Asked).IsEqualTo(1);
	}

	/// <summary>An address changed to name another message, channel or file opens nothing, and Discord is not asked.</summary>
	[Test]
	[Arguments(4243ul, 778ul, 31ul)]
	[Arguments(4242ul, 779ul, 31ul)]
	[Arguments(4242ul, 778ul, 32ul)]
	public async Task AnAddressTheGameDidNotMake_OpensNothing(ulong channel, ulong message, ulong attachment)
	{
		var bench = new DiscordFilesBench();
		var signature = (await AddressAsync(bench)).Split('/')[^2];

		(await bench.Files.OpenAsync(new DiscordFileId(channel, message, attachment), signature, default)).Expect<NotFound>();
		await Assert.That(bench.Asked).IsEqualTo(0);
	}

	[Test]
	public async Task AFileDeletedOnDiscord_IsNotFound_AndAskedForAgainOnlyLater()
	{
		var bench = new DiscordFilesBench { Deleted = true };
		var address = await AddressAsync(bench);

		(await bench.OpenAsync(address)).Expect<NotFound>();
		(await bench.OpenAsync(address)).Expect<NotFound>();
		await Assert.That(bench.Asked).IsEqualTo(1);
	}

	[Test]
	public async Task WhileDiscordCannotBeReached_TheFileMayComeBack()
	{
		var bench = new DiscordFilesBench { Offline = true };
		var address = await AddressAsync(bench);
		(await bench.OpenAsync(address)).Expect<DiscordUnreachable>();

		bench.Offline = false;
		bench.Clock.Now += DiscordFiles.FailureMemory;
		(await bench.OpenAsync(address)).Expect<DiscordFileLink>();
	}

	[Test]
	public async Task TheKeyIsMadeOnce_AndAnUnusableOne_LeavesDiscordsLink()
	{
		var bench = new DiscordFilesBench();
		await Assert.That(await AddressAsync(bench)).IsEqualTo(await AddressAsync(bench));

		bench.Secrets.Values[DiscordFiles.Key.Name] = "not a key";
		await Assert.That(await AddressAsync(bench)).IsEqualTo(DiscordUrl);
	}

	[Test]
	public async Task ManyMessages_StayBounded()
	{
		var bench = new DiscordFilesBench();
		for (ulong message = 1; message <= DiscordFiles.MaxMessages + 500; message++)
		{
			var file = Map with { MessageId = message };
			(await bench.OpenAsync(await bench.Files.AddressAsync(file, "map.png", DiscordUrl, default))).Expect<DiscordFileLink>();
		}

		await Assert.That(bench.Asked).IsEqualTo(DiscordFiles.MaxMessages + 500);
	}
}
