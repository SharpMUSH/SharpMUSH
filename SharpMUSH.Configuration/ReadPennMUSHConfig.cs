using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Mssp;
using SharpMUSH.Configuration.Options;
using System.Text.RegularExpressions;
using FileOptions = SharpMUSH.Configuration.Options.FileOptions;

namespace SharpMUSH.Configuration;

public static partial class ReadPennMushConfig
{
	/// <summary>
	/// Reads a PennMUSH <c>mush.cnf</c> into the engine's configuration. Every option the file does not
	/// mention keeps the value <see cref="Options.SharpMUSHOptions.Default()"/> gives it, which is the one
	/// place a shipped default is written down — this used to restate all of them and had drifted from
	/// the default on fourteen options, so a world imported from a <c>mush.cnf</c> was not the world a
	/// fresh <c>@config</c> described.
	/// </summary>
	public static SharpMUSHOptions Create(string configFile) => Import(configFile).Options;

	/// <summary>
	/// Reads a PennMUSH <c>mush.cnf</c> as <see cref="Create"/> does, and says which of its lines could
	/// not be carried over. PennMUSH's <c>config_file_startup</c> (<c>src/conf.c</c>) follows
	/// <c>include</c> lines, and the shipped <c>mush.cnf</c> keeps every <c>restrict_command</c> in the
	/// <c>restrict.cnf</c> it includes; reading neither lost all of a game's command restrictions.
	/// </summary>
	/// <param name="configFile">The <c>mush.cnf</c> to read.</param>
	/// <param name="followIncludes">
	/// False for a file that did not come from the server's own disk, such as one uploaded through the
	/// portal: its <c>include</c> lines are reported rather than followed, so it cannot name a file on
	/// the server and have that file's settings read back into the configuration.
	/// </param>
	/// <param name="dialect">
	/// The server that wrote the file. A TinyMUX or RhostMUSH directive that names a SharpMUSH option under another
	/// name (<see cref="ConfigurationDirectives"/>) is read as that option.
	/// </param>
	public static PennMushConfigImport Import(string configFile, bool followIncludes = true,
		ConfigurationDialect dialect = ConfigurationDialect.PennMUSH)
		=> Import(configFile, followIncludes ? IncludeSource.Disk : IncludeSource.Refused, null, dialect);

	/// <summary>
	/// Reads an uploaded <c>mush.cnf</c>, <c>netmux.conf</c> or <c>netrhost.conf</c> as <see cref="Import(string, bool, ConfigurationDialect)"/>
	/// does, following each <c>include</c> line into the file of that name among <paramref name="uploadedIncludes"/>, never
	/// into a file on the server. An include is matched by its file name alone, so <c>include game/alias.conf</c> reads an
	/// uploaded <c>alias.conf</c>. An include that names no uploaded file is reported by name.
	/// </summary>
	/// <param name="configFile">The uploaded configuration, written to a private file.</param>
	/// <param name="uploadedIncludes">The other files uploaded with it, by file name, with their text.</param>
	/// <param name="dialect">The server that wrote the file.</param>
	public static PennMushConfigImport Import(string configFile, IReadOnlyDictionary<string, string> uploadedIncludes,
		ConfigurationDialect dialect = ConfigurationDialect.PennMUSH)
	{
		// The indexer, not ToDictionary: two uploads whose names differ only in case or directory keep the later one.
		var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var (name, content) in uploadedIncludes)
		{
			byName[IncludedFileName(name)] = content;
		}

		return Import(configFile, IncludeSource.Uploaded, byName, dialect);
	}

	/// <summary>Where an <c>include</c> line's file is read from.</summary>
	private enum IncludeSource
	{
		/// <summary>Beside the file that names it, on the server's disk.</summary>
		Disk,

		/// <summary>Nowhere: the line is reported.</summary>
		Refused,

		/// <summary>Among the files uploaded with the configuration, by file name.</summary>
		Uploaded
	}

	private static PennMushConfigImport Import(string configFile, IncludeSource includes,
		IReadOnlyDictionary<string, string>? uploaded, ConfigurationDialect dialect)
	{
		List<string> skipped = [];
		var text = ReadWithIncludes(configFile, File.ReadAllLines(configFile), skipped, includes, uploaded)
			.Select(line => DirectiveName(line) is { } name && ConfigurationDirectives.PennName(name, dialect) is var penn && penn != name
				? penn + line.TrimStart()[name.Length..]
				: line)
			.ToList();

		var propertyDictionary = ConfigMetadata.PropertyToAttributeName;
		var configDictionary = ConfigMetadata.AttributeToPropertyName.Keys
			.ToDictionary(key => key, _ => string.Empty);

		var splitter = KeyValueSplittingRegex();

		// PennMUSH's cf_flag (src/conf.c) appends each line of a flag option to what earlier lines set,
		// so the shipped mushcnf.dst can give player_flags as three lines (enter_ok, ansi, no_command).
		// Every other option takes its last line.
		HashSet<string> accumulating =
		[
			propertyDictionary[nameof(FlagOptions.PlayerFlags)],
			propertyDictionary[nameof(FlagOptions.RoomFlags)],
			propertyDictionary[nameof(FlagOptions.ExitFlags)],
			propertyDictionary[nameof(FlagOptions.ThingFlags)],
			propertyDictionary[nameof(FlagOptions.ChannelFlags)]
		];

		// Keys the configuration file names but SharpMUSH has no option for are ignored: a PennMUSH
		// mush.cnf carries plenty of them (chunk_swap_file, forking_dump, compress_program...). The
		// lookup has to be a miss rather than an indexer, because the previous prefix filter admitted
		// any line merely starting with a known key and then indexed the unknown one.
		foreach (var groups in text
							 .Select(line => splitter.Match(line.Trim()))
							 .Where(match => match.Success)
							 .Select(match => match.Groups)
							 .Where(groups => configDictionary.ContainsKey(groups["Key"].Value)))
		{
			var key = groups["Key"].Value;
			var value = WithoutComment(groups["Value"].Value, afterSpaceOnly: true);
			configDictionary[key] = accumulating.Contains(key) && configDictionary[key].Length > 0
				? $"{configDictionary[key]} {value}"
				: value;
		}

		var directives = text.SelectMany(line => DirectiveName(line) is { } name
				? [(name, DirectiveValue(line), line)]
				: Array.Empty<(string, string, string)>())
			.ToList();
		var aliases = AliasDirectives.Read(directives, dialect, skipped);
		List<string> review = [];
		var access = AccessDirectives.Read(directives, dialect, skipped, review);

		var d = SharpMUSHOptions.Default();

		var work = new SharpMUSHOptions()
		{
			Attribute = new AttributeOptions(
				Boolean(Get(nameof(AttributeOptions.ADestroy)), d.Attribute.ADestroy),
				Boolean(Get(nameof(AttributeOptions.AMail)), d.Attribute.AMail),
				Boolean(Get(nameof(AttributeOptions.PlayerListen)), d.Attribute.PlayerListen),
				Boolean(Get(nameof(AttributeOptions.PlayerAHear)), d.Attribute.PlayerAHear),
				Boolean(Get(nameof(AttributeOptions.Startups)), d.Attribute.Startups),
				Boolean(Get(nameof(AttributeOptions.ReadRemoteDesc)), d.Attribute.ReadRemoteDesc),
				Boolean(Get(nameof(AttributeOptions.RoomConnects)), d.Attribute.RoomConnects),
				Boolean(Get(nameof(AttributeOptions.ReverseShs)), d.Attribute.ReverseShs),
				Boolean(Get(nameof(AttributeOptions.EmptyAttributes)), d.Attribute.EmptyAttributes),
				String(Get(nameof(AttributeOptions.GenderAttribute)), d.Attribute.GenderAttribute),
				String(Get(nameof(AttributeOptions.PossessivePronounAttribute)), d.Attribute.PossessivePronounAttribute),
				String(Get(nameof(AttributeOptions.AbsolutePossessivePronounAttribute)), d.Attribute.AbsolutePossessivePronounAttribute),
				String(Get(nameof(AttributeOptions.ObjectivePronounAttribute)), d.Attribute.ObjectivePronounAttribute),
				String(Get(nameof(AttributeOptions.SubjectivePronounAttribute)), d.Attribute.SubjectivePronounAttribute)
			),
			Chat = new ChatOptions(
				Get(nameof(ChatOptions.ChatTokenAlias)).FirstOrDefault(d.Chat.ChatTokenAlias),
				Boolean(Get(nameof(ChatOptions.UseMuxComm)), d.Chat.UseMuxComm),
				UnsignedInteger(Get(nameof(ChatOptions.MaxChannels)), d.Chat.MaxChannels),
				UnsignedInteger(Get(nameof(ChatOptions.MaxPlayerChannels)), d.Chat.MaxPlayerChannels),
				UnsignedInteger(Get(nameof(ChatOptions.ChannelCost)), d.Chat.ChannelCost),
				Boolean(Get(nameof(ChatOptions.NoisyCEmit)), d.Chat.NoisyCEmit),
				UnsignedInteger(Get(nameof(ChatOptions.ChannelTitleLength)), d.Chat.ChannelTitleLength),
				Boolean(Get(nameof(ChatOptions.PageLog)), d.Chat.PageLog),
				Integer(Get(nameof(ChatOptions.PageLogRetentionDays)), d.Chat.PageLogRetentionDays)
			),
			Command = new CommandOptions(
				Boolean(Get(nameof(CommandOptions.NoisyWhisper)), d.Command.NoisyWhisper),
				Boolean(Get(nameof(CommandOptions.PossessiveGet)), d.Command.PossessiveGet),
				Boolean(Get(nameof(CommandOptions.PossessiveGetD)), d.Command.PossessiveGetD),
				Boolean(Get(nameof(CommandOptions.LinkToObject)), d.Command.LinkToObject),
				Boolean(Get(nameof(CommandOptions.OwnerQueues)), d.Command.OwnerQueues),
				Boolean(Get(nameof(CommandOptions.FullInvisibility)), d.Command.FullInvisibility),
				Boolean(Get(nameof(CommandOptions.WizardNoAEnter)), d.Command.WizardNoAEnter),
				Boolean(Get(nameof(CommandOptions.ReallySafe)), d.Command.ReallySafe),
				Boolean(Get(nameof(CommandOptions.DestroyPossessions)), d.Command.DestroyPossessions),
				RequiredDatabaseReference(Get(nameof(CommandOptions.ProbateJudge)), d.Command.ProbateJudge)
			)
			{
				SmartQuoteSay = Boolean(Get(nameof(CommandOptions.SmartQuoteSay)), d.Command.SmartQuoteSay)
			},
			Compatibility = new CompatibilityOptions(
				Boolean(Get(nameof(CompatibilityOptions.NullEqualsZero)), d.Compatibility.NullEqualsZero),
				Boolean(Get(nameof(CompatibilityOptions.TinyBooleans)), d.Compatibility.TinyBooleans),
				Boolean(Get(nameof(CompatibilityOptions.TinyTrimFun)), d.Compatibility.TinyTrimFun),
				Boolean(Get(nameof(CompatibilityOptions.TinyMath)), d.Compatibility.TinyMath),
				Boolean(Get(nameof(CompatibilityOptions.SilentPEmit)), d.Compatibility.SilentPEmit),
				Boolean(Get(nameof(CompatibilityOptions.ParenGroups)), d.Compatibility.ParenGroups),
				Boolean(Get(nameof(CompatibilityOptions.HttpQRegisters)), d.Compatibility.HttpQRegisters),
				Boolean(Get(nameof(CompatibilityOptions.MuxLogic)), d.Compatibility.MuxLogic),
				Boolean(Get(nameof(CompatibilityOptions.MuxJustify)), d.Compatibility.MuxJustify),
				Boolean(Get(nameof(CompatibilityOptions.MuxCollation)), d.Compatibility.MuxCollation),
				Boolean(Get(nameof(CompatibilityOptions.InnermostTokens)), d.Compatibility.InnermostTokens),
				Boolean(Get(nameof(CompatibilityOptions.RhostEdit)), d.Compatibility.RhostEdit),
				Boolean(Get(nameof(CompatibilityOptions.RhostLattr)), d.Compatibility.RhostLattr),
				Boolean(Get(nameof(CompatibilityOptions.RhostPrintf)), d.Compatibility.RhostPrintf),
				Boolean(Get(nameof(CompatibilityOptions.RhostMapArgs)), d.Compatibility.RhostMapArgs),
				Boolean(Get(nameof(CompatibilityOptions.SidefxFlag)), d.Compatibility.SidefxFlag),
				Boolean(Get(nameof(CompatibilityOptions.RhostList)), d.Compatibility.RhostList),
				String(Get(nameof(CompatibilityOptions.Dialect)), d.Compatibility.Dialect)?.Trim().ToLowerInvariant(),
				Boolean(Get(nameof(CompatibilityOptions.MuxQueueFunctions)), d.Compatibility.MuxQueueFunctions),
				Boolean(Get(nameof(CompatibilityOptions.RhostLrooms)), d.Compatibility.RhostLrooms),
				Boolean(Get(nameof(CompatibilityOptions.MuxQuiet)), d.Compatibility.MuxQuiet),
				Boolean(Get(nameof(CompatibilityOptions.MuxFunctionCaller)), d.Compatibility.MuxFunctionCaller),
				Boolean(Get(nameof(CompatibilityOptions.MapsqlSync)), d.Compatibility.MapsqlSync)
			)
			{
				ProtectionFlags = Boolean(Get(nameof(CompatibilityOptions.ProtectionFlags)), d.Compatibility.ProtectionFlags),
				AttributeEvalFlags = Boolean(Get(nameof(CompatibilityOptions.AttributeEvalFlags)), d.Compatibility.AttributeEvalFlags),
				MuxArguments = Boolean(Get(nameof(CompatibilityOptions.MuxArguments)), d.Compatibility.MuxArguments),
				SpaceCompress = Boolean(Get(nameof(CompatibilityOptions.SpaceCompress)), d.Compatibility.SpaceCompress)
			},
			Cosmetic = new CosmeticOptions(
				RequiredString(Get(nameof(CosmeticOptions.MoneySingular)), d.Cosmetic.MoneySingular).Trim(),
				RequiredString(Get(nameof(CosmeticOptions.MoneyPlural)), d.Cosmetic.MoneyPlural).Trim(),
				Boolean(Get(nameof(CosmeticOptions.PlayerNameSpaces)), d.Cosmetic.PlayerNameSpaces),
				Boolean(Get(nameof(CosmeticOptions.AnsiNames)), d.Cosmetic.AnsiNames),
				Boolean(Get(nameof(CosmeticOptions.OnlyAsciiInNames)), d.Cosmetic.OnlyAsciiInNames),
				MonikerPlaces.Normalize(Message(nameof(CosmeticOptions.MonikerList), d.Cosmetic.MonikerList)),
				UnsignedInteger(Get(nameof(CosmeticOptions.FloatPrecision)), d.Cosmetic.FloatPrecision),
				Boolean(Get(nameof(CosmeticOptions.CommaExitList)), d.Cosmetic.CommaExitList),
				Boolean(Get(nameof(CosmeticOptions.CountAll)), d.Cosmetic.CountAll),
				Boolean(Get(nameof(CosmeticOptions.PageAliases)), d.Cosmetic.PageAliases),
				Boolean(Get(nameof(CosmeticOptions.FlagsOnExamine)), d.Cosmetic.FlagsOnExamine),
				Boolean(Get(nameof(CosmeticOptions.ExaminePublicAttributes)), d.Cosmetic.ExaminePublicAttributes),
				RequiredString(Get(nameof(CosmeticOptions.WizardWallPrefix)), d.Cosmetic.WizardWallPrefix).Trim(),
				RequiredString(Get(nameof(CosmeticOptions.RoyaltyWallPrefix)), d.Cosmetic.RoyaltyWallPrefix).Trim(),
				RequiredString(Get(nameof(CosmeticOptions.WallPrefix)), d.Cosmetic.WallPrefix).Trim(),
				Boolean(Get(nameof(CosmeticOptions.AnnounceConnects)), d.Cosmetic.AnnounceConnects),
				Boolean(Get(nameof(CosmeticOptions.ChatStripQuote)), d.Cosmetic.ChatStripQuote),
				RequiredString(Get(nameof(CosmeticOptions.LayoutBorder)), d.Cosmetic.LayoutBorder).Trim().ToLowerInvariant(),
				String(Get(nameof(CosmeticOptions.LayoutTheme)), d.Cosmetic.LayoutTheme)?.Trim() ?? string.Empty,
				RequiredString(Get(nameof(CosmeticOptions.ImageHosts)), d.Cosmetic.ImageHosts).Trim().ToLowerInvariant(),
				String(Get(nameof(CosmeticOptions.ImageHostList)), d.Cosmetic.ImageHostList)?.Trim() ?? string.Empty,
				String(Get(nameof(CosmeticOptions.PortalLogo)), d.Cosmetic.PortalLogo)?.Trim() ?? string.Empty,
				String(Get(nameof(CosmeticOptions.PortalFavicon)), d.Cosmetic.PortalFavicon)?.Trim() ?? string.Empty
			)
			{
				MaxPictureColumns = Integer(Get(nameof(CosmeticOptions.MaxPictureColumns)), d.Cosmetic.MaxPictureColumns),
				MaxPictureRows = Integer(Get(nameof(CosmeticOptions.MaxPictureRows)), d.Cosmetic.MaxPictureRows),
				PortalLogoFull = String(Get(nameof(CosmeticOptions.PortalLogoFull)), d.Cosmetic.PortalLogoFull)?.Trim() ?? string.Empty,
				PortalBanner = String(Get(nameof(CosmeticOptions.PortalBanner)), d.Cosmetic.PortalBanner)?.Trim() ?? string.Empty,
				PortalTagline = String(Get(nameof(CosmeticOptions.PortalTagline)), d.Cosmetic.PortalTagline)?.Trim() ?? string.Empty,
				PortalDescription = String(Get(nameof(CosmeticOptions.PortalDescription)), d.Cosmetic.PortalDescription)?.Trim() ?? string.Empty,
				PortalSideArt = String(Get(nameof(CosmeticOptions.PortalSideArt)), d.Cosmetic.PortalSideArt)?.Trim() ?? string.Empty,
				PortalSharpie = Boolean(Get(nameof(CosmeticOptions.PortalSharpie)), d.Cosmetic.PortalSharpie)
			},
			Cost = new CostOptions(
				UnsignedInteger(Get(nameof(CostOptions.ObjectCost)), d.Cost.ObjectCost),
				UnsignedInteger(Get(nameof(CostOptions.ExitCost)), d.Cost.ExitCost),
				UnsignedInteger(Get(nameof(CostOptions.LinkCost)), d.Cost.LinkCost),
				UnsignedInteger(Get(nameof(CostOptions.RoomCost)), d.Cost.RoomCost),
				UnsignedInteger(Get(nameof(CostOptions.QueueCost)), d.Cost.QueueCost),
				UnsignedInteger(Get(nameof(CostOptions.QuotaCost)), d.Cost.QuotaCost),
				UnsignedInteger(Get(nameof(CostOptions.FindCost)), d.Cost.FindCost)
			),
			Database = new DatabaseOptions(
				RequiredDatabaseReference(Get(nameof(DatabaseOptions.PlayerStart)), d.Database.PlayerStart),
				RequiredDatabaseReference(Get(nameof(DatabaseOptions.MasterRoom)), d.Database.MasterRoom),
				RequiredDatabaseReference(Get(nameof(DatabaseOptions.BaseRoom)), d.Database.BaseRoom),
				RequiredDatabaseReference(Get(nameof(DatabaseOptions.DefaultHome)), d.Database.DefaultHome),
				Boolean(Get(nameof(DatabaseOptions.ExitsConnectRooms)), d.Database.ExitsConnectRooms),
				Boolean(Get(nameof(DatabaseOptions.ZoneControlZmpOnly)), d.Database.ZoneControlZmpOnly),
				// A value of -1 in the config disables that ancestor.
				DatabaseReference(Get(nameof(DatabaseOptions.AncestorRoom)), d.Database.AncestorRoom),
				DatabaseReference(Get(nameof(DatabaseOptions.AncestorExit)), d.Database.AncestorExit),
				DatabaseReference(Get(nameof(DatabaseOptions.AncestorThing)), d.Database.AncestorThing),
				DatabaseReference(Get(nameof(DatabaseOptions.AncestorPlayer)), d.Database.AncestorPlayer),
				DatabaseReference(Get(nameof(DatabaseOptions.EventHandler)), d.Database.EventHandler),
				DatabaseReference(Get(nameof(DatabaseOptions.HttpHandler)), d.Database.HttpHandler),
				DatabaseReference(Get(nameof(DatabaseOptions.PackageManager)), d.Database.PackageManager),
				UnsignedInteger(Get(nameof(DatabaseOptions.HttpRequestsPerSecond)), d.Database.HttpRequestsPerSecond),
				Boolean(Get(nameof(DatabaseOptions.AllowBrowserCode)), d.Database.AllowBrowserCode),
				DatabaseReference(Get(nameof(DatabaseOptions.MessagesObject)), d.Database.MessagesObject)
			),
			Dump = new DumpOptions(
				RequiredString(Get(nameof(DumpOptions.PurgeInterval)), d.Dump.PurgeInterval),
				Message(nameof(DumpOptions.DumpMessage), d.Dump.DumpMessage),
				Message(nameof(DumpOptions.DumpComplete), d.Dump.DumpComplete),
				Message(nameof(DumpOptions.DumpWarning5Min), d.Dump.DumpWarning5Min),
				Message(nameof(DumpOptions.DumpWarning1Min), d.Dump.DumpWarning1Min),
				RequiredString(Get(nameof(DumpOptions.RecoverKeepPlayers)), d.Dump.RecoverKeepPlayers),
				RequiredString(Get(nameof(DumpOptions.RecoverKeepObjects)), d.Dump.RecoverKeepObjects)
			),
			File = new FileOptions(
				RequiredString(Get(nameof(FileOptions.AccessFile)), d.File.AccessFile),
				RequiredString(Get(nameof(FileOptions.NamesFile)), d.File.NamesFile),
				String(Get(nameof(FileOptions.SSLPrivateKeyFile)), d.File.SSLPrivateKeyFile),
				String(Get(nameof(FileOptions.SSLCertificateFile)), d.File.SSLCertificateFile),
				String(Get(nameof(FileOptions.SSLCAFile)), d.File.SSLCAFile),
				String(Get(nameof(FileOptions.SSLCADirectory)), d.File.SSLCADirectory),
				String(Get(nameof(FileOptions.DictionaryFile)), d.File.DictionaryFile),
				String(Get(nameof(FileOptions.ColorsFile)), d.File.ColorsFile)
			),
			Flag = new FlagOptions(
				PlayerFlags: FlagOptions.Defaults.Split(RequiredString(Get(nameof(FlagOptions.PlayerFlags)), FlagOptions.Defaults.Player)),
				RoomFlags: FlagOptions.Defaults.Split(RequiredString(Get(nameof(FlagOptions.RoomFlags)), FlagOptions.Defaults.Room)),
				ThingFlags: FlagOptions.Defaults.Split(RequiredString(Get(nameof(FlagOptions.ThingFlags)), FlagOptions.Defaults.Thing)),
				ExitFlags: FlagOptions.Defaults.Split(RequiredString(Get(nameof(FlagOptions.ExitFlags)), FlagOptions.Defaults.Exit)),
				ChannelFlags: FlagOptions.Defaults.Split(RequiredString(Get(nameof(FlagOptions.ChannelFlags)), FlagOptions.Defaults.Channel))
			)
			{
				// A line with nothing after it leaves new players unlocked; only a missing line keeps the default.
				PlayerBasicLock = LastLine(nameof(FlagOptions.PlayerBasicLock), LockDirectiveValue) ?? d.Flag.PlayerBasicLock
			},
			Function = new FunctionOptions(
				SaferUserFunctions: Boolean(Get(nameof(FunctionOptions.SaferUserFunctions)), d.Function.SaferUserFunctions),
				FunctionSideEffects: Boolean(Get(nameof(FunctionOptions.FunctionSideEffects)), d.Function.FunctionSideEffects)
			),
			Limit = new LimitOptions(
				UnsignedInteger(Get(nameof(LimitOptions.MaxAliases)), d.Limit.MaxAliases),
				DatabaseReference(Get(nameof(LimitOptions.MaxDbReference)), d.Limit.MaxDbReference),
				UnsignedInteger(Get(nameof(LimitOptions.MaxAttributesPerObj)), d.Limit.MaxAttributesPerObj),
				UnsignedInteger(Get(nameof(LimitOptions.MaxLogins)), d.Limit.MaxLogins),
				Integer(Get(nameof(LimitOptions.MaxGuests)), d.Limit.MaxGuests),
				UnsignedInteger(Get(nameof(LimitOptions.MaxNamedQRegisters)), d.Limit.MaxNamedQRegisters),
				UnsignedInteger(Get(nameof(LimitOptions.ConnectFailLimit)), d.Limit.ConnectFailLimit),
				UnsignedInteger(Get(nameof(LimitOptions.IdleTimeout)), d.Limit.IdleTimeout),
				UnsignedInteger(Get(nameof(LimitOptions.UnconnectedIdleTimeout)), d.Limit.UnconnectedIdleTimeout),
				UnsignedInteger(Get(nameof(LimitOptions.KeepaliveTimeout)), d.Limit.KeepaliveTimeout),
				UnsignedInteger(Get(nameof(LimitOptions.WhisperLoudness)), d.Limit.WhisperLoudness),
				UnsignedInteger(Get(nameof(LimitOptions.StartingQuota)), d.Limit.StartingQuota),
				UnsignedInteger(Get(nameof(LimitOptions.StartingMoney)), d.Limit.StartingMoney),
				UnsignedInteger(Get(nameof(LimitOptions.Paycheck)), d.Limit.Paycheck),
				UnsignedInteger(Get(nameof(LimitOptions.GuestPaycheck)), d.Limit.GuestPaycheck),
				UnsignedInteger(Get(nameof(LimitOptions.MaxPennies)), d.Limit.MaxPennies),
				UnsignedInteger(Get(nameof(LimitOptions.MaxGuestPennies)), d.Limit.MaxGuestPennies),
				UnsignedInteger(Get(nameof(LimitOptions.MaxParents)), d.Limit.MaxParents),
				UnsignedInteger(Get(nameof(LimitOptions.MailLimit)), d.Limit.MailLimit),
				UnsignedInteger(Get(nameof(LimitOptions.MaxDepth)), d.Limit.MaxDepth),
				UnsignedInteger(Get(nameof(LimitOptions.PlayerQueueLimit)), d.Limit.PlayerQueueLimit),
				UnsignedInteger(Get(nameof(LimitOptions.QueueLoss)), d.Limit.QueueLoss),
				UnsignedInteger(Get(nameof(LimitOptions.QueueChunk)), d.Limit.QueueChunk),
				UnsignedInteger(Get(nameof(LimitOptions.FunctionRecursionLimit)), d.Limit.FunctionRecursionLimit),
				UnsignedInteger(Get(nameof(LimitOptions.FunctionInvocationLimit)), d.Limit.FunctionInvocationLimit),
				UnsignedInteger(Get(nameof(LimitOptions.CallLimit)), d.Limit.CallLimit),
				UnsignedInteger(Get(nameof(LimitOptions.PlayerNameLen)), d.Limit.PlayerNameLen),
				UnsignedInteger(Get(nameof(LimitOptions.QueueEntryCpuTime)), d.Limit.QueueEntryCpuTime),
				Boolean(Get(nameof(LimitOptions.UseQuota)), d.Limit.UseQuota),
				UnsignedInteger(Get(nameof(LimitOptions.ChunkMigrate)), d.Limit.ChunkMigrate),
				UnsignedInteger(Get(nameof(LimitOptions.MaxAttributeValueLength)), d.Limit.MaxAttributeValueLength))
			{
				MaxWizardAttributeValueLength = UnsignedInteger(Get(nameof(LimitOptions.MaxWizardAttributeValueLength)), d.Limit.MaxWizardAttributeValueLength),
				GlobalQueueLimit = UnsignedInteger(Get(nameof(LimitOptions.GlobalQueueLimit)), d.Limit.GlobalQueueLimit),
				GuestOutputLimit = UnsignedInteger(Get(nameof(LimitOptions.GuestOutputLimit)), d.Limit.GuestOutputLimit),
				InputLimit = UnsignedInteger(Get(nameof(LimitOptions.InputLimit)), d.Limit.InputLimit),
				GuestInputLimit = UnsignedInteger(Get(nameof(LimitOptions.GuestInputLimit)), d.Limit.GuestInputLimit),
				InputRate = UnsignedInteger(Get(nameof(LimitOptions.InputRate)), d.Limit.InputRate),
				GuestInputRate = UnsignedInteger(Get(nameof(LimitOptions.GuestInputRate)), d.Limit.GuestInputRate),
				OutputLimit = UnsignedInteger(Get(nameof(LimitOptions.OutputLimit)), d.Limit.OutputLimit),
				OutputRate = UnsignedInteger(Get(nameof(LimitOptions.OutputRate)), d.Limit.OutputRate),
				GuestOutputRate = UnsignedInteger(Get(nameof(LimitOptions.GuestOutputRate)), d.Limit.GuestOutputRate),
				MaxGalleryImages = UnsignedInteger(Get(nameof(LimitOptions.MaxGalleryImages)), d.Limit.MaxGalleryImages),
				CommandBurstSize = UnsignedInteger(Get(nameof(LimitOptions.CommandBurstSize)), d.Limit.CommandBurstSize),
				PushIdleSeconds = UnsignedInteger(Get(nameof(LimitOptions.PushIdleSeconds)), d.Limit.PushIdleSeconds),
				MemoMaxBytes = UnsignedInteger(Get(nameof(LimitOptions.MemoMaxBytes)), d.Limit.MemoMaxBytes),
				MemoMaxEntries = UnsignedInteger(Get(nameof(LimitOptions.MemoMaxEntries)), d.Limit.MemoMaxEntries),
				MemoWindow = UnsignedInteger(Get(nameof(LimitOptions.MemoWindow)), d.Limit.MemoWindow),
				PushLimit = UnsignedInteger(Get(nameof(LimitOptions.PushLimit)), d.Limit.PushLimit),
				PushDevices = UnsignedInteger(Get(nameof(LimitOptions.PushDevices)), d.Limit.PushDevices)
			},
			Log = new LogOptions(
				Boolean(Get(nameof(LogOptions.UseSyslog)), d.Log.UseSyslog),
				Boolean(Get(nameof(LogOptions.LogCommands)), d.Log.LogCommands),
				Boolean(Get(nameof(LogOptions.LogForces)), d.Log.LogForces),
				RequiredString(Get(nameof(LogOptions.ErrorLog)), d.Log.ErrorLog),
				RequiredString(Get(nameof(LogOptions.CommandLog)), d.Log.CommandLog),
				RequiredString(Get(nameof(LogOptions.WizardLog)), d.Log.WizardLog),
				RequiredString(Get(nameof(LogOptions.CheckpointLog)), d.Log.CheckpointLog),
				RequiredString(Get(nameof(LogOptions.TraceLog)), d.Log.TraceLog),
				RequiredString(Get(nameof(LogOptions.ConnectLog)), d.Log.ConnectLog),
				Boolean(Get(nameof(LogOptions.MemoryCheck)), d.Log.MemoryCheck),
				Boolean(Get(nameof(LogOptions.UseConnLog)), d.Log.UseConnLog)
			),
			Net = new NetOptions(
				RequiredString(Get(nameof(NetOptions.MudName)), d.Net.MudName),
				String(Get(nameof(NetOptions.MudUrl)), d.Net.MudUrl),
				String(Get(nameof(NetOptions.IpAddr)), d.Net.IpAddr),
				String(Get(nameof(NetOptions.SslIpAddr)), d.Net.SslIpAddr),
				UnsignedInteger(Get(nameof(NetOptions.Port)), d.Net.Port),
				UnsignedInteger(Get(nameof(NetOptions.SslPort)), d.Net.SslPort),
				UnsignedInteger(Get(nameof(NetOptions.PortalPort)), d.Net.PortalPort),
				UnsignedInteger(Get(nameof(NetOptions.SslPortalPort)), d.Net.SslPortalPort),
				RequiredString(Get(nameof(NetOptions.SocketFile)), d.Net.SocketFile),
				Boolean(Get(nameof(NetOptions.UseWebsockets)), d.Net.UseWebsockets),
				String(Get(nameof(NetOptions.WebsocketUrl)), d.Net.WebsocketUrl),
				Boolean(Get(nameof(NetOptions.UseDns)), d.Net.UseDns),
				Boolean(Get(nameof(NetOptions.Logins)), d.Net.Logins),
				Boolean(Get(nameof(NetOptions.PlayerCreation)), d.Net.PlayerCreation),
				Boolean(Get(nameof(NetOptions.Guests)), d.Net.Guests),
				Boolean(Get(nameof(NetOptions.Pueblo)), d.Net.Pueblo),
				Boolean(Get(nameof(NetOptions.Mxp)), d.Net.Mxp),
				String(Get(nameof(NetOptions.SqlPlatform)), d.Net.SqlPlatform),
				String(Get(nameof(NetOptions.SqlHost)), d.Net.SqlHost),
				String(Get(nameof(NetOptions.SqlDatabase)), d.Net.SqlDatabase),
				String(Get(nameof(NetOptions.SqlUsername)), d.Net.SqlUsername),
				Boolean(Get(nameof(NetOptions.JsonUnsafeUnescape)), d.Net.JsonUnsafeUnescape),
				Boolean(Get(nameof(NetOptions.SslRequireClientCert)), d.Net.SslRequireClientCert),
				String(Get(nameof(NetOptions.MediaBaseUrl)), d.Net.MediaBaseUrl),
				UnsignedInteger(Get(nameof(NetOptions.NegotiationWaitMilliseconds)), d.Net.NegotiationWaitMilliseconds)
			)
			{
				EmailServer = String(Get(nameof(NetOptions.EmailServer)), d.Net.EmailServer),
				EmailPort = UnsignedInteger(Get(nameof(NetOptions.EmailPort)), d.Net.EmailPort),
				EmailUsername = String(Get(nameof(NetOptions.EmailUsername)), d.Net.EmailUsername),
				EmailFrom = String(Get(nameof(NetOptions.EmailFrom)), d.Net.EmailFrom),
				EmailFromName = String(Get(nameof(NetOptions.EmailFromName)), d.Net.EmailFromName),
				EmailSubject = String(Get(nameof(NetOptions.EmailSubject)), d.Net.EmailSubject),
				EmailPerHour = UnsignedInteger(Get(nameof(NetOptions.EmailPerHour)), d.Net.EmailPerHour)
			},
			Debug = new DebugOptions(
				Boolean(Get(nameof(DebugOptions.DebugSharpParser)), d.Debug.DebugSharpParser),
				Enumeration(Get(nameof(DebugOptions.ParserPredictionMode)), d.Debug.ParserPredictionMode)
			),
			Alias = d.Alias,
			Restriction = new RestrictionOptions(
				CommandRestrictions: WithAccess(Restrictions("restrict_command", text, skipped), access.Commands),
				FunctionRestrictions: WithAccess(Restrictions("restrict_function", text, skipped), access.Functions)
			),
			// The two the default seeds with examples start empty for an import: the game being
			// imported brings its own names.cnf and access.cnf, and seeding a PennMUSH game with
			// SharpMUSH's example rules would lock a site nobody asked to lock.
			BannedNames = new BannedNamesOptions(
				BannedNames: []
			),
			SitelockRules = new SitelockRulesOptions(
				Rules: new Dictionary<string, string[]>()
			),
			// PennMUSH has no such table.
			AsciiTranslations = d.AsciiTranslations,
			Mssp = new MsspOptions(
				Variables: Mssp(text, skipped, d.Mssp.Variables)
			),
			Warning = new WarningOptions(
				WarnInterval: RequiredString(Get(nameof(WarningOptions.WarnInterval)), d.Warning.WarnInterval)
			),
			TextFile = new TextFileOptions(
				TextFilesDirectory: RequiredString(Get(nameof(TextFileOptions.TextFilesDirectory)), d.TextFile.TextFilesDirectory),
				EnableMarkdownRendering: Boolean(Get(nameof(TextFileOptions.EnableMarkdownRendering)), d.TextFile.EnableMarkdownRendering),
				CacheOnStartup: Boolean(Get(nameof(TextFileOptions.CacheOnStartup)), d.TextFile.CacheOnStartup)
			),
			Wiki = new WikiOptions(
				DefaultLocale: RequiredString(Get(nameof(WikiOptions.DefaultLocale)), d.Wiki.DefaultLocale)
			)
			{
				HomeTitle = String(Get(nameof(WikiOptions.HomeTitle)), d.Wiki.HomeTitle)?.Trim() ?? string.Empty,
				HomeTagline = String(Get(nameof(WikiOptions.HomeTagline)), d.Wiki.HomeTagline)?.Trim() ?? string.Empty,
				HomeImage = String(Get(nameof(WikiOptions.HomeImage)), d.Wiki.HomeImage)?.Trim() ?? string.Empty
			},
			// PennMUSH has no gallery; a SharpMUSH game's own mush.cnf may still name these.
			Gallery = new GalleryOptions
			{
				ConsentText = RequiredString(Get(nameof(GalleryOptions.ConsentText)), d.Gallery.ConsentText),
				MaxGalleryMegabytes = UnsignedInteger(Get(nameof(GalleryOptions.MaxGalleryMegabytes)), d.Gallery.MaxGalleryMegabytes),
				LimitSkipsOfficial = Boolean(Get(nameof(GalleryOptions.LimitSkipsOfficial)), d.Gallery.LimitSkipsOfficial),
				PortraitApproval = Boolean(Get(nameof(GalleryOptions.PortraitApproval)), d.Gallery.PortraitApproval),
				StaffOnly = Boolean(Get(nameof(GalleryOptions.StaffOnly)), d.Gallery.StaffOnly),
			}
		};

		// A value that parses but sits outside its option's declared range is held to the bound, as
		// PennMUSH's cf_int clamps and logs it, and reported with the lines that were not carried over
		// as written (#1335).
		work = NoCallLimit(work, skipped);
		work = ConfigBounds.ClampAll(work, correction => skipped.Add(correction.ToString()));

		// The words ConfiguredFunctionRestrictions applies, which this project cannot reference: who may call
		// the function, and the ones that change how a built-in runs. Any other word is kept but does nothing.
		foreach (var (name, restriction) in work.Restriction.FunctionRestrictions)
		{
			foreach (var word in restriction[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
						 .Where(word => !IsAppliedFunctionWord(word.TrimStart('!'))))
			{
				skipped.Add($"restrict_function {name} {word}: kept in function_restrictions, but SharpMUSH applies only {string.Join(", ", FunctionPermissionWords)} and the role^, power^, flag^ and perm^ words, so it has no effect.");
			}
		}

		foreach (var line in text.Where(line => DirectiveName(line) is { } name
							 && name.StartsWith("restrict_", StringComparison.OrdinalIgnoreCase)
							 && !name.Equals("restrict_command", StringComparison.OrdinalIgnoreCase)
							 && !name.Equals("restrict_function", StringComparison.OrdinalIgnoreCase)))
		{
			skipped.Add($"{line.Trim()}: SharpMUSH has no equivalent, so it was not carried over.");
		}

		var named = configDictionary.Where(entry => entry.Value.Length > 0).Select(entry => entry.Key)
			.ToHashSet(StringComparer.OrdinalIgnoreCase);
		// A secret directive takes its last line, as an option does. An empty one, as in PennMUSH's shipped
		// mush.cnf, means no password: there is nothing to store.
		var secrets = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var (line, key) in text
							 .Select(line => (Line: line, Match: splitter.Match(line.Trim())))
							 .Where(entry => entry.Match.Success)
							 .Select(entry => (entry.Line, Key: entry.Match.Groups["Key"].Value))
							 .Where(entry => PennMushConfigImport.SecretDirectives.ContainsKey(entry.Key)))
		{
			secrets[PennMushConfigImport.SecretDirectives[key]] = DirectiveValue(line);
		}

		// Every directive read above, by whichever path: the rest name options SharpMUSH does not have.
		var unrecognized = text.Select(DirectiveName).OfType<string>()
			.Where(name => !configDictionary.ContainsKey(name)
				&& !name.StartsWith("restrict_", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("include", StringComparison.OrdinalIgnoreCase)
				&& !name.Equals("mssp", StringComparison.OrdinalIgnoreCase)
				&& !(dialect != ConfigurationDialect.PennMUSH && RealityDirectives.IsDirective(name))
				&& !(dialect == ConfigurationDialect.RhostMUSH && name.Equals("totem_add", StringComparison.OrdinalIgnoreCase))
				&& !(dialect == ConfigurationDialect.RhostMUSH && AttributePermissionDirectives.IsDirective(name))
				&& !(dialect != ConfigurationDialect.PennMUSH && HookDirectives.IsDirective(name))
				&& !PennMushConfigImport.SecretDirectives.ContainsKey(name)
				&& !AliasDirectives.IsDirective(name, dialect)
				&& !AccessDirectives.IsDirective(name, dialect))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();

		// RhostMUSH and TinyMUX name their reality levels here and keep only their bits on each object; the database
		// import needs both.
		var reality = dialect != ConfigurationDialect.PennMUSH
			? RealityDirectives.Read(text.SelectMany(line => DirectiveName(line) is { } name && RealityDirectives.IsDirective(name)
				? [(name, DirectiveValue(line))]
				: Array.Empty<(string, string)>()))
			: RealityDirectives.None;
		var totems = dialect == ConfigurationDialect.RhostMUSH
			? TotemDirective.Read(text.SelectMany(line => DirectiveName(line) is { } name ? [(name, DirectiveValue(line))] : Array.Empty<(string, string)>()))
			: [];
		var attributePermissions = dialect == ConfigurationDialect.RhostMUSH
			? AttributePermissionDirectives.Read(text.SelectMany(line => DirectiveName(line) is { } name && AttributePermissionDirectives.IsDirective(name)
				? [(name, DirectiveValue(line))]
				: Array.Empty<(string, string)>()))
			: AttributePermissionDirectives.Default;
		// TinyMUX and RhostMUSH turn their command hooks on from here; the database import reports them.
		var hooks = dialect != ConfigurationDialect.PennMUSH
			? HookDirectives.Read(text.SelectMany(line => DirectiveName(line) is { } name && HookDirectives.IsDirective(name)
				? [(name, DirectiveValue(line))]
				: Array.Empty<(string, string)>()))
			: HookDirectives.None;

		return new PennMushConfigImport(work, skipped, named,
			secrets.Where(secret => secret.Value.Length > 0).ToDictionary(StringComparer.Ordinal))
		{
			Unrecognized = unrecognized,
			Aliases = aliases,
			NeedsReview = review.ToHashSet(),
			Reality = reality,
			Totems = totems,
			AttributePermissions = attributePermissions,
			Hooks = hooks
		};

		string Get(string key) => configDictionary[propertyDictionary[key]];

		// A dump message line with nothing after it turns the message off, as in PennMUSH; only a missing line keeps
		// the default. PennMUSH's messages carry their own "GAME:"; SharpMUSH shows each after the [GAME] lead.
		string? Message(string property, string? fallback)
			=> LastLine(property, DirectiveValue) is { } message ? WithoutGameLead(message) : fallback;

		// The value of the option's last line, empty when nothing follows its name; null when no line names it.
		string? LastLine(string property, Func<string, string> read)
		{
			var key = propertyDictionary[property];
			var lines = text.Where(line => line.Trim().Split([' ', '\t'], 2)[0] == key).ToArray();
			return lines is [.., var last] ? read(last) : null;
		}

		static string WithoutGameLead(string message) =>
			message.StartsWith(DumpGameLead, StringComparison.Ordinal) ? message[DumpGameLead.Length..].TrimStart() : message;
	}

	/// <summary>
	/// PennMUSH reads <c>call_limit 0</c> as no limit (<c>src/parse.c:2128</c>). SharpMUSH always has one, so 0
	/// becomes the highest it allows, and the note says a high number is the safer setting.
	/// </summary>
	private static SharpMUSHOptions NoCallLimit(SharpMUSHOptions options, List<string> skipped)
	{
		if (options.Limit.CallLimit != 0) return options;

		var highest = Convert.ToUInt32(ConfigMetadata.PropertyMetadata[nameof(LimitOptions.CallLimit)].Max,
			System.Globalization.CultureInfo.InvariantCulture);
		skipped.Add($"call_limit 0: PennMUSH reads 0 as no limit, which SharpMUSH does not have, so {highest}, the highest it allows, was used instead. "
			+ "A high number is safer than no limit: it still stops runaway recursion before it exhausts the server.");
		return options with { Limit = options.Limit with { CallLimit = highest } };
	}

	/// <summary>
	/// The file's lines with each <c>include</c> line replaced by the lines of the file it names, as
	/// <c>config_file_startup</c> reads them: an included file may include others, ten deep at most. On the server's
	/// disk a relative name is found beside the file that names it, which is PennMUSH's game directory for the shipped
	/// <c>mush.cnf</c>; for an upload it is the uploaded file of that name. An include that cannot be read is reported
	/// and passed over, as PennMUSH logs it and reads on; only the top-level file has to exist.
	/// </summary>
	private static List<string> ReadWithIncludes(string configFile, IEnumerable<string> fileLines, List<string> skipped,
		IncludeSource includes, IReadOnlyDictionary<string, string>? uploaded, int depth = 0, HashSet<string>? uploadsRead = null)
	{
		uploadsRead ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> lines = [];
		foreach (var line in fileLines)
		{
			if (DirectiveName(line) is not { } name || !name.Equals("include", StringComparison.OrdinalIgnoreCase))
			{
				lines.Add(line);
				continue;
			}

			var included = DirectiveValue(line);
			if (included.Length == 0)
			{
				skipped.Add($"include in {configFile}: names no file.");
				continue;
			}

			if (includes == IncludeSource.Refused)
			{
				skipped.Add($"include {included}: not followed, because an uploaded configuration cannot read files on the server; nothing it sets was carried over.");
				continue;
			}

			if (depth >= 10)
			{
				skipped.Add($"include {included} in {configFile}: include depth too deep, not read.");
				continue;
			}

			if (includes == IncludeSource.Uploaded)
			{
				var fileName = IncludedFileName(included);
				if (!uploadsRead.Add(fileName))
				{
					// Each uploaded file is read once, so a file that includes itself, or one included over and over,
					// cannot multiply its lines.
					skipped.Add($"include {included} in {configFile}: {fileName} was already read, not read again.");
				}
				else if (uploaded!.TryGetValue(fileName, out var content))
				{
					lines.AddRange(ReadWithIncludes(fileName, content.ReplaceLineEndings("\n").Split('\n'), skipped, includes, uploaded,
						depth + 1, uploadsRead));
				}
				else
				{
					skipped.Add($"include {included}: {fileName} was not uploaded with the configuration; nothing it sets was carried over. Upload it beside the configuration to read it.");
				}

				continue;
			}

			var path = Path.IsPathRooted(included)
				? included
				: Path.Join(Path.GetDirectoryName(Path.GetFullPath(configFile)), included);
			try
			{
				lines.AddRange(ReadWithIncludes(path, File.ReadAllLines(path), skipped, includes, uploaded, depth + 1, uploadsRead));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				skipped.Add($"include {included} in {configFile}: cannot read {path} ({ex.Message}); nothing it sets was carried over.");
			}
		}

		return lines;
	}

	/// <summary>
	/// The files <paramref name="configFile"/>'s <c>include</c> lines name on the server's disk, and the files theirs name,
	/// by file name, with their text: what <see cref="Import(string, IReadOnlyDictionary{string, string}, ConfigurationDialect)"/>
	/// reads a copy of the file against once it is no longer beside them. A file that cannot be read is left out, and the
	/// import reports it.
	/// </summary>
	public static Dictionary<string, string> IncludedFiles(string configFile)
	{
		var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var pending = new Queue<(string File, int Depth)>([(configFile, 0)]);
		while (pending.TryDequeue(out var next))
		{
			string[] lines;
			try
			{
				lines = File.ReadAllLines(next.File);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			if (next.File != configFile)
			{
				found[IncludedFileName(next.File)] = string.Join('\n', lines);
			}

			if (next.Depth >= 10)
			{
				continue;
			}

			foreach (var line in lines)
			{
				if (DirectiveName(line) is not { } name || !name.Equals("include", StringComparison.OrdinalIgnoreCase)
					|| DirectiveValue(line) is not { Length: > 0 } included || found.ContainsKey(IncludedFileName(included)))
				{
					continue;
				}

				pending.Enqueue((Path.IsPathRooted(included)
					? included
					: Path.Join(Path.GetDirectoryName(Path.GetFullPath(next.File)), included), next.Depth + 1));
			}
		}

		return found;
	}

	/// <summary>
	/// The file name an <c>include</c> line or an upload names, without its directories, in either separator: an uploaded
	/// file is matched by this alone.
	/// </summary>
	public static string IncludedFileName(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

	/// <summary>
	/// A <see cref="FunctionPermissionWords"/> word, or one naming what lets its holder call the function: <c>role^</c>,
	/// <c>power^</c>, <c>flag^</c> or <c>perm^</c> and a name, a dotted permission, <c>royalty</c> or <c>everyone</c>.
	/// </summary>
	private static bool IsAppliedFunctionWord(string word)
		=> FunctionPermissionWords.Contains(word, StringComparer.OrdinalIgnoreCase)
			|| word.Equals("royalty", StringComparison.OrdinalIgnoreCase) || word.Equals("everyone", StringComparison.OrdinalIgnoreCase)
			|| (word.Contains('.') && !word.Contains('^'))
			|| (word.Split('^', 2) is [var kind, { Length: > 0 }]
				&& kind.ToLowerInvariant() is "role" or "power" or "flag" or "perm");

	/// <summary>The <c>restrict_function</c> words SharpMUSH applies: the ones <c>check_func</c> tests (<c>src/function.c</c>).</summary>
	private static readonly string[] FunctionPermissionWords =
		["nobody", "noguest", "nogagged", "nofixed", "admin", "wizard", "god", "logname", "logargs", "deprecated", "localize", "nosidefx"];

	/// <summary>
	/// Every <paramref name="directive"/> line — <c>restrict_command</c> or <c>restrict_function</c> —
	/// as the name it restricts and the restriction, which is the shape <c>@config/set restrict_command</c>
	/// stores. PennMUSH applies the lines in order. A <c>restrict_command</c> line replaces the
	/// restriction's lock and message, so a later line for the same name takes the place of an earlier
	/// one here, and says so. A <c>restrict_function</c> line sets or clears the function's bits one word
	/// at a time (<c>apply_restrictions</c>, <c>src/function.c</c>), so its words are merged into the
	/// earlier lines': each word takes the place of an earlier mention of the same word, with or without
	/// its <c>!</c>.
	/// </summary>
	private static Dictionary<string, string[]> Restrictions(string directive, IEnumerable<string> lines, List<string> skipped)
	{
		var restrictions = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
		foreach (var line in lines.Where(line => directive.Equals(DirectiveName(line), StringComparison.OrdinalIgnoreCase)))
		{
			var value = DirectiveValue(line);
			var space = value.IndexOfAny([' ', '\t']);
			var name = space < 0 ? value : value[..space];
			var restriction = space < 0 ? "" : value[(space + 1)..].Trim();
			if (restriction.Length == 0)
			{
				// PennMUSH's own words for the line (config_set, src/conf.c).
				skipped.Add($"{line.Trim()}: {directive} {name} requires a restriction value.");
				continue;
			}

			if (directive == "restrict_function" && restrictions.TryGetValue(name, out var bits))
			{
				restriction = MergeFunctionRestriction(bits[0], restriction);
			}
			else if (restrictions.TryGetValue(name, out var earlier) && earlier[0] != restriction)
			{
				var earlierName = restrictions.Keys.First(key => key.Equals(name, StringComparison.OrdinalIgnoreCase));
				skipped.Add($"{directive} {earlierName} {earlier[0]}: replaced by the later line {directive} {name} {restriction}.");
			}

			// Removed first so the key is the later line's spelling of the name.
			restrictions.Remove(name);
			restrictions[name] = [restriction];
		}

		return restrictions;
	}

	/// <summary>
	/// Every <c>mssp name/value</c> line, as the variables <see cref="MsspOptions"/> holds. The name ends
	/// at the first <c>/</c>, so a value may hold more (a URL does). A name given on several lines
	/// carries each line's value, in order, which is MSSP's own array form with the last value the
	/// default. A variable the server reports itself is not carried over: PennMUSH would report it twice.
	/// One the server already reports as the line says, like the shipped <c>mssp ansi/1</c>, goes
	/// without a note, since nothing is lost. A default variable the file does not name is kept, as every
	/// other option the file leaves out is.
	/// </summary>
	private static Dictionary<string, string[]> Mssp(IEnumerable<string> lines, List<string> skipped,
		IReadOnlyDictionary<string, string[]> defaults)
	{
		var variables = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		foreach (var line in lines.Where(line => "mssp".Equals(DirectiveName(line), StringComparison.OrdinalIgnoreCase)))
		{
			var value = DirectiveValue(line);
			var slash = value.IndexOf('/');
			if (slash <= 0)
			{
				skipped.Add($"{line.Trim()}: an mssp line is name/value, so it was not carried over.");
				continue;
			}

			var name = MsspCatalog.Canonicalize(value[..slash]);
			var setting = value[(slash + 1)..].Trim();
			if (MsspCatalog.Find(name) is { ReportedByServer: true } reported)
			{
				if (!(reported is { Source: MsspSource.Server, Kind: MsspValueKind.Flag } && setting == "1"))
				{
					skipped.Add(reported.Option is { } option
						? $"{line.Trim()}: SharpMUSH reports {name} from {option}, so it was not carried over."
						: $"{line.Trim()}: SharpMUSH reports {name} itself, so it was not carried over.");
				}

				continue;
			}

			var values = variables.TryGetValue(name, out var earlier) ? earlier : variables[name] = [];
			values.Add(setting);
			if (MsspCatalog.Validate(name, values) is { } problem)
			{
				values.RemoveAt(values.Count - 1);
				if (values.Count == 0)
				{
					variables.Remove(name);
				}

				skipped.Add($"{line.Trim()}: {problem}");
			}
		}

		var result = defaults
			.Where(entry => !variables.ContainsKey(entry.Key))
			.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
		foreach (var (name, values) in variables)
		{
			result[name] = [.. values];
		}

		return result;
	}

	/// <summary>
	/// <paramref name="restrictions"/> with the restrictions <paramref name="access"/> lines carry: a name both give
	/// keeps the words of each, as a TinyMUX or RhostMUSH access line adds its words to the name's.
	/// </summary>
	private static Dictionary<string, string[]> WithAccess(Dictionary<string, string[]> restrictions,
		Dictionary<string, string[]> access)
	{
		foreach (var (name, restriction) in access)
		{
			// The words go before an earlier line's quoted message, which runs to the end.
			restrictions[name] = restrictions.TryGetValue(name, out var earlier)
				? [earlier[0].IndexOf('"') is var quote and >= 0
					? $"{earlier[0][..quote].TrimEnd()} {restriction[0]} {earlier[0][quote..]}"
					: $"{earlier[0]} {restriction[0]}"]
				: restriction;
		}

		return restrictions;
	}

	/// <summary>
	/// <paramref name="later"/>'s words applied over <paramref name="earlier"/>'s, as
	/// <c>apply_restrictions</c> ORs a word's bit in and clears it for <c>!word</c>.
	/// </summary>
	private static string MergeFunctionRestriction(string earlier, string later)
	{
		var words = earlier.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).ToList();
		foreach (var word in later.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
		{
			words.RemoveAll(kept => kept.TrimStart('!').Equals(word.TrimStart('!'), StringComparison.OrdinalIgnoreCase));
			words.Add(word);
		}

		return string.Join(' ', words);
	}

	/// <summary>The first word of a configuration line, or null for a blank line or a comment.</summary>
	private static string? DirectiveName(string line)
	{
		var trimmed = line.Trim();
		if (trimmed.Length == 0 || trimmed[0] == '#')
		{
			return null;
		}

		var space = trimmed.IndexOfAny([' ', '\t']);
		return space < 0 ? trimmed : trimmed[..space];
	}

	/// <summary>The lead PennMUSH writes at the start of its dump messages, which SharpMUSH draws as its <c>[GAME]</c> badge.</summary>
	private const string DumpGameLead = "GAME:";

	/// <summary>
	/// What follows a directive line's first word, as <c>config_file_startup</c> cuts it: a <c>#</c> not
	/// followed by a digit starts a comment (a <c>#</c> followed by one is a dbref), and trailing space
	/// goes.
	/// </summary>
	private static string DirectiveValue(string line) => DirectiveValue(line, comment: true);

	private static string DirectiveValue(string line, bool comment)
	{
		var trimmed = line.Trim();
		var space = trimmed.IndexOfAny([' ', '\t']);
		if (space < 0)
		{
			return "";
		}

		var value = trimmed[(space + 1)..].TrimStart();
		return comment ? WithoutComment(value) : value;
	}

	/// <summary>
	/// A lock directive's value. A lock uses <c>#</c> for dbrefs and for <c>#TRUE</c> and <c>#FALSE</c>, so a
	/// comment here is a <c>#</c> at the start of the value or after a space that is followed by neither.
	/// </summary>
	private static string LockDirectiveValue(string line)
	{
		var value = DirectiveValue(line, comment: false);
		for (var i = 0; i < value.Length; i++)
		{
			if (value[i] == '#' && (i == 0 || char.IsWhiteSpace(value[i - 1])) && !IsLockHash(value.AsSpan(i + 1)))
			{
				return value[..i].TrimEnd();
			}
		}

		return value;
	}

	private static bool IsLockHash(ReadOnlySpan<char> after) =>
		after is [var first, ..] && (char.IsDigit(first) || first == '-')
		|| after.StartsWith("TRUE", StringComparison.OrdinalIgnoreCase)
		|| after.StartsWith("FALSE", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// A value with its trailing comment cut, as <see cref="DirectiveValue"/> describes. With
	/// <paramref name="afterSpaceOnly"/>, a comment also needs a space before its <c>#</c>, so a value such as
	/// <c>layout_theme</c>'s JSON keeps a colour like <c>"#f7768e"</c>.
	/// </summary>
	private static string WithoutComment(string value, bool afterSpaceOnly = false)
	{
		for (var i = 0; i < value.Length; i++)
		{
			if (value[i] == '#'
				&& (i + 1 >= value.Length || !char.IsDigit(value[i + 1]))
				&& (!afterSpaceOnly || (i > 0 && char.IsWhiteSpace(value[i - 1]))))
			{
				return value[..i].TrimEnd();
			}
		}

		return value.TrimEnd();
	}

	private static bool Boolean(string value, bool fallback) =>
		string.IsNullOrWhiteSpace(value)
			? fallback
			: value is not ("-1" or "0" or "false" or "no");

	private static string RequiredString(string value, string fallback) =>
		string.IsNullOrWhiteSpace(value)
			? fallback
			: value;

	private static string? String(string value, string? fallback) =>
		string.IsNullOrWhiteSpace(value)
			? fallback
			: value;

	private static uint UnsignedInteger(string value, uint fallback) =>
		string.IsNullOrWhiteSpace(value)
			? fallback
			: uint.TryParse(value, out var result)
				? result
				: fallback;


	/// <summary>A named enumeration member, case-insensitively; anything else keeps the default.</summary>
	private static TEnum Enumeration<TEnum>(string value, TEnum fallback) where TEnum : struct, Enum =>
		Enum.TryParse<TEnum>(value, ignoreCase: true, out var result) && Enum.IsDefined(result)
			? result
			: fallback;

	private static int Integer(string value, int fallback) =>
		string.IsNullOrWhiteSpace(value)
			? fallback
			: int.TryParse(value, out var result)
				? result
				: fallback;

	private static uint? DatabaseReference(string value, uint? fallback)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return fallback;
		}

		// PennMUSH dbref-disable semantics: a negative value (canonically -1) means "no object"
		// (e.g. ANCESTOR_* disabled). Negatives never parse as uint, so handle them explicitly
		// rather than silently falling back to the default.
		if (int.TryParse(value, out var signed) && signed < 0)
		{
			return null;
		}

		return uint.TryParse(value, out var result)
			? result
			: fallback;
	}

	private static uint RequiredDatabaseReference(string value, uint fallback) =>
		UnsignedInteger(value, fallback);

	[GeneratedRegex(@"^(?<Key>[^\s]+)\s+(?<Value>.+)\s*$")]
	private static partial Regex KeyValueSplittingRegex();
}