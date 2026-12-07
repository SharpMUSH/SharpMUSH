namespace SharpMUSH.Configuration.Options;

public record WikiOptions(
	[property: SharpConfig(
		Name = "wiki_default_locale",
		Category = "Wiki",
		Description = "Locale wiki pages fall back to when a reader's locale has no translation",
		Group = "Wiki",
		Order = 1,
		Tooltip = "A BCP-47 language tag, e.g. 'en', 'fr' or 'pt-BR'",
		ValidationPattern = @"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$")]
	string DefaultLocale
)
{
	[SharpConfig(
		Name = "wiki_home_title",
		Category = "Wiki",
		Description = "Title of the wiki home's banner; empty for the portal's own",
		ValidationPattern = WikiHome.TitlePattern,
		Example = "The world of Final Kingdom",
		Group = "Wiki",
		Order = 2,
		Tooltip = "One line of at most 80 characters. A wiki package can set it with settings:.")]
	public string HomeTitle { get; init; } = "";

	[SharpConfig(
		Name = "wiki_home_tagline",
		Category = "Wiki",
		Description = "Line under the wiki home's title; empty for the portal's own",
		ValidationPattern = WikiHome.TaglinePattern,
		Example = "Setting, worlds, rules and lore.",
		Group = "Wiki",
		Order = 3,
		Tooltip = "One line of at most 200 characters. A wiki package can set it with settings:.")]
	public string HomeTagline { get; init; } = "";

	[SharpConfig(
		Name = "wiki_home_image",
		Category = "Wiki",
		Description = "Wide picture behind the wiki home's title; empty for portal_banner",
		ValidationPattern = PortalPicture.Pattern,
		Image = true,
		Example = "https://example.com/wiki-banner.jpg",
		Group = "Wiki",
		Order = 4,
		Tooltip = "A media upload (/api/wiki-assets/...) or an http(s) address, cropped to a wide strip. A wiki package can "
			+ "set it with settings: to one of its own images.")]
	public string HomeImage { get; init; } = "";

	/// <summary>
	/// The locale used when nothing else supplies one: the shipped default in <see cref="SharpMUSHOptions.Default"/>, the resolver's
	/// last resort when a configured value is unusable.
	/// </summary>
	/// <remarks>
	/// One constant so those three cannot drift. A migration in particular <em>cannot</em> read
	/// <c>Wiki.DefaultLocale</c> at runtime — the configured value lives in the very database the
	/// migration is preparing — so it needs a compile-time value, and this is it.
	/// </remarks>
	public const string DefaultLocaleFallback = "en";
}

/// <summary>What <c>wiki_home_title</c>, <c>wiki_home_tagline</c> and <c>wiki_home_image</c> hold.</summary>
public static class WikiHome
{
	/// <summary>One line of at most 80 characters, or empty.</summary>
	public const string TitlePattern = @"^[^\r\n]{0,80}$";

	/// <summary>One line of at most 200 characters, or empty.</summary>
	public const string TaglinePattern = @"^[^\r\n]{0,200}$";

	/// <summary><c>wiki_home_title</c>, or null when it is empty.</summary>
	public static string? Title(WikiOptions wiki) => string.IsNullOrWhiteSpace(wiki.HomeTitle) ? null : wiki.HomeTitle.Trim();

	/// <summary><c>wiki_home_tagline</c>, or null when it is empty.</summary>
	public static string? Tagline(WikiOptions wiki) => string.IsNullOrWhiteSpace(wiki.HomeTagline) ? null : wiki.HomeTagline.Trim();

	/// <summary><c>wiki_home_image</c>, or null when it is empty.</summary>
	public static string? Image(WikiOptions wiki) => string.IsNullOrWhiteSpace(wiki.HomeImage) ? null : wiki.HomeImage.Trim();
}
