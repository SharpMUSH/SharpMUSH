using MarkupString.Mxp;
using MarkupString.Pueblo;
using SharpMUSH.Library.Markup;

namespace SharpMUSH.Benchmarks;

internal static class BenchmarkMarkup
{
	internal static MarkupRegistry CreateRegistry() =>
		MarkupRegistry.Empty.WithAnsi().WithHtml().WithMxp().WithPueblo().WithListSeparators().WithWebSocketData();

	// BenchmarkDotNet runs fixture setup in each measurement process.
	internal static void Configure()
	{
		if (!MarkupRegistry.IsConfigured)
		{
			MarkupRegistry.Default = CreateRegistry();
		}
	}
}
