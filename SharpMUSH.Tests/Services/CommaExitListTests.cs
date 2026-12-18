using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Services;

/// <summary>
/// <c>comma_exit_list</c>: an opaque room lists its exits as <c>North, East, and West</c> while it is on, and
/// as <c>North  East  West</c>, two spaces apart, while it is off (PennMUSH <c>look_exits</c>, <c>src/look.c</c>).
/// </summary>
public class CommaExitListTests
{
	private static List<MString> Exits(params string[] names) => names.Select(MarkupText.Plain).ToList();

	[Test]
	[Arguments(true, "North, East, and West")]
	[Arguments(false, "North  East  West")]
	public async Task ThreeExits(bool commaExitList, string expected)
		=> await Assert.That(LookService.ExitList(Exits("North", "East", "West"), commaExitList).ToPlainText()).IsEqualTo(expected);

	[Test]
	[Arguments(true, "North and East")]
	[Arguments(false, "North  East")]
	public async Task TwoExits(bool commaExitList, string expected)
		=> await Assert.That(LookService.ExitList(Exits("North", "East"), commaExitList).ToPlainText()).IsEqualTo(expected);

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task OneExit(bool commaExitList)
		=> await Assert.That(LookService.ExitList(Exits("North"), commaExitList).ToPlainText()).IsEqualTo("North");
}
