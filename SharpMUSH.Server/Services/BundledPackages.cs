using System.Reflection;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>The configured handler object a bundled attach-mode package needs.</summary>
public enum BundledPackageHandler
{
	/// <summary>Create mode — installs regardless of handler configuration.</summary>
	None,

	/// <summary>Attaches to the configured <c>http_handler</c> object.</summary>
	Http,

	/// <summary>Attaches to the configured <c>event_handler</c> object.</summary>
	Event
}

/// <summary>
/// The packages the server ships inside its own assembly, and the loader for their embedded
/// manifests. The package manager is the delivery mechanism for all default softcode — each
/// entry here is a bundled <c>examples/packages/&lt;id&gt;/package.yaml</c> embedded as a
/// resource.
///
/// Shipping a package is not the same decision as installing it. Every entry in
/// <see cref="All"/> is installable offline through the reserved <c>bundled</c> package source
/// (see <c>PackagesController</c>); only the entries flagged
/// <see cref="Descriptor.InstallAtFirstBoot"/> are installed into a new game by
/// <see cref="DefaultPackagesBootstrapService"/>. An application that puts objects in front of
/// players — wiki-reader's <c>+wiki</c> object in the master room — ships available and unenabled
/// so the admin chooses it; the handlers and function libraries the portal itself depends on
/// install at boot.
/// </summary>
public static class BundledPackages
{
	/// <summary>
	/// A bundled package, the configured handler object it attaches to (if any), and whether a
	/// new game gets it. An attach-mode package is skipped when its handler is not configured
	/// (there would be no target to resolve <c>{{$http_handler}}</c> / <c>{{$event_handler}}</c>
	/// against); create-mode packages need no such target.
	/// </summary>
	/// <param name="PackageId">Package id, matching the embedded manifest's <c>package:</c>.</param>
	/// <param name="Requires">The configured handler object the package attaches to, if any.</param>
	/// <param name="InstallAtFirstBoot">
	/// Whether bootstrap installs this into a game that does not have it. False ships the package
	/// in the image without installing it — the admin installs it from the bundled source when they
	/// want it. Once installed, bootstrap maintains it either way.
	/// </param>
	/// <param name="Bridge">
	/// Whether this only joins the packages it depends on (a <c>&lt;pkg&gt;-help</c> or <c>&lt;pkg&gt;-config</c>
	/// registration), or belongs with the one it depends on (the World map's tile sets): it is installed wherever all of
	/// them are, as soon as they are, unless the administrator removed it.
	/// </param>
	/// <param name="SuggestAtSetup">
	/// Whether the setup wizard offers it ticked although bootstrap does not install it: a game gets it when its
	/// administrator finishes the wizard, and a game already running is not changed by an upgrade.
	/// </param>
	public readonly record struct Descriptor(
		string PackageId,
		BundledPackageHandler Requires,
		bool InstallAtFirstBoot,
		bool Bridge = false,
		bool SuggestAtSetup = false);

	/// <summary>
	/// Bundled packages in dependency order (a dependency precedes its dependents), which is also
	/// the order the offline catalogue and first-boot install walk them in.
	/// </summary>
	public static readonly IReadOnlyList<Descriptor> All =
	[
		// Available, not installed: administrators opt into the global @editor command.
		new("softcode-editor", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Suggested at setup, not installed at first boot: +compose lets a player without the portal write mail a line at
		// a time, and a running game may already have a command of that name.
		new("mail-composer", BundledPackageHandler.None, InstallAtFirstBoot: false, SuggestAtSetup: true),
		new("http-handler", BundledPackageHandler.Http, InstallAtFirstBoot: true),
		new("profile-handler", BundledPackageHandler.Http, InstallAtFirstBoot: true),
		new("room-contents", BundledPackageHandler.Event, InstallAtFirstBoot: true),
		// The Play sidebar's Channels and Pages, as room-contents is its Here and Exits.
		new("comm-feed", BundledPackageHandler.Event, InstallAtFirstBoot: true),
		// +help before its contributors: scene-help and wiki-reader attach their SRC registration to the
		// librarian, so it has to exist first. The stock helpfiles already promise players a +help,
		// which is why this installs at first boot rather than shipping available-and-unenabled.
		new("plus-help", BundledPackageHandler.None, InstallAtFirstBoot: true),
		// +config after +help, whose librarian carries its topics, and before the packages that register
		// their settings with it.
		new("plus-config", BundledPackageHandler.None, InstallAtFirstBoot: true),
		new("scene", BundledPackageHandler.None, InstallAtFirstBoot: true),
		// Bridges: scene keeps its +help topics and +config settings as its own data, and these register them, so a
		// game that declines +help or +config still runs scenes. Each installs only where both of its halves are.
		new("scene-help", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		new("scene-config", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		// The scene in the room, for the command palette: pushes scene_here as players move. Apart from scene
		// because it needs the event handler and scene does not.
		new("scene-here", BundledPackageHandler.Event, InstallAtFirstBoot: true),
		// Who in the room is typing, for the Play page and any client that sends Client.Typing over GMCP; each
		// player chooses for themselves, on by default. typing-scene passes it on to a scene's members as well.
		new("typing", BundledPackageHandler.Event, InstallAtFirstBoot: true),
		new("typing-help", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		new("typing-config", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		new("typing-scene", BundledPackageHandler.Event, InstallAtFirstBoot: true, Bridge: true),
		// The getting-started checklist at login and in +welcome, and its bridges to +help and +config. onboarding
		// depends on nothing; each bridge installs only where both of its halves are.
		new("onboarding", BundledPackageHandler.Event, InstallAtFirstBoot: true),
		new("onboarding-help", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		new("onboarding-config", BundledPackageHandler.None, InstallAtFirstBoot: true, Bridge: true),
		// Available, not installed: +wiki lands an object in the master room, and a game that
		// never asked for a wiki front end should not find one there after an upgrade.
		new("wiki-reader", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Suggested at setup, not installed at first boot: the job queue adds +job, +request and their kin, which a
		// running game may already have under those names. Its portal page is a separate application package so a game
		// can run the queue in-game only.
		new("jobs", BundledPackageHandler.Http, InstallAtFirstBoot: false, SuggestAtSetup: true),
		new("jobs-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("jobs-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("jobs-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +app and +apps are names a game may already use for its own code, and a game
		// decides for itself how characters are approved. Its portal page is a separate application package, as
		// jobs-app is for jobs.
		new("chargen", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("chargen-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("chargen-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("chargen-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// The checklist's approval step says where the player's application stands.
		new("onboarding-chargen", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: a game chooses whether applications are followed in the job queue, so this joins
		// chargen and jobs only when its administrator installs it, as roster-jobs does for the roster.
		new("chargen-jobs", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("chargen-jobs-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +autoset gives and takes roles on game events, and a game chooses its own roles. It
		// hears PLAYER`CREATE, PLAYER`CONNECT, PLAYER`LINK and the ROLE` events on the event handler.
		new("autoset", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("autoset-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("autoset-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Installed: the stored texts are fixed, so a game renamed after its first boot would still greet players
		// as SharpMUSH; the Messages object reads mudname() each time it is shown.
		new("messages", BundledPackageHandler.None, InstallAtFirstBoot: true),
		// Available, not installed: +safety is a name a game may already use, and a game chooses its own safety tools.
		new("scene-safety", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("scene-safety-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("scene-safety-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +scene/create/copy and +scene/start/copy run a scene in a temporary copy of a room.
		// It hears SCENE`STATUS on the event handler, which removes a copy when its scene ends.
		new("scene-rooms", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("scene-rooms-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: favourite poses and the highlights they make add +scene/fav and its kin to the
		// Scene Logger, and a game chooses whether its players rank poses at all. Its portal page is a separate
		// application package, as jobs-app is for jobs.
		new("highlights", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("highlights-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("highlights-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: the bulletin boards add +bbread and its kin as game commands, and a
		// game that already runs its own board code should not find them taken after an upgrade. Its
		// portal page is a separate application package, as jobs-app is for jobs.
		new("bboards", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("bboards-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("bboards-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("bboards-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Suggested at setup, not installed at first boot: +who and +where are names a running game may already use for
		// its own code.
		new("who-where", BundledPackageHandler.None, InstallAtFirstBoot: false, SuggestAtSetup: true),
		new("who-where-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("who-where-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +color is a name a game may already use for its own code. It sets HEARFORMAT on the
		// Ancestor Player.
		new("colors", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("colors-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("colors-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("colors-scene", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +status is a name a game may already use for its own code. A status shows in
		// who-where's +who.
		new("status", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("status-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("status-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +watch and +friend are names a game may already use for its own code.
		new("watch", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("watch-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("watch-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +finger is a name a game may already use for its own code.
		new("finger", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("finger-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("finger-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: case files are private wiki pages for plots behind +casefile; casefiles-scene files
		// scenes into them and needs the Scene System, and casefiles-app is their portal page.
		new("casefiles", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("casefiles-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("casefiles-scene", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("casefiles-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: lore is who knows what, circles of private wiki pages read by role, behind +lore;
		// lore-help and lore-config put it in +help and +config.
		new("lore", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("lore-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("lore-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +desc, +wear and +remove are names a game may already use for its own code, and it
		// rewrites a character's DESCRIBE.
		new("multidescer", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("multidescer-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("multidescer-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// The portal page for descriptions, as jobs-app is for jobs.
		new("multidescer-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +achievements is a name a game may already use, and a game chooses whether staff
		// award plaques. Its portal page and its profile widget are application packages of their own, and the +finger
		// field a bridge that installs where finger is.
		new("achievements", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("achievements-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("achievements-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("achievements-finger", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("achievements-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("achievements-profile", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +staff and +stafflist are names a game may already use for its own code.
		new("staff", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("staff-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("staff-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: joins staff and status, so +staff shows each staff member's +status.
		new("staff-status", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +census is a name a game may already use for its own code.
		new("census", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("census-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("census-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: joins census and finger, so +census counts by +finger fields.
		new("census-finger", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: joins finger and profile-handler, so the portal profile shows the +finger fields.
		new("finger-profile", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		// Available, not installed: joins census and profile-handler, so the Characters page can show characters by theme.
		new("census-profile", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		// Available, not installed: a game chooses whether characters' pictures show on +finger.
		new("finger-picture", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +time is a name a game may already use for its own code.
		new("time", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("time-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("time-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +info and +journal are names a game may already use for its own code.
		new("info", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("info-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("info-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +health is a staff tool a game turns on when it wants the numbers.
		new("health", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("health-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("health-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: joins health and jobs, so +health shows staff load.
		new("health-jobs", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +rel is a name a game may already use for its own code. It reads finger's fields.
		// relationships-scene adds the last scene together and needs the Scene System; relationships-app (the web on a
		// profile) and relationships-card (a line on the name card) are its portal widgets.
		new("relationships", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("relationships-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("relationships-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("relationships-scene", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("relationships-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("relationships-card", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: it needs the Scene plugin and the time package, and +timeline is a name a game may use.
		new("timeline", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("timeline-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("timeline-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: a game links to Discord only when its administrator sets up a bot.
		new("discord", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: joins game channels to linked Discord channels, so it needs the discord package and
		// the event handler.
		new("discord-channels", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("discord-channels-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("discord-channels-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: publishes scheduled scenes as Discord events, so it needs both plugins and the event
		// handler.
		new("discord-scenes", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("discord-scenes-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("discord-scenes-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: which game events notify a player's phone or browser (@push) is the game's
		// choice, and +notify lands an object in the master room. Its settings page is a separate application
		// package, as jobs-app is for jobs.
		new("notifications", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("notifications-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("notifications-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +group is a name a game may already use for its own code. It hears the ROLE` events on
		// the event handler, so a group's role given by hand makes a member. groups-bboards adds a group's boards,
		// and groups-discord Discord channels only its members see.
		new("groups", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("groups-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("groups-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("groups-bboards", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("groups-discord", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: joins groups and profile-handler, so the Characters page can show characters by group.
		new("groups-profile", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		// Available, not installed: a column in +who with each player's group.
		new("groups-who", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: a roster is for games with characters to hand out, and +roster is a name a
		// game may already use. roster-jobs adds applying through the job queue, for a game that wants that.
		new("roster", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("roster-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("roster-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("roster-jobs", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("roster-jobs-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("roster-jobs-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +avail builds on time, which a game chooses first. availability keeps when
		// characters are free and knows nothing of scenes; scene-availability is the bridge that adds +avail/scene
		// and the scene card's free list where both it and scene are installed. availability-app is its portal page and
		// the card under the scene schedule.
		new("availability", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		new("availability-app", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("availability-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("availability-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("scene-availability", BundledPackageHandler.Http, InstallAtFirstBoot: false),
		// Available, not installed: gmcp sends MUD clients such as Mudlet the standard GMCP modules they draw maps,
		// gauges, inventories and chat windows from; its modules setting turns each on or off. gmcp-mudlet adds what is
		// Mudlet's own (its interface, map and Discord presence). Event handlers on the configured event_handler, as
		// room-contents and comm-feed.
		new("gmcp", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("gmcp-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("gmcp-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("gmcp-mudlet", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("gmcp-mudlet-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("gmcp-mudlet-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: gmcp-beip adds what is BeipMU's own: portraits beside spoken lines, a stat pane and
		// a docked page.
		new("gmcp-beip", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("gmcp-beip-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("gmcp-beip-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: gmcp-mudforge adds what MudForge's graphical map draws on top of gmcp's rooms:
		// people, creatures, doors, buildings, the hour and the weather.
		new("gmcp-mudforge", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("gmcp-mudforge-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("gmcp-mudforge-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: +alts is a name a game may already use for its own code. It hears PLAYER`UNLINK
		// on the event handler, so an account forgets a hidden character that leaves it.
		new("alts", BundledPackageHandler.Event, InstallAtFirstBoot: false),
		new("alts-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("alts-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Joins watch and alts: +watch/alts follows the alts on someone's public list. Listed after both, which it needs.
		new("watch-alts", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: counts an account's public alts as one person in +avail, for a game running both
		// availability and alts that wants it.
		new("availability-alts", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Suggested at setup, not installed at first boot: the portal's World map and its builder, offered ticked to a
		// new game. A running game that never marked a map would show players an empty page after an upgrade.
		new("world-map", BundledPackageHandler.None, InstallAtFirstBoot: false, SuggestAtSetup: true),
		new("world-map-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("world-map-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// A sign on each room of a map where a scene is running.
		new("scene-map", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// The tile sets painted maps are drawn with, one package for each kind of setting. They come with the World map.
		new("tiles-fantasy", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("tiles-modern", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("tiles-scifi", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("tiles-horror", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("tiles-historical", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("tiles-adventure", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("world-grid", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("world-grid-help", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		// Available, not installed: the builder's room graph, a UI package (HTML and JavaScript the portal hosts) that a
		// game turns into a page by creating an application over it.
		new("builder-graph", BundledPackageHandler.None, InstallAtFirstBoot: false),
		// Available, not installed: +help topics as wiki pages. plus-help-wiki makes +help read them. Each system's pages are a
		// package of their own that staff install by hand, so none of these is a bridge that comes with its system.
		new("plus-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("plus-help-wiki-config", BundledPackageHandler.None, InstallAtFirstBoot: false, Bridge: true),
		new("achievements-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("alts-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("autoset-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("availability-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("bboards-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("casefiles-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("census-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("chargen-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("chargen-jobs-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("colors-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("discord-channels-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("discord-scenes-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("finger-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("gmcp-beip-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("gmcp-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("gmcp-mudforge-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("gmcp-mudlet-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("groups-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("health-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("info-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("jobs-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("lore-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("multidescer-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("notifications-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("onboarding-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("plus-config-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("relationships-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("roster-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("roster-jobs-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("scene-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("scene-safety-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("staff-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("status-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("time-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("timeline-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("typing-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("watch-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("who-where-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("wiki-reader-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("world-grid-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
		new("world-map-help-wiki", BundledPackageHandler.None, InstallAtFirstBoot: false),
	];

	/// <summary>
	/// Packages that left this catalogue for the official remote library, by id, each with its folder in that library.
	/// An id goes here in the same change that removes it from <see cref="All"/>: bootstrap then re-points every game's
	/// install of it at the library (<see cref="BundledPackageHandOver"/>), so the package manager keeps offering its
	/// updates instead of reporting a package nothing ships any more.
	/// </summary>
	public static readonly IReadOnlyDictionary<string, string> Moved =
		new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["duties"] = "duties",
			["duties-help"] = "duties-help",
			["duties-config"] = "duties-config",
			["duties-app"] = "duties-app",
			["duties-scene"] = "duties-scene",
			// A setting with radios, not every game's.
			["radio"] = "radio",
			["radio-help"] = "radio-help",
			["radio-config"] = "radio-config",
			["radio-scene"] = "radio-scene",
			// Verse and canon are multi-fandom conventions; the content warning stayed, in scene-safety.
			["scene-verse"] = "scene-verse",
		};

	/// <summary>
	/// Reserved remote name for the catalogue. Never stored in <c>sys_remotes</c> — the packages
	/// API synthesizes it into the remote list and resolves it from embedded resources. Defined in
	/// <see cref="BundledPackageSource"/> because the portal has to recognise it too.
	/// </summary>
	public const string RemoteName = BundledPackageSource.RemoteName;

	/// <inheritdoc cref="BundledPackageSource.SourceRepo"/>
	public const string SourceRepo = BundledPackageSource.SourceRepo;

	/// <inheritdoc cref="BundledPackageSource.SourceCommit"/>
	public const string SourceCommit = BundledPackageSource.SourceCommit;

	/// <summary>True when <paramref name="packageId"/> ships in this build's catalogue.</summary>
	public static bool Contains(string packageId) =>
		All.Any(d => string.Equals(d.PackageId, packageId, StringComparison.OrdinalIgnoreCase));

	/// <inheritdoc cref="BundledPackageSource.IsCatalogueRemote"/>
	public static bool IsCatalogueRemote(string? name) => BundledPackageSource.IsCatalogueRemote(name);

	/// <inheritdoc cref="BundledPackageSource.IsCatalogueSource"/>
	public static bool IsCatalogueSource(string? sourceRepo) => BundledPackageSource.IsCatalogueSource(sourceRepo);

	/// <summary>
	/// The plugins a bundled package names in <c>plugins:</c>: without each of them running, its commands call into
	/// nothing, so it is neither installed nor offered.
	/// </summary>
	public static IReadOnlyList<string> RequiredPlugins(string packageId, IPackageManifestService manifests)
		=> manifests.ParseManifest(ManifestYaml(packageId)) switch
		{
			ParsedPackageManifest parsed => parsed.Manifest.RequiredPlugins,
			_ => []
		};

	/// <summary>The packages a bundled package names in <c>depends:</c>.</summary>
	public static IReadOnlyList<string> Dependencies(string packageId, IPackageManifestService manifests)
		=> manifests.ParseManifest(ManifestYaml(packageId)) switch
		{
			ParsedPackageManifest parsed => [.. parsed.Manifest.Dependencies.Select(d => d.PackageId)],
			_ => []
		};

	/// <summary>
	/// The README a bundled package ships, in Markdown: its <c>examples/packages/&lt;id&gt;/README.md</c> when this
	/// build embeds one, else one written from <paramref name="manifest"/> — what it is, whether a new game gets it,
	/// what it needs and what it creates.
	/// </summary>
	public static string Readme(Descriptor descriptor, PackageManifest manifest) =>
		EmbeddedReadme(descriptor.PackageId) switch
		{
			string readme => readme,
			NotFound => DescribedReadme(descriptor, manifest)
		};

	/// <summary>The README of <paramref name="copy"/>, whose manifest is <paramref name="manifest"/>: its own, or one written from the manifest.</summary>
	public static string Readme(Descriptor descriptor, PackageManifest manifest, BundledPackageCopy copy) =>
		copy.Readme ?? DescribedReadme(descriptor, manifest);

	/// <summary>The <c>README.md</c> embedded beside a bundled package's manifest, or <see cref="NotFound"/>.</summary>
	public static Found<string> EmbeddedReadme(string packageId)
	{
		using var stream = Assembly.GetExecutingAssembly()
			.GetManifestResourceStream($"SharpMUSH.Server.BundledPackages.{packageId}.README.md");
		if (stream is null)
		{
			return new NotFound();
		}

		using var buffer = new MemoryStream();
		stream.CopyTo(buffer);
		return PackageReadme.Decode(buffer.ToArray());
	}

	private static string DescribedReadme(Descriptor descriptor, PackageManifest manifest)
	{
		var lines = new List<string>
		{
			$"# {manifest.Name} {manifest.Version}",
			"",
			manifest.Description,
			"",
			descriptor.InstallAtFirstBoot
				? "Installed at a new game's first boot unless declined."
				: "Shipped with this server and not installed automatically."
		};

		if (manifest.Dependencies.Count > 0)
		{
			lines.Add("");
			lines.Add("## Requires");
			lines.AddRange(manifest.Dependencies.Select(d => $"- `{d.PackageId}` {d.Constraint}"));
		}

		if (manifest.RequiredPlugins.Count > 0)
		{
			lines.Add("");
			lines.Add("## Plugins");
			lines.AddRange(manifest.RequiredPlugins.Select(p => $"- `{p}`"));
		}

		// An attach entry adds attributes to an object the package does not create.
		var created = manifest.Objects.Where(o => !o.IsAttach).ToList();
		if (created.Count > 0)
		{
			lines.Add("");
			lines.Add("## Creates");
			lines.AddRange(created.Select(o => $"- {(string.IsNullOrEmpty(o.Name) ? o.Ref : o.Name)} (`{o.Type}`)"));
		}

		return string.Join('\n', lines);
	}

	/// <summary>The descriptor of the bundled package <paramref name="packageId"/>, or <see cref="NotFound"/>.</summary>
	public static Found<Descriptor> Find(string packageId) =>
		All.FirstOrDefault(d => string.Equals(d.PackageId, packageId, StringComparison.OrdinalIgnoreCase)) switch
		{
			{ PackageId: not null } descriptor => descriptor,
			_ => new NotFound()
		};

	/// <summary>
	/// The files a bundled package carries beside its manifest, such as a UI package's HTML and scripts, read from the
	/// resources this build embeds as <c>SharpMUSH.Server.BundledPackages.&lt;id&gt;.files.&lt;path&gt;</c>, with each <c>/</c> of the
	/// path written as a dot: a README's <c>shots/sheet.webp</c> is <c>&lt;id&gt;.files.shots.sheet.webp</c>.
	/// </summary>
	public static IPackageFileSource Files(string packageId) => new EmbeddedFiles(packageId);

	private sealed class EmbeddedFiles(string packageId) : IPackageFileSource
	{
		public async Task<byte[]?> ReadFileAsync(string path, CancellationToken cancellationToken = default)
		{
			if (PackageFilePath.Normalize(path) is not { } normalized)
			{
				return null;
			}

			await using var stream = Assembly.GetExecutingAssembly()
				.GetManifestResourceStream($"SharpMUSH.Server.BundledPackages.{packageId}.files.{normalized.Replace('/', '.')}");
			if (stream is null)
			{
				return null;
			}

			using var buffer = new MemoryStream();
			await stream.CopyToAsync(buffer, cancellationToken);
			return buffer.ToArray();
		}
	}

	/// <summary>The raw YAML of one bundled package manifest (embedded resource).</summary>
	public static string ManifestYaml(string packageId)
	{
		var resource = $"SharpMUSH.Server.BundledPackages.{packageId}.package.yaml";
		using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
			?? throw new InvalidOperationException($"Bundled resource '{resource}' not found.");
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}
}
