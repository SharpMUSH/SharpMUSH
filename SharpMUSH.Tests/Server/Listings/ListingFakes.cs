using System.Collections.Concurrent;
using System.Net;
using System.Text;
using NSubstitute;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Secrets;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Services.Listings;

namespace SharpMUSH.Tests.Server.Listings;

/// <summary>A mu*index stand-in: each request is answered by <see cref="Answer"/>, and every one is kept.</summary>
public sealed class FakeMuIndex : HttpMessageHandler
{
	public List<(HttpMethod Method, string Path, string? Body)> Requests { get; } = [];

	public Func<HttpRequestMessage, HttpResponseMessage> Answer { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

	public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
		new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	public MuIndexClient Client()
	{
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient(MuIndexClient.HttpClientName)
			.Returns(_ => new HttpClient(this, false) { BaseAddress = new Uri("https://mu-index.test/") });
		return new MuIndexClient(factory);
	}

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
		lock (Requests)
		{
			Requests.Add((request.Method, request.RequestUri!.PathAndQuery, body));
		}

		return Answer(request);
	}
}

/// <summary>Server data kept in memory, one value per type.</summary>
public static class MemoryServerData
{
	public static IExpandedObjectDataService Create()
	{
		var stored = new ConcurrentDictionary<Type, object>();
		var data = Substitute.For<IExpandedObjectDataService>();
		data.GetExpandedServerDataAsync<MuIndexListingData>()
			.Returns(_ => ValueTask.FromResult(stored.GetValueOrDefault(typeof(MuIndexListingData)) as MuIndexListingData));
		data.GetExpandedServerDataAsync<IntermudListingData>()
			.Returns(_ => ValueTask.FromResult(stored.GetValueOrDefault(typeof(IntermudListingData)) as IntermudListingData));
		data.SetExpandedServerDataAsync(Arg.Any<MuIndexListingData>(), Arg.Any<bool>())
			.Returns(call =>
			{
				stored[typeof(MuIndexListingData)] = call.Arg<MuIndexListingData>();
				return ValueTask.CompletedTask;
			});
		data.SetExpandedServerDataAsync(Arg.Any<IntermudListingData>(), Arg.Any<bool>())
			.Returns(call =>
			{
				stored[typeof(IntermudListingData)] = call.Arg<IntermudListingData>();
				return ValueTask.CompletedTask;
			});
		return data;
	}
}

public sealed class MemorySecrets : ISecretStore
{
	public ConcurrentDictionary<string, string> Values { get; } = new();

	public IReadOnlyList<SecretDefinition> Definitions => [];

	public ValueTask<FoundResult<string>> GetAsync(string name, CancellationToken cancellationToken = default)
		=> ValueTask.FromResult<FoundResult<string>>(Values.TryGetValue(name, out var value) ? value : new NotFound());

	public ValueTask<Result<SecretStatus>> SetAsync(string name, string value, SecretAuthor author,
		CancellationToken cancellationToken = default)
	{
		Values[name] = value;
		return ValueTask.FromResult<Result<SecretStatus>>(Status(name));
	}

	public ValueTask<Found<SecretStatus>> ClearAsync(string name, CancellationToken cancellationToken = default)
		=> ValueTask.FromResult<Found<SecretStatus>>(Values.TryRemove(name, out _) ? Status(name) : new NotFound());

	public ValueTask<IReadOnlyList<SecretStatus>> ListAsync(CancellationToken cancellationToken = default)
		=> throw new NotSupportedException();

	public ValueTask<IReadOnlyList<string>> HostsAsync(string name, CancellationToken cancellationToken = default)
		=> throw new NotSupportedException();

	public ValueTask<Result<SecretStatus>> SetHostsAsync(string name, IReadOnlyList<string> hosts,
		CancellationToken cancellationToken = default)
		=> throw new NotSupportedException();

	public ValueTask<SecretSnapshot> SnapshotAsync(IEnumerable<string> names, CancellationToken cancellationToken = default)
		=> throw new NotSupportedException();

	public ValueTask RestoreAsync(SecretSnapshot snapshot, CancellationToken cancellationToken = default)
		=> throw new NotSupportedException();

	private static SecretStatus Status(string name) =>
		new(name, null, default, null, true, DateTimeOffset.UnixEpoch, new SecretAuthor("test", "Test"), null, false);
}

public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
	public DateTimeOffset Now { get; set; } = now;

	public override DateTimeOffset GetUtcNow() => Now;
}
