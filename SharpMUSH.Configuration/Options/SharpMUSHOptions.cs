namespace SharpMUSH.Configuration.Options;

public record SharpMUSHOptions
{
	public required AttributeOptions Attribute { get; init; }
	public required ChatOptions Chat { get; init; }
	public required CommandOptions Command { get; init; }
	public required CompatibilityOptions Compatibility { get; init; }
	public required CosmeticOptions Cosmetic { get; init; }
	public required CostOptions Cost { get; init; }
	public required DatabaseOptions Database { get; init; }
	public required DumpOptions Dump { get; init; }
	public required FileOptions File { get; init; }
	public required FlagOptions Flag { get; init; }
	public required FunctionOptions Function { get; init; }
	public required LimitOptions Limit { get; init; }
	public required LogOptions Log { get; init; }
	public required NetOptions Net { get; init; }
	public required DebugOptions Debug { get; init; }
	public required AliasOptions Alias { get; init; }
	public required RestrictionOptions Restriction { get; init; }
	public required BannedNamesOptions BannedNames { get; init; }
	public required SitelockRulesOptions SitelockRules { get; init; }
	public required AsciiTranslationsOptions AsciiTranslations { get; init; }
	public required MsspOptions Mssp { get; init; }
	public required WarningOptions Warning { get; init; }
	public required TextFileOptions TextFile { get; init; }
	public required WikiOptions Wiki { get; init; }
	public OnboardingOptions Onboarding { get; init; } = new();
	public GalleryOptions Gallery { get; init; } = new();
	public OAuthOptions OAuth { get; init; } = new();

	/// <summary>
	/// The one place a shipped default is written down.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Everything else that needs a default reads it from here: <c>OptionsService.Default()</c> (the
	/// configuration a fresh world is created with), <c>ReadPennMushConfig.Create</c>'s fallbacks (what
	/// an option means when a PennMUSH <c>mush.cnf</c> does not mention it) and the test harness'
	/// <c>TestSharpMushOptions.Create</c>. They used to state their own values and had diverged on
	/// fourteen options, so the same game behaved differently depending on how it was first created —
	/// <c>max_depth</c> was 50 in a new world and 10 in an imported one.
	/// </para>
	/// <para>
	/// A default therefore belongs here, and option records declare no constructor-parameter defaults:
	/// every argument below is required, so leaving one out is a compile error rather than a value
	/// silently taken from a second copy (#1246). A compile-time constant wanted elsewhere is a named
	/// <c>const</c> on the record that this passes explicitly (<see cref="WikiOptions.DefaultLocaleFallback"/>).
	/// The only other defaults are the property initializers on options that are not constructor
	/// parameters (<see cref="LimitOptions.GlobalQueueLimit"/>), which this inherits rather than restates.
	/// <c>ConfigurationDefaultsTests</c> holds both rules.
	/// </para>
	/// <para>
	/// A method rather than a property because the configuration source generators enumerate this
	/// record's properties to find the option categories, and a static one would be read as a
	/// twenty-fifth category.
	/// </para>
	/// </remarks>
	public static SharpMUSHOptions Default() => new()
	{
		Attribute = new AttributeOptions(
			ADestroy: false,
			AMail: false,
			EmptyAttributes: true,
			GenderAttribute: "SEX",
			PlayerAHear: true,
			PlayerListen: true,
			ReadRemoteDesc: false,
			ReverseShs: true,
			RoomConnects: true,
			Startups: true,
			ObjectivePronounAttribute: null,
			PossessivePronounAttribute: null,
			SubjectivePronounAttribute: null,
			AbsolutePossessivePronounAttribute: null
		),
		Chat = new ChatOptions(
			ChannelCost: 1000,
			ChannelTitleLength: 80,
			ChatTokenAlias: '+',
			MaxChannels: 200,
			MaxPlayerChannels: 0,
			NoisyCEmit: false,
			UseMuxComm: true,
			PageLog: true,
			PageLogRetentionDays: -1
		),
		Command = new CommandOptions(
			DestroyPossessions: true,
			FullInvisibility: false,
			LinkToObject: true,
			NoisyWhisper: false,
			OwnerQueues: false,
			PossessiveGet: true,
			PossessiveGetD: false,
			ProbateJudge: 1,
			ReallySafe: true,
			WizardNoAEnter: false
		),
		Compatibility = new CompatibilityOptions(
			NullEqualsZero: true,
			SilentPEmit: false,
			TinyBooleans: false,
			TinyMath: false,
			TinyTrimFun: false,
			ParenGroups: false,
			HttpQRegisters: false,
			MuxLogic: false,
			MuxJustify: false,
			MuxCollation: false,
			InnermostTokens: false,
			RhostEdit: false,
			RhostLattr: false,
			RhostPrintf: false,
			RhostMapArgs: false,
			SidefxFlag: false,
			RhostList: false,
			Dialect: null,
			MuxQueueFunctions: false,
			RhostLrooms: false,
			MuxQuiet: false,
			MuxFunctionCaller: false,
			MapsqlSync: false
		),
		Cosmetic = new CosmeticOptions(
			AnnounceConnects: true,
			AnsiNames: true,
			ChatStripQuote: true,
			LayoutBorder: "double",
			LayoutTheme: "sharpmush",
			ImageHosts: "any",
			ImageHostList: "",
			PortalLogo: "",
			PortalFavicon: "",
			CommaExitList: true,
			CountAll: false,
			ExaminePublicAttributes: true,
			FlagsOnExamine: true,
			FloatPrecision: 6,
			MoneyPlural: "Pennies",
			MoneySingular: "Penny",
			MonikerList: MonikerPlaces.Default,
			OnlyAsciiInNames: true,
			PageAliases: false,
			PlayerNameSpaces: true,
			// The wall prefixes are notice leads, as the [GAME] notices are: [ADMIN], [ANNOUNCEMENT] and [BROADCAST],
			// bold in the reader's info colour. Stored text (ConfigMarkup), pinned by ConfigMarkupTests.
			RoyaltyWallPrefix: """{"t":"[ADMIN]","p":[null,[{"k":"html","h":"span","a":"aria-hidden=\"true\""},{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}],[{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}]],"r":[1,1,5,2,1,1]}""",
			WallPrefix: """{"t":"[ANNOUNCEMENT]","p":[null,[{"k":"html","h":"span","a":"aria-hidden=\"true\""},{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}],[{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}]],"r":[1,1,12,2,1,1]}""",
			WizardWallPrefix: """{"t":"[BROADCAST]","p":[null,[{"k":"html","h":"span","a":"aria-hidden=\"true\""},{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}],[{"k":"html","h":"span","a":"class=\"notice\""},{"k":"ansi","bo":1},{"k":"html","h":"span","a":"class=\"tone tone-info\" color=\"14\""}]],"r":[1,1,9,2,1,1]}"""
		),
		Cost = new CostOptions(
			ExitCost: 1,
			FindCost: 100,
			LinkCost: 1,
			ObjectCost: 10,
			QueueCost: 10,
			QuotaCost: 1,
			RoomCost: 10
		),
		// The ancestor and handler objects are the ones Migration_CreateDatabase seeds: #3 Ancestor
		// Room, #4 Ancestor Player, #5 Ancestor Exit, #6 Ancestor Thing, #7 Package Manager,
		// #8 HTTP Handler, #9 Event Handler. A -1 in a config file disables that ancestor.
		Database = new DatabaseOptions(
			AncestorRoom: 3,
			AncestorPlayer: 4,
			AncestorExit: 5,
			AncestorThing: 6,
			BaseRoom: 0,
			DefaultHome: 0,
			EventHandler: 9,
			// PennMUSH's exits_connect_rooms defaults to 0 (conf.c:1285).
			ExitsConnectRooms: false,
			HttpHandler: 8,
			PackageManager: DatabaseOptions.SeededPackageManager,
			HttpRequestsPerSecond: 60,
			MasterRoom: 2,
			PlayerStart: 0,
			ZoneControlZmpOnly: true,
			AllowBrowserCode: false,
			MessagesObject: null
		),
		Debug = new DebugOptions(
			DebugSharpParser: false,
			ParserPredictionMode: ParserPredictionMode.TwoStage
		),
		Dump = new DumpOptions(
			PurgeInterval: "10m1s",
			DumpMessage: "Backing up the database.",
			DumpComplete: "Backup complete.",
			DumpWarning5Min: "",
			DumpWarning1Min: "",
			RecoverKeepPlayers: RecoverRetention.Forever,
			RecoverKeepObjects: RecoverRetention.ObjectsDefault
		),
		File = new FileOptions(
			AccessFile: "access.cnf",
			// The colours file is JSON — SharpMUSH.Configuration ships colors.json — not a cnf.
			ColorsFile: "colors.json",
			DictionaryFile: null,
			NamesFile: "names.cnf",
			SSLCADirectory: null,
			SSLCAFile: null,
			SSLCertificateFile: null,
			SSLPrivateKeyFile: null
		),
		Flag = new FlagOptions(
			ChannelFlags: FlagOptions.Defaults.Split(FlagOptions.Defaults.Channel),
			ExitFlags: FlagOptions.Defaults.Split(FlagOptions.Defaults.Exit),
			PlayerFlags: FlagOptions.Defaults.Split(FlagOptions.Defaults.Player),
			RoomFlags: FlagOptions.Defaults.Split(FlagOptions.Defaults.Room),
			ThingFlags: FlagOptions.Defaults.Split(FlagOptions.Defaults.Thing)
		),
		Function = new FunctionOptions(
			FunctionSideEffects: true,
			SaferUserFunctions: true
		),
		Limit = new LimitOptions(
			// Not PennMUSH's 100 (game/mushcnf.dst). Penn's call_limit counts every recursive
			// process_expression call — each bracket, argument and attribute body (src/parse.c:2128) —
			// while this counts function and attribute frames only, about a third as many for the same
			// code. At 100 it would trip before function_recursion_limit, so plain self-recursion
			// (&X me=[u(me/X)]) would say CALL LIMIT EXCEEDED where Penn says FUNCTION RECURSION LIMIT
			// EXCEEDED.
			CallLimit: 1000,
			ChunkMigrate: 150,
			ConnectFailLimit: 10,
			// PennMUSH ships 25000. Listings written in softcode, such as a hundred bulletin boards, need more.
			// queue_entry_cpu_time still stops a command that runs too long.
			FunctionInvocationLimit: 100000,
			// PennMUSH's shipped game/mushcnf.dst: function_recursion_limit 50, max_named_qregs 50.
			FunctionRecursionLimit: 50,
			GuestPaycheck: 0,
			IdleTimeout: 0,
			KeepaliveTimeout: 300,
			MaxAttributeValueLength: 65536,
			MailLimit: 300,
			MaxAliases: 3,
			MaxAttributesPerObj: 100000,
			MaxDbReference: null,
			// PennMUSH's max_depth defaults to 10 (conf.c:1321).
			MaxDepth: 10,
			MaxGuestPennies: 1000000000,
			MaxGuests: -1,
			MaxLogins: 0,
			MaxNamedQRegisters: 50,
			MaxParents: 10,
			MaxPennies: 1000000000,
			Paycheck: 50,
			// PennMUSH's player_name_len defaults to 15 (conf.c:1327).
			PlayerNameLen: 15,
			PlayerQueueLimit: 100,
			QueueChunk: 3,
			// Not Penn's 1500: this is an elapsed-time budget that also spends on database and HTTP
			// waits, not CPU time (help execution budget).
			QueueEntryCpuTime: LimitOptions.DefaultQueueEntryCpuTime,
			QueueLoss: 63,
			StartingMoney: 150,
			StartingQuota: 20,
			UnconnectedIdleTimeout: 300,
			UseQuota: true,
			WhisperLoudness: 100
		),
		Log = new LogOptions(
			CheckpointLog: "log/checkpoint.log",
			CommandLog: "log/command.log",
			ConnectLog: "log/connect.log",
			ErrorLog: "log/netmush.log",
			LogCommands: false,
			LogForces: true,
			MemoryCheck: false,
			TraceLog: "log/trace.log",
			UseConnLog: true,
			UseSyslog: false,
			WizardLog: "log/wizard.log"
		),
		Net = new NetOptions(
			Guests: true,
			IpAddr: null,
			JsonUnsafeUnescape: false,
			Logins: true,
			MediaBaseUrl: null,
			MudName: "SharpMUSH",
			MudUrl: null,
			// SharpMUSH-only; MXP is negotiated per client, so this only says whether to offer it.
			Mxp: true,
			PlayerCreation: true,
			// The connection server's defaults; it reports its own ports when it starts (TelnetListenersMessage).
			Port: 4201,
			PortalPort: 5117,
			// PennMUSH's support_pueblo defaults to 0 (conf.c:1247), as does the shipped mushcnf.dst.
			Pueblo: true,
			SslPortalPort: 7296,
			SocketFile: "netmush.sock",
			SqlHost: null,
			SqlPlatform: null,
			SqlDatabase: null,
			SqlUsername: null,
			SslIpAddr: null,
			SslPort: 0,
			SslRequireClientCert: false,
			UseDns: true,
			UseWebsockets: true,
			WebsocketUrl: "/wsclient",
			NegotiationWaitMilliseconds: 400
		),
		Alias = AliasOptions.Default,
		Restriction = new RestrictionOptions(
			// PennMUSH's shipped restrict.cnf: WARN_ON_MISSING stays off until a game enables it.
			CommandRestrictions: new Dictionary<string, string[]> { ["WARN_ON_MISSING"] = ["nobody"] },
			FunctionRestrictions: new Dictionary<string, string[]>()
		),
		// Seeded examples, so a new game shows what these two look like rather than an empty page.
		// An imported game keeps its own names.cnf and access.cnf, so ReadPennMushConfig starts both
		// empty instead; ConfigurationDefaultsTests records that as the one deliberate difference.
		// "me", "here" and "the" read as something else when a name is matched, so no player takes them.
		BannedNames = new BannedNamesOptions(
			BannedNames: ["Guest", "Admin", "Wizard", "me", "here", "the"]
		),
		SitelockRules = new SitelockRulesOptions(
			Rules: new Dictionary<string, string[]>
			{
				{ "*.example.com", ["!connect", "!create", "!guest"] },
				{ "192.168.1.*", ["register"] },
				{ "trusted.domain.org", ["connect", "create", "guest"] }
			}
		),
		AsciiTranslations = new AsciiTranslationsOptions(
			Translations: new Dictionary<string, string>()
		),
		Mssp = new MsspOptions(
			Variables: new Dictionary<string, string[]>
			{
				// The SharpMUSH test server, so a crawler that finds a new game also finds it.
				{ "REFERRAL", ["telnet.sharpmush.com 4201"] }
			}
		),
		Warning = new WarningOptions(
			WarnInterval: "1h"
		),
		TextFile = new TextFileOptions(
			TextFilesDirectory: "TextFiles",
			EnableMarkdownRendering: true,
			CacheOnStartup: true
		),
		Wiki = new WikiOptions(
			DefaultLocale: WikiOptions.DefaultLocaleFallback
		)
	};
};
