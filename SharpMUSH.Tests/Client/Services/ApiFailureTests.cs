using System.Net;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

public class ApiFailureTests
{
	[Test]
	public async Task AnInvalidManifestRefusalCarriesItsIssues()
		=> await Assert.That(ApiFailure.ServerSentence(
				"""{"message":"The manifest is invalid.","issues":["Theme files cannot be used: tidepool: images/shell.png is not the kind of picture its name says."]}"""))
			.IsEqualTo("The manifest is invalid. Theme files cannot be used: tidepool: images/shell.png is not the kind of picture its name says.");

	[Test]
	public async Task AMessageWithoutIssuesIsTheMessage()
		=> await Assert.That(ApiFailure.ServerSentence("""{"message":"The remote is unreachable."}""")).IsEqualTo("The remote is unreachable.");

	[Test]
	public async Task AnErrorStillWins()
		=> await Assert.That(ApiFailure.ServerSentence("""{"error":"Refused.","message":"Other."}""")).IsEqualTo("Refused.");

	private const string CloudflareBadGateway =
		"""
		<!DOCTYPE html>
		<!--[if lt IE 7]> <html class="no-js ie6 oldie" lang="en-US"> <![endif]-->
		<head><title>mush.sharpmush.com | 502: Bad gateway</title></head>
		<body><h1>Bad gateway</h1><span>Error code 502</span></body>
		</html>
		""";

	[Test]
	public async Task AnHtmlPageIsNotASentence()
		=> await Assert.That(ApiFailure.ServerSentence(CloudflareBadGateway)).IsNull();

	[Test]
	[Arguments(HttpStatusCode.BadGateway)]
	[Arguments(HttpStatusCode.ServiceUnavailable)]
	[Arguments(HttpStatusCode.GatewayTimeout)]
	public async Task AProxyErrorPageSaysTheServerIsNotAnswering(HttpStatusCode status)
	{
		var failure = ApiFailure.FromStatus(status, CloudflareBadGateway);

		await Assert.That(failure.Kind).IsEqualTo(ApiFailureKind.Transport);
		await Assert.That(failure.Message).IsEqualTo(ApiFailure.NotAnswering);
		await Assert.That(failure.Status).IsEqualTo(status);
	}

	[Test]
	public async Task TheServersOwnUnavailableSentenceStillWins()
		=> await Assert.That(ApiFailure.FromStatus(HttpStatusCode.ServiceUnavailable, """{"error":"Setup is not finished."}""").Message)
			.IsEqualTo("Setup is not finished.");
}
