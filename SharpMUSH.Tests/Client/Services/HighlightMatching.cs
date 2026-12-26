using SharpMUSH.Client.Models;
using SharpMUSH.Client.Services;

namespace SharpMUSH.Tests.Client.Services;

/// <summary>Matchers for tests of what a rule does, rather than of how long it may take.</summary>
internal static class HighlightMatching
{
	/// <summary>
	/// A matcher whose rules have half a minute per line. The portal's own limit is
	/// <see cref="HighlightMatcher.MatchTimeout"/>, a few milliseconds of wall time, which a busy test machine can
	/// spend before the match has run, and a rule that runs out of time counts as not matching.
	/// </summary>
	public static HighlightMatcher Unhurried(params HighlightRule[] rules) => new(rules, TimeSpan.FromSeconds(30));
}
