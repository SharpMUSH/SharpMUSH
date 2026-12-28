using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;

namespace SharpMUSH.Configuration;

/// <summary>
/// A PennMUSH configuration read into SharpMUSH's, and the lines of it that were not carried over,
/// each with the reason: an <c>include</c> that could not be read, a restriction with no value, one a
/// later line replaced, a <c>restrict_*</c> directive SharpMUSH has nothing for, or a value outside its
/// option's declared range that was clamped to the bound (<see cref="ConfigBounds"/>).
/// </summary>
/// <param name="Named">
/// The configuration names (<c>http_handler</c>, <c>master_room</c>, ...) the file gave a value. Every other
/// option holds its default in <see cref="Options"/>, which is not the same as the file asking for it.
/// </param>
/// <param name="Secrets">
/// The secrets the file gave a value, by secret name (<c>sql.password</c> for <c>sql_password</c>). They are not
/// options: the importer stores them in the secret store, never in the configuration.
/// </param>
public record PennMushConfigImport(SharpMUSHOptions Options, IReadOnlyList<string> Skipped, IReadOnlySet<string> Named,
	IReadOnlyDictionary<string, string> Secrets)
{
	/// <summary>
	/// The <c>mush.cnf</c> directives whose value is a secret, and the secret each one becomes. Names are
	/// <c>SecretDefinition</c> names, which this project cannot reference.
	/// </summary>
	public static readonly IReadOnlyDictionary<string, string> SecretDirectives =
		new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["sql_password"] = "sql.password" };

	/// <summary>
	/// The directives the file names that SharpMUSH has no option for, in the order they first appear. A PennMUSH
	/// <c>mush.cnf</c> carries plenty (<c>chunk_swap_file</c>, <c>forking_dump</c>, <c>compress_program</c>), and a
	/// TinyMUX or RhostMUSH configuration more.
	/// </summary>
	public IReadOnlyList<string> Unrecognized { get; init; } = [];

	/// <summary>
	/// The file's alias lines, in the source's own names. A command or function alias joins the game's alias
	/// options once the engine has checked what it names; a flag or power alias is given to the flag or power by the
	/// database import.
	/// </summary>
	public IReadOnlyList<AliasDirective> Aliases { get; init; } = [];

	/// <summary>
	/// The lines of <see cref="Skipped"/> where the source restricted a command or function more than SharpMUSH can,
	/// and SharpMUSH's own restriction stays: the import report asks staff to check those.
	/// </summary>
	public IReadOnlySet<string> NeedsReview { get; init; } = new HashSet<string>();

	/// <summary>A RhostMUSH file's reality levels, which the database import gives the world as reality layers.</summary>
	public RealityDirectives Reality { get; init; } = RealityDirectives.None;

	/// <summary>The totems a RhostMUSH file defines, which the database import turns into flags.</summary>
	public IReadOnlyList<TotemDirective> Totems { get; init; } = [];

	/// <summary>The attributes a RhostMUSH file keeps from players, which the database import keeps from them too.</summary>
	public AttributePermissionDirectives AttributePermissions { get; init; } = AttributePermissionDirectives.Default;

	/// <summary>A TinyMUX or RhostMUSH file's command hooks, which the database import reports.</summary>
	public HookDirectives Hooks { get; init; } = HookDirectives.None;

	/// <summary>Whether the file gave <paramref name="name"/> (a configuration name) a value.</summary>
	public bool Sets(string name) => Named.Contains(name);

	/// <summary>
	/// The imported options as they apply over a running game's <paramref name="current"/> ones: the
	/// <c>http_handler</c>, <c>event_handler</c> and <c>package_manager</c> the file does not name keep the
	/// game's values instead of taking their defaults.
	/// </summary>
	/// <remarks>
	/// Those three name objects in this world, and their defaults name the seeded #7-#9. A PennMUSH
	/// <c>mush.cnf</c> usually names none of them, so taking the defaults pointed a game imported from
	/// PennMUSH — where #8 and #9 are the source's own objects — at whatever those happen to be, and a
	/// game that had moved its handlers back at the seeded ones. <c>attribute_tree_separators</c> is the game's too: it
	/// renames stored attributes, which only <c>@dbconfig/set</c> does. A read-only option
	/// (<see cref="SharpConfigAttribute.ReadOnly"/>, such as <c>port</c>) keeps the game's value too: it is set outside
	/// the game. Every other option keeps PennMUSH's meaning: one the file leaves out is the default.
	/// </remarks>
	public SharpMUSHOptions Over(SharpMUSHOptions current)
		=> ConfigMetadata.PropertyMetadata
			.Where(entry => entry.Value.ReadOnly is not null)
			.Aggregate(WithHandlersOf(current),
				(options, entry) => ConfigAccessor.WithValue(options, entry.Key, ConfigAccessor.GetValue(current, entry.Key)));

	private SharpMUSHOptions WithHandlersOf(SharpMUSHOptions current)
	{
		var database = Options.Database;
		return Options with
		{
			// It renames stored attributes, so only @dbconfig/set changes it.
			Attribute = Options.Attribute with { TreeSeparators = current.Attribute.TreeSeparators },
			Database = database with
			{
				HttpHandler = Kept(nameof(DatabaseOptions.HttpHandler), database.HttpHandler, current.Database.HttpHandler),
				EventHandler = Kept(nameof(DatabaseOptions.EventHandler), database.EventHandler, current.Database.EventHandler),
				PackageManager = Kept(nameof(DatabaseOptions.PackageManager), database.PackageManager, current.Database.PackageManager)
			}
		};

		uint? Kept(string property, uint? imported, uint? running) =>
			Sets(ConfigMetadata.PropertyToAttributeName[property]) ? imported : running;
	}
}
