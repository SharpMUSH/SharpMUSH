using System.Diagnostics.CodeAnalysis;

namespace SharpMUSH.Library.Definitions;

public static partial class ErrorMessages
{
	public static partial class Notifications
	{
		// --- Game-wide notices, each shown as a [GAME] notice (GameNotice; PennMUSH src/bsd.c, src/game.c, src/conf.c) ---
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string GameShutdownBy = "Shutdown by {0}";
		public const string GameShutdownExternal = "Shutdown by external signal";
		public const string GameSavingDatabase = "Backing up the database.";
		public const string GameSaveComplete = "Backup complete.";
		public const string GameSaveIn1Minute = "Backing up the database in 1 minute.";
		public const string GameSaveIn5Minutes = "Backing up the database in 5 minutes.";
		public const string GameHasConnected = "has connected.";
		public const string GameHasReconnected = "has reconnected.";
		public const string GameHasDisconnected = "has disconnected.";
		public const string GameHasPartiallyDisconnected = "has partially disconnected.";
		public const string GameHasHiddenConnected = "has HIDDEN-connected.";
		public const string GameHasHiddenReconnected = "has HIDDEN-reconnected.";
		public const string GameHasHiddenDisconnected = "has HIDDEN-disconnected.";
		public const string GameHasPartiallyHiddenDisconnected = "has partially HIDDEN-disconnected.";
		public const string YouHavePartiallyDisconnected = "You have partially disconnected.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string GameRebootBy = "Reboot w/o disconnect by {0}, please wait.";
		public const string GameRebootFinished = "Reboot finished.";
		public const string GameRebootFailed = "Reboot failed.";
		public const string GameDbSaveFailed = "Database backup failed.";
		public const string GameDbConsistencyCheck = "Performing database consistency check.";
		public const string GameDbConsistencyDone = "Database consistency check complete.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string GameSuspectCreated = "Suspect {0} created.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string GameSuspectActivity = "Suspect {0}";

		public const string GameRebootNoDisconnect = "Reboot w/o disconnect from game account, please wait.";

		// --- SOCKSET / @SOCKSET (PennMUSH src/bsd.c sockset()) ---
		public const string SocksetNotConnected = "You are not connected?";
		public const string SocksetNeedsOptionAndValue = "You must give an option and a value.";
		public const string SocksetSetWhatOption = "Set what option?";
		public const string SocksetWidthSet = "Width set.";
		public const string SocksetHeightSet = "Height set.";
		public const string SocksetWidthNeedsPositiveInteger = "Width expects a positive integer.";
		public const string SocksetHeightNeedsPositiveInteger = "Height expects a positive integer.";
		public const string SocksetTerminalTypeSet = "Terminal Type set.";
		public const string SocksetPromptNewlinesOn = "A newline will be sent after a prompt.";
		public const string SocksetPromptNewlinesOff = "No newline will be sent after a prompt.";
		public const string SocksetStripAccentsOn = "Accents will be stripped.";
		public const string SocksetStripAccentsOff = "Accents will not be stripped.";
		public const string SocksetPuebloSet = "Pueblo flag set.";
		public const string SocksetPuebloCleared = "Pueblo flag cleared.";
		public const string SocksetTelnetSet = "Telnet flag set.";
		public const string SocksetTelnetCleared = "Telnet flag cleared.";
		public const string SocksetUnknownColorStyle =
			"Unknown color style. Valid color styles: 'auto', 'plain', 'hilite', '16color', 'xterm256', 'truecolor'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetColorStyleSetFormat = "Colorstyle set to '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetHyperlinksSetFormat = "Hyperlinks set to '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetCommandLinksSetFormat = "Command links set to '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetScreenReaderSetFormat = "Screen reader set to '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetAltTextSetFormat = "Alt text set to '{0}'";
		public const string SocksetUnknownLinkSetting = "Unknown setting. Valid settings: 'on', 'off', 'auto'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetGraphicsSetFormat = "Graphics set to '{0}'";
		public const string SocksetUnknownGraphics =
			"Unknown graphics setting. Valid settings: 'auto', 'detect', 'kitty', 'iterm2', 'sixel', 'blocks', 'off'.";
		public const string SocksetGraphicsDetecting =
			"Asking your terminal what it can draw. Its answer arrives with the next line you send.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetAnimationSetFormat = "Animation set to '{0}'";
		public const string SocksetUnknownAnimationSetting = "Unknown setting. Valid settings: 'on', 'off'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetTerminalSetFormat = "Terminal set to '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetUnknownTerminalFormat = "Unknown terminal '{0}'. Known terminals: {1}, or 'auto'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetCharsetSetFormat = "Charset set to '{0}'";
		public const string SocksetUnknownCharset = "Unknown charset. Valid settings: 'utf-8', 'latin-1', 'ascii', 'auto'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SocksetInvalidOptionFormat = "@sockset option '{0}' is not a valid option.";
		public const string SocksetInvalidDescriptor = "Invalid descriptor.";

		public const string LocaleSetFormat = "Locale set to {0}.";
		public const string LocaleCleared = "Locale cleared (reset to default).";
		public const string LocaleInvalidFormat = "Invalid locale: {0}.";
		public const string LocaleCurrentFormat = "Current locale: {0}.";
		public const string QuotaSystemDisabled = "The quota system is disabled on this server.";
		public const string QuotaSystemDisabledMessage = "Quota system disabled.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string QuotaStatusFormat = "Quota: {0}/{1}";
		public const string QuotaAmountMustBeNumber = "Quota amount must be a number.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string MotdClearedFormat = "{0} MOTD cleared.";
		public const string MotdUsage = "Usage: @motd[/<type>] <message>";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string MotdSetFormat = "{0} MOTD set.";

		public const string ConfigCantRemakeWorld = "You can't remake the world in your image.";
		public const string ConfigWhatToSet = "What did you want to set?";
		public const string ConfigCouldntSet = "Couldn't set that option.";
		public const string ConfigOptionSet = "Option set.";
		public const string ConfigOptionSetAndSaved = "Option set and saved.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionNotSettableFormat = "{0} cannot be set from inside the game.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigInvalidValueFormat = "'{1}' is not a valid value for {0}.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionIsDatabaseSettingFormat = "{0} renames stored attributes, so it is set with @dbconfig/set {0}=<value>.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigNoSuchSettingFormat = "There is no database setting named {0}. @dbconfig lists them.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigStartedFormat = "{0} is now '{1}'. Attributes named with {2} are being renamed; @dbconfig/status shows how far it has got.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigSetFormat = "{0} is now '{1}'. No stored attribute needs renaming.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigUsesWarningFormat = "{0} attributes on {1} objects still name attributes with {2} between their levels. Nothing is renamed back, so that code stops finding them. @dbconfig/set {3}={4} puts {2} back.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigRenameWarningFormat = "Renaming can break code on those objects, installed packages included, that puts {0} in attribute names or splits names on it. Taking {0} away later does not rename them back.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigRefusedFormat = "{0} was not changed: {1}";
		public const string DbConfigNoChangeYet = "No database setting has been changed on this world.";
		public const string DbConfigHeader = "Database settings";
		public const string DbConfigListHelp = "These rename stored data, so they are set with @dbconfig/set and not @config/set. @dbconfig/preview <setting>=<value> shows what would change.";
		public const string DbConfigStatusHeader = "Database setting change";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string DbConfigPreviewHeaderFormat = "If {0} were '{1}'";
		public const string ConfigPreviewUsage = "Usage: @config/preview <option>=<value>";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictNotCheckedFormat = "{0} has nothing to check: a tighter value finds nothing already stored.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictNoneFormat = "Nothing already in the game conflicts with {0}={1}.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictMoreFormat = "... and {0} more.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictNameSpacesFormat = "Players with a space in their name: {0}. They keep their names; from now on only a wizard can name a player with a space.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictNameLengthFormat = "Players with names longer than {1} characters: {0}. They keep their names; new names and renames must fit.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictAttributeCountFormat = "Objects with more than {1} attributes: {0}. They keep them all, but get no new attribute until they hold fewer than {1}.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictValueLengthFormat = "Attribute values longer than {1} bytes: {0}. They keep their values; a write longer than {1} bytes is refused.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigConflictPageLogFormat = "Logged pages older than {1} days: {0}. Once set, the hourly purge deletes them, everyone's copy.";
		public const string ConfigOptionEnabled = "Enabled.";
		public const string ConfigOptionDisabled = "Disabled.";
		public const string ConfigCategoriesHeader = "Configuration categories";
		public const string ConfigAllCategories = "All categories";
		public const string ConfigUseCategoryHelp = "Use '@config <category>' to see options in a category.";
		public const string ConfigUseOptionHelp = "Use '@config <option>' to see the value of an option.";
		public const string ConfigHelpValue = "Value";
		public const string ConfigHelpDefault = "Default";
		public const string ConfigHelpChoices = "One of";
		public const string ConfigHelpRange = "Range";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigHelpRangeFormat = "{0} to {1}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigHelpAtLeastFormat = "{0} or more";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigHelpAtMostFormat = "{0} or less";
		public const string ConfigHelpNotUsed = "Not used";
		public const string ConfigHelpCategory = "Category";
		public const string ConfigHelpMore = "More";
		public const string ConfigCompatibilityHelp = "Each option is a link to its help; 'help <option>' shows it too.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigNoOptionsInCategoryFormat = "No options found in category '{0}'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionsInCategoryFormat = "Configuration: {0}";
		/// <summary>PennMUSH's <c>@config &lt;option&gt;</c> line; @config now draws a panel, and this stays for plugins.</summary>
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionValueFormat = " {0,-40} {1}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionsMatchingFormat = "Configuration options matching '{0}'";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigOptionChoicesFormat = "One of: {0}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string ConfigNoCategoryOrOptionFormat = "No configuration category or option named '{0}'.";
		public const string ConfigNoOptionFormat = "No configuration option named '{0}'.";

		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsObjectCountsFormat = "{0} objects = {1} rooms, {2} exits, {3} things, {4} players.";
		/// <summary>PennMUSH <c>do_stats</c> (<c>src/wiz.c:779</c>): the whole database, garbage included.</summary>
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsWorldCountsFormat = "{0} objects = {1} rooms, {2} exits, {3} things, {4} players, {5} garbage.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsNoSuchPlayerFormat = "{0}: No such player.";
		public const string StatsNeedSearchWarrant = "You need a search warrant to do that!";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsFlagspaceHeaderFormat = "Stats for flagspace {0}:";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsFlagspaceEntriesFormat = "  {0} entries in flag table.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsFlagspaceFlagsetsFormat = "  {0} different flagsets in use. {1} objects with no flags set.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsFlagspaceMostCommonFormat = "  {0} objects share the most common set of flags.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsFlagspaceUniqueFormat = "  {0} objects have unique flagsets.";
		public const string StatsTablesHeader = "Table        Entries";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsTablesRowFormat = "{0,-12} {1,7}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StatsChunksUnsupportedFormat = "@stats/{0}: SharpMUSH has no chunk allocator. Attributes live in the database provider, which keeps no equivalent counters.";
		public const string WizMotdCleared = "Wizard MOTD cleared.";
		public const string WizMotdUsage = "Usage: @wizmotd <message>";
		public const string WizMotdSet = "Wizard MOTD set.";

		public const string BootPortUsage = "Usage: @boot/port <descriptor number>";
		public const string BootDescriptorMustBeNumber = "Descriptor number must be a number.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BootNoSuchDescriptorFormat = "No such descriptor: {0}.";
		public const string BootUsage = "Usage: @boot <player> | @boot/me | @boot/port <descriptor>";
		public const string BootIdleSelf = "You boot an idle self.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BootIdleSelvesFormat = "You boot {0} idle selves.";
		public const string BootNoIdleSelves = "None of your connections are idle. If you want to quit, use QUIT.";

		public const string ShutdownOnlyGodPanic = "Only God can perform a panic shutdown.";
		public const string ShutdownPanicInitiated = "PANIC SHUTDOWN initiated by God.";
		public const string ShutdownRebootInitiated = "Restarting the game engine. Connections stay open, and the server's supervisor starts it again.";
		public const string ShutdownRebootPending = "A restart is already under way.";
		public const string ShutdownParanoidInitiated = "PARANOID SHUTDOWN initiated.";
		public const string ShutdownParanoidDatabase = "Database state is continuously persisted.";
		public const string ShutdownInitiated = "SHUTDOWN initiated.";
		public const string ShutdownNoteWebApp = "Note: SharpMUSH runs as a web application. Traditional shutdown is not applicable.";
		public const string ShutdownNoteOrchestration = "In cloud/container deployments, use your orchestration tools to manage server lifecycle.";
		public const string ShutdownNoteNoSave = "Database state is preserved automatically. No explicit save is needed.";

		/// <summary>Reported by <c>@backup</c> on a provider that cannot copy its own world; the reason
		/// comes from the provider, because they differ.</summary>
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupUnavailableFormat = "@backup is not available here: {0}.";
		public const string BackupStarted = "Copying the world. The game keeps running; this may take a while.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupCompleteFormat = "Backup {0} written ({1}). Keeping {2}.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupFailedFormat = "Backup failed: {0}";
		/// <summary><c>@dbck</c>: the newest backup was read through. {0} its name, {1} tables, {2} entries.</summary>
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupCheckedFormat = "Backup {0} checked: {1} tables, {2} entries read.";
		/// <summary><c>@dbck</c>: the newest backup did not pass, or there is none. {0} why.</summary>
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupCheckFailedFormat = "Check failed: {0}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupListHeaderFormat = "Backups in {0}:";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string BackupListRowFormat = "  {0}  {1}";
		public const string BackupListEmpty = "No backups have been taken yet.";

		// @storage: capacity (#1465) and history retention (#1464).
		public const string StorageHistoryNone = "No kind of history is installed.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StorageHistoryArchiveFormat = "Purged records are archived to {0} before they are deleted.";
		public const string StorageHistoryNoArchive = "No archive is configured: a purged record survives only in backups taken before it was purged.";
		public const string StoragePurgeStarted = "Running a history retention pass. The game keeps running; it works in small batches.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StoragePurgedFormat = "  {0}: purged {1} records ({2}) in {3} batches.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StoragePurgeKeptFormat = "  {0}: keeps everything; nothing purged.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string StoragePurgeFailedFormat = "  {0}: stopped after {1} records ({2}): {3}";

		public const string QuotaSetUsage = "Usage: @quota/set <player>=<amount>";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string QuotaForPlayerSetFormat = "Quota for {0} set to {1}.";
		public const string QuotaListingHeader = "Quota listing for all players:";
		public const string QuotaListingColumnHeader = "Player                      Used/Quota";
		public const string QuotaListingSeparator = "=========================================";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string QuotaPlayerRowFormat = "{0} {1,4}/{2,-4}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string QuotaPlayerObjectsFormat = "{0}'s quota: {1}/{2} objects used.";

		public const string SitelockCheckRequiresHost = "@SITELOCK/CHECK requires a hostname or IP address.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockHostMatchesFormat = "Host '{0}' matches pattern '{1}' with options: {2}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockHostNoMatchFormat = "Host '{0}' does not match any sitelock rules (default access allowed).";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string AsciiTranslationSetFormat = "{0} is sent to clients without Unicode as '{1}'.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string AsciiTranslationDroppedFormat = "{0} is left out for clients without Unicode.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string AsciiTranslationRemovedFormat = "{0} is sent as its built-in stand-in again.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string AsciiTranslationNotFoundFormat = "{0} has no translation.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string AsciiTranslationBadCharacterFormat = "'{0}' is not one character outside ASCII.";
		public const string AsciiTranslationBadText = "The text must be plain ASCII. Write a space as %b.";
		public const string AsciiTranslationUsage = "Usage: @ascii[/remove] <character>[=<text>]";
		public const string SecretUsage = "Usage: @secret[/list], @secret <name>=<value>, @secret/clear <name>, or @secret/host <name>=[<host> ...]";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretHostsFormat = "@http may send {0} to: {1}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretNoHostsFormat = "@http may send {0} to no host.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretSetFormat = "{0} is set. Its value is never shown again.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretSetOverriddenFormat = "{0} is set, but {1} overrides it while that is there.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretClearedFormat = "{0} is cleared.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretClearedOverriddenFormat = "{0} is cleared, but {1} still sets it.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretNotStoredFormat = "{0} has no stored value.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SecretRefusedFormat = "{0}";
		public const string SitelockNameListHeader = "Any name matching these wildcard patterns is banned:";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockNameLockedFormat = "Name {0} locked.";
		public const string SitelockNameRemoved = "Name removed.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockNameNotBannedFormat = "No banned name pattern is {0}.";
		public const string SitelockBanRequiresPattern = "@SITELOCK/BAN requires a host pattern.";
		public const string SitelockRegisterRequiresPattern = "@SITELOCK/REGISTER requires a host pattern.";
		public const string SitelockRemoveRequiresPattern = "@SITELOCK/REMOVE requires a host pattern.";
		public const string SitelockInvalidSyntax = "Invalid @SITELOCK syntax. Use '@help @sitelock' for usage information.";
		public const string SitelockBadRegexpFormat = "Unable to add sitelock entry: {0} is not a valid regular expression.";
		public const string SitelockPlayerAddedFormat = "Sitelocked {0} known addresses for {1}";
		public const string SitelockPlayerNoAddressFormat = "Unable to sitelock {0}: No known ip/host to ban.";
		public const string SitelockPlayerRemovedFormat = "{0} sitelocks removed.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockRuleAddedFormat = "Sitelock rule for '{0}' added: {1}";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string SitelockRuleRemovedFormat = "Sitelock rule for '{0}' removed.";
		public const string SitelockRuleNotFound = "No sitelock rule was found for that pattern.";

		public const string PollMessageCleared = "Poll message cleared.";
		public const string PollNoPollMessage = "No poll message is currently set.";
		[StringSyntax(StringSyntaxAttribute.CompositeFormat)]
		public const string PollCurrentMessageFormat = "Current poll: {0}";
		public const string PollMessageSet = "Poll message set.";
	}
}
