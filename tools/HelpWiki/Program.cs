using SharpMUSH.Tools.HelpWiki;

if (args is not ([_] or [_, "--check"]) || !Directory.Exists(args[0]))
{
	Console.Error.WriteLine("Usage: HelpWiki <directory of packages> [--check]");
	Console.Error.WriteLine("Writes the wiki pages of every -help-wiki package there from its system's +help topics.");
	Console.Error.WriteLine("With --check, writes nothing, and fails when a page is out of date.");
	return 2;
}

var packages = args[0];
var check = args.Length == 2;
var outdated = false;
foreach (var package in HelpWikiPages.PackagesIn(packages))
{
	var output = HelpWikiPages.Build(packages, package);
	var differences = HelpWikiPages.Differences(packages, output);
	outdated |= differences.Count > 0;
	if (!check)
	{
		HelpWikiPages.Write(packages, output);
	}

	Console.WriteLine($"{package}: {output.Files.Count - 1} pages, {differences.Count} {(check ? "out of date" : "changed")}, {output.KeptBuiltIn.Count} topics built in only.");
	foreach (var file in differences)
	{
		Console.WriteLine($"  {file}");
	}
}

if (check && outdated)
{
	Console.Error.WriteLine("Run: dotnet run --project tools/HelpWiki -- " + packages);
	return 1;
}

return 0;
