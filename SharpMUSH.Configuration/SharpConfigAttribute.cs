using System.Text.Json.Serialization;

namespace SharpMUSH.Configuration;

[AttributeUsage(AttributeTargets.Property)]
public class SharpConfigAttribute : Attribute
{
	[JsonIgnore] public override object TypeId => base.TypeId;

	public required string Name { get; set; }
	public required string Description { get; set; }
	public required string Category { get; set; }
	public string? ValidationPattern { get; set; }

	/// <summary>
	/// The only values the option takes, in the order <c>@config</c> and the configuration page list
	/// them. Validation accepts exactly these, so an option that sets this declares no
	/// <see cref="ValidationPattern"/>.
	/// </summary>
	public string[]? Choices { get; set; }

	/// <summary>
	/// UI group name within the category (e.g., "Connection Settings", "Connection Limits")
	/// If null, property appears in a default/ungrouped section
	/// </summary>
	public string? Group { get; set; }

	/// <summary>
	/// Sort order within the group (lower = earlier)
	/// </summary>
	public int Order { get; set; } = 0;

	/// <summary>
	/// Minimum value for numeric types
	/// </summary>
	public object? Min { get; set; }

	/// <summary>
	/// Maximum value for numeric types
	/// </summary>
	public object? Max { get; set; }

	/// <summary>
	/// Additional tooltip text (shown in addition to Description)
	/// </summary>
	public string? Tooltip { get; set; }

	/// <summary>
	/// A value the option might hold, which the configuration page shows greyed in the empty field. It is never
	/// stored or used as the option's value.
	/// </summary>
	public string? Example { get; set; }

	/// <summary>
	/// The option names an object, so <c>config()</c> and <c>@config</c> print its value as a dbref.
	/// PennMUSH decides this by handler: an option registered with <c>cf_dbref</c> is displayed as
	/// <c>#&lt;n&gt;</c> (<c>src/conf.c:1707</c>), and an unset one holds <c>NOTHING</c>, printing
	/// <c>#-1</c>. The property's CLR type cannot carry that — a dbref option and a plain count are
	/// both <c>uint</c> — so it is declared here. See <see cref="ConfigValueDisplay"/>.
	/// </summary>
	public bool Dbref { get; set; }

	/// <summary>
	/// The option is a default-flag list, PennMUSH's <c>cf_flag</c> handler (<c>src/conf.c:709</c>). That
	/// handler appends each configured word after a space, so the stored text of a non-empty list
	/// starts with one; <c>config()</c> and <c>@config</c> print it as stored. See
	/// <see cref="ConfigValueDisplay"/>.
	/// </summary>
	public bool Flag { get; set; }

	/// <summary>
	/// The option holds a picture's address: a path on this server (a media upload,
	/// <c>/api/wiki-assets/...</c>) or an <c>http(s)</c> URL. The configuration page shows the picture
	/// and lets staff choose one from the media gallery or upload one.
	/// </summary>
	public bool Image { get; set; }

	/// <summary>
	/// The option holds formatted text, which <c>@config/set</c> stores with its colours and the configuration page
	/// edits with the format menu. Text with no formatting is stored as itself; formatted text as a serialized
	/// MarkupString (<c>ConfigMarkup</c>), which <c>config()</c> and the option's readers give back formatted.
	/// </summary>
	public bool Markup { get; set; }

	/// <summary>
	/// SharpMUSH reads the option from <c>mush.cnf</c> and acts on nothing it says; set when that is so,
	/// to the sentence naming what decides it instead (a deployment setting, or a fixed value). The
	/// configuration page marks the field with it.
	/// </summary>
	public string? Unused { get; set; }

	/// <summary>
	/// The option reports a value set outside the game, so nothing in the game changes it: <c>@config/set</c>, the
	/// configuration page and a <c>mush.cnf</c> import leave it alone. Set when that is so, to the sentence naming
	/// where it is set instead.
	/// </summary>
	public string? ReadOnly { get; set; }

	/// <summary>
	/// For a compatibility option: the servers whose behaviour it gives. Every option in the
	/// <c>Compatibility</c> category names at least one.
	/// </summary>
	public CompatibilityServer Emulates { get; set; }

	/// <summary>
	/// For a compatibility option: the database imports that set it. A boolean option is turned on; the
	/// <c>dialect</c> option is set to the importing server's dialect. The importers read this, so it is
	/// the one list of what an import changes.
	/// </summary>
	public CompatibilityServer SetBy { get; set; }

	/// <summary>
	/// For a compatibility option: the help topic that documents it, a <c>compatibility config</c>
	/// section's lookup.
	/// </summary>
	public string? HelpTopic { get; set; }
}