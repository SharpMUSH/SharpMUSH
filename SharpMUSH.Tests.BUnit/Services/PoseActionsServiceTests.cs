using System.Net;
using NSubstitute;
using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.BUnit.Services;

/// <summary>
/// The pose actions list is read once per page load, and a game without the route keeps its answer too; a request
/// that failed is asked again on the next story, so a moment without the server does not hide the buttons for good.
/// </summary>
public class PoseActionsServiceTests
{
	private const string Listed =
		"""{"actions":[{"key":"favourite","label":"Favourite this pose","onLabel":"Take it back","icon":"star","offIcon":"star_border","state":"http/highlights/scene","toggle":"http/highlights/toggle"}],"problems":[]}""";

	private sealed class Answers(params (HttpStatusCode Status, string Body)[] answers) : HttpMessageHandler
	{
		public int Asked { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			var (status, body) = answers[Math.Min(Asked++, answers.Length - 1)];
			return Task.FromResult(new HttpResponseMessage(status)
			{
				Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
			});
		}
	}

	private static PoseActionsService ServiceFor(Answers answers)
	{
		var factory = Substitute.For<IHttpClientFactory>();
		factory.CreateClient("api").Returns(_ => new HttpClient(answers) { BaseAddress = new Uri("https://localhost/") });
		return new PoseActionsService(factory);
	}

	[Test]
	public async Task TheListIsAskedOnce()
	{
		var answers = new Answers((HttpStatusCode.OK, Listed));
		var service = ServiceFor(answers);

		await Assert.That((await service.ActionsAsync()).Single().Key).IsEqualTo("favourite");
		await Assert.That((await service.ActionsAsync()).Single().OffIcon).IsEqualTo("star_border");
		await Assert.That(answers.Asked).IsEqualTo(1);
	}

	[Test]
	public async Task AFailedRequest_IsAskedAgain()
	{
		var answers = new Answers((HttpStatusCode.InternalServerError, ""), (HttpStatusCode.OK, Listed));
		var service = ServiceFor(answers);

		await Assert.That(await service.ActionsAsync()).IsEmpty();
		await Assert.That((await service.ActionsAsync()).Single().Key).IsEqualTo("favourite");
		await Assert.That(answers.Asked).IsEqualTo(2);
	}

	[Test]
	public async Task AGameWithoutTheRoute_IsNotAskedAgain()
	{
		var answers = new Answers((HttpStatusCode.NotFound, ""));
		var service = ServiceFor(answers);

		await Assert.That(await service.ActionsAsync()).IsEmpty();
		await Assert.That(await service.ActionsAsync()).IsEmpty();
		await Assert.That(answers.Asked).IsEqualTo(1);
	}

	[Test]
	[Arguments("""{"ok":false,"on":false}""", "")]
	[Arguments("""{"ok":false,"on":false,"message":"  "}""", "")]
	[Arguments("""{"ok":false,"on":false,"errors":{"_global":"Pose 4 was deleted."}}""", "Pose 4 was deleted.")]
	public async Task ARefusedPress_KeepsTheReason_OrAnEmptyOne(string answer, string refusal)
	{
		var service = ServiceFor(new Answers((HttpStatusCode.OK, answer)));
		var action = new PoseAction("favourite", "Favourite", "Unfavourite", "star", "star_border", "http/highlights/scene", "http/highlights/toggle");
		var state = new PoseActionState(service, action, new PoseActionsService.SceneState(true, false, []));

		await state.ToggleAsync("4");

		await Assert.That(state.Refusal).IsEqualTo(refusal);
		await Assert.That(state.IsOn("4")).IsFalse();
	}
}
