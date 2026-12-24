using NSubstitute;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Throttling;

namespace SharpMUSH.Tests.Throttling;

internal static class ThrottleStub
{
	/// <summary>A throttle service that puts <paramref name="limits"/> on everyone.</summary>
	public static IThrottleService With(EffectiveThrottles limits)
	{
		var throttles = Substitute.For<IThrottleService>();
		throttles.ForPlayerAsync(Arg.Any<AnySharpObject>(), Arg.Any<CancellationToken>()).Returns(call =>
			new PlayerThrottle(call.Arg<AnySharpObject>().Object().DBRef, null, limits, TimeProvider.System, (_, _) => { }));
		throttles.ForConnection(Arg.Any<IConnectionService.ConnectionData>()).Returns(call =>
			new PlayerThrottle(null, call.Arg<IConnectionService.ConnectionData>().Handle, limits, TimeProvider.System, (_, _) => { }));
		return throttles;
	}
}
