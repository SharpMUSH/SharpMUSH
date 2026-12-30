using System.Globalization;
using SharpMUSH.Library.Time;

namespace SharpMUSH.Tests.Time;

public class DateExpressionZoneTests
{
	[Test]
	[Arguments("2026-10-23T19:00:00Z Nowhere/Zone", DateExpressionFailureKind.Invalid)]
	[Arguments("2026-10-23T19:00:00Z America/Chicago", DateExpressionFailureKind.Ambiguous)]
	[Arguments("CST", DateExpressionFailureKind.Ambiguous)]
	[Arguments("first Saturday of next month 2027 at noon", DateExpressionFailureKind.Ambiguous)]
	[Arguments("in 2 hours ago", DateExpressionFailureKind.Invalid)]
	[Arguments("in -2 hours", DateExpressionFailureKind.Invalid)]
	[Arguments("-2 hours ago", DateExpressionFailureKind.Invalid)]
	[Arguments("-2 hours from now", DateExpressionFailureKind.Invalid)]
	[Arguments("+2 hours ago", DateExpressionFailureKind.Invalid)]
	[Arguments("in ١ hours", DateExpressionFailureKind.Invalid)]
	[Arguments("last Friday of November ٢٠٢٧ at noon", DateExpressionFailureKind.Invalid)]
	[Arguments("Tuesday 18:30-20:30", DateExpressionFailureKind.Unsupported)]
	public async Task EveryWrittenComponentMustBeAccountedFor(string expression, DateExpressionFailureKind expected)
	{
		var result = DateExpressionParser.Parse(expression, "UTC", DateTimeOffset.UnixEpoch);
		await Assert.That(result is DateExpressionFailure).IsTrue();
		if (result is DateExpressionFailure failure) await Assert.That(failure.Kind).IsEqualTo(expected);
	}

	[Test]
	public async Task MatchingOffsetAndNamedZoneKeepTheNamedZone()
	{
		var parsed = DateExpressionParser.Parse("2026-10-23T19:00:00-05:00 America/Chicago", "Invalid/Fallback", DateTimeOffset.UnixEpoch);
		await Assert.That(parsed is ResolvedDateExpression).IsTrue();
		if (parsed is ResolvedDateExpression resolved)
		{
			await Assert.That(resolved.Zone).IsEqualTo("America/Chicago");
			await Assert.That(resolved.Instant).IsEqualTo(DateTimeOffset.Parse("2026-10-24T00:00:00Z", CultureInfo.InvariantCulture));
		}
	}

	/// <summary>A zone's name needs no slash: RhostMUSH players set EST5EDT, and it names one zone.</summary>
	[Test]
	[Arguments("EST5EDT", "2027-01-21T00:00:00Z")]
	[Arguments("GMT", "2027-01-20T19:00:00Z")]
	[Arguments("Singapore", "2027-01-20T11:00:00Z")]
	public async Task AZoneNamedWithoutASlashIsRead(string zone, string expected)
	{
		var parsed = DateExpressionParser.Parse("2027-01-20 19:00", zone, DateTimeOffset.UnixEpoch);
		await Assert.That(parsed is ResolvedDateExpression resolved ? resolved.Instant : default)
			.IsEqualTo(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture));
	}

	[Test]
	[Arguments("EST")]
	[Arguments("CST")]
	[Arguments("Nowhere")]
	public async Task AnAbbreviationIsNoZone(string zone)
	{
		await Assert.That(DateExpressionParser.Parse("2027-01-20 19:00", zone, DateTimeOffset.UnixEpoch) is DateExpressionFailure).IsTrue();
	}
}
