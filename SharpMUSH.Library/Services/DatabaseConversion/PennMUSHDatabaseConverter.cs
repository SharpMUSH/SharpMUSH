using System.Text.Json;
using SharpMUSH.Library.ExpandedObjectData;
using Mediator;
using Microsoft.Extensions.Logging;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Commands.Database;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Extensions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.DatabaseConversion.Rhost;
using SharpMUSH.Library.Services.DatabaseConversion.Softcode;
using SharpMUSH.Library.Reality;
using SharpMUSH.Library.Tags;
using SharpMUSH.Library.Services.Interfaces;
using DotNext.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace SharpMUSH.Library.Services.DatabaseConversion;

/// <summary>
/// Converts PennMUSH database format to SharpMUSH objects.
/// </summary>
public partial class PennMUSHDatabaseConverter : IPennMUSHDatabaseConverter
{
	private readonly PennMUSHDatabaseParser _parser;
	private readonly ILogger<PennMUSHDatabaseConverter> _logger;
	private readonly IMediator _mediator;
	private readonly IOptionsWrapper<SharpMUSHOptions> _options;
	private readonly ConfigurationReloadService? _configurationReload;
	private readonly IPackageRegistryService? _packageRegistry;
	private readonly IPackageInstallService? _packageInstaller;
	private readonly IBundledPackageBootstrap? _bundledPackages;
	private readonly Lazy<IRuntimeRegistrationService>? _registrations;
	private readonly Lazy<IRoleRegistryService>? _roleRegistry;
	private readonly RealityPolicy? _reality;
	private readonly ObjectTagRegistry? _tags;

	public PennMUSHDatabaseConverter(
		PennMUSHDatabaseParser parser,
		IMediator mediator,
		IOptionsWrapper<SharpMUSHOptions> options,
		ILogger<PennMUSHDatabaseConverter> logger,
		ConfigurationReloadService? configurationReload = null,
		IPackageRegistryService? packageRegistry = null,
		IPackageInstallService? packageInstaller = null,
		IBundledPackageBootstrap? bundledPackages = null,
		Lazy<IRuntimeRegistrationService>? registrations = null,
		Lazy<IRoleRegistryService>? roleRegistry = null,
		RealityPolicy? reality = null,
		ObjectTagRegistry? tags = null)
	{
		_parser = parser;
		_mediator = mediator;
		_options = options;
		_logger = logger;
		_configurationReload = configurationReload;
		_packageRegistry = packageRegistry;
		_packageInstaller = packageInstaller;
		_bundledPackages = bundledPackages;
		_registrations = registrations;
		_roleRegistry = roleRegistry;
		_reality = reality;
		_tags = tags;
	}

	public async Task<ConversionResult> ConvertDatabaseAsync(string databaseFilePath, CancellationToken cancellationToken = default)
		=> await ConvertDatabaseAsync(await ReadDatabaseAsync(new DatabaseImportFiles(databaseFilePath), cancellationToken),
			cancellationToken);

	public async Task<ConversionResult> ConvertDatabaseAsync(
		string databaseFilePath,
		IProgress<ConversionProgress> progress,
		CancellationToken cancellationToken = default)
		=> await ConvertDatabaseAsync(await ReadDatabaseAsync(new DatabaseImportFiles(databaseFilePath), cancellationToken),
			progress, cancellationToken);

	public Task<ConversionResult> ConvertDatabaseAsync(
		string databaseFilePath,
		string? mailDatabaseFilePath,
		IProgress<ConversionProgress> progress,
		CancellationToken cancellationToken = default)
		=> ConvertDatabaseAsync(databaseFilePath, mailDatabaseFilePath, null, progress, cancellationToken);

	public Task<ConversionResult> ConvertDatabaseAsync(
		string databaseFilePath,
		string? mailDatabaseFilePath,
		string? chatDatabaseFilePath,
		IProgress<ConversionProgress> progress,
		CancellationToken cancellationToken = default)
		=> ConvertDatabaseAsync(new DatabaseImportFiles(databaseFilePath, mailDatabaseFilePath, chatDatabaseFilePath), progress,
			cancellationToken);

	public async Task<ConversionResult> ConvertDatabaseAsync(
		DatabaseImportFiles files,
		IProgress<ConversionProgress> progress,
		CancellationToken cancellationToken = default)
		=> await ConvertDatabaseAsync(await ReadDatabaseAsync(files, cancellationToken), progress, cancellationToken);

	/// <summary>
	/// Reads the files into the import's model, in the format asked for or the one the database's first lines
	/// show: a PennMUSH outdb with its maildb and chatdb, a RhostMUSH flatfile with its mail dumps, or a TinyMUX
	/// flatfile with its <c>mail.db</c> and <c>comsys.db</c>.
	/// </summary>
	private async Task<PennMUSHDatabase> ReadDatabaseAsync(DatabaseImportFiles files, CancellationToken cancellationToken)
	{
		var dialect = DatabaseFormatSniffer.Resolve(files);
		_logger.LogInformation("Starting conversion of {Dialect} database from: {FilePath}", dialect, files.Database);

		return dialect switch
		{
			DatabaseDialect.RhostMUSH => await ReadRhostDatabaseAsync(files, cancellationToken),
			DatabaseDialect.TinyMUX => await ReadTinyMuxAsync(files, cancellationToken),
			_ => await ReadPennDatabaseAsync(files.Database, files.Mail, files.Chat, cancellationToken)
		};
	}

	private static async Task<PennMUSHDatabase> ReadRhostDatabaseAsync(DatabaseImportFiles files, CancellationToken cancellationToken)
	{
		var database = await RhostDatabaseTranslator.ReadAsync(files.Database, files.Mail, files.MailFolders, cancellationToken);
		if (!string.IsNullOrEmpty(files.Chat))
		{
			database.ImportNotes.Add(new ImportWarning(ImportWarningKind.Channels,
				"The chat database that came with the RhostMUSH flatfile was not read: RhostMUSH has no chatdb."));
		}

		return database;
	}

	private async Task<PennMUSHDatabase> ReadPennDatabaseAsync(string databaseFilePath, string? mailDatabaseFilePath,
		string? chatDatabaseFilePath, CancellationToken cancellationToken)
	{
		var pennDatabase = await _parser.ParseFileAsync(databaseFilePath, cancellationToken);
		if (!string.IsNullOrEmpty(mailDatabaseFilePath))
		{
			try
			{
				pennDatabase.Mail = await _parser.ParseMailFileAsync(mailDatabaseFilePath, cancellationToken);
			}
			catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
			{
				// The maildb is optional and holds only mail: a bad one costs the aliases, not the world.
				_logger.LogWarning(ex, "Could not read the PennMUSH mail database: {FilePath}", mailDatabaseFilePath);
				pennDatabase.Mail = new PennMUSHMailDatabase { ReadError = ex.Message };
			}
		}

		if (!string.IsNullOrEmpty(chatDatabaseFilePath))
		{
			try
			{
				pennDatabase.Chat = await _parser.ParseChatFileAsync(chatDatabaseFilePath, cancellationToken);
			}
			catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
			{
				// Like the maildb: a bad chatdb costs the channels, not the world.
				_logger.LogWarning(ex, "Could not read the PennMUSH chat database: {FilePath}", chatDatabaseFilePath);
				pennDatabase.Chat = new PennMUSHChatDatabase { ReadError = ex.Message };
			}
		}

		return pennDatabase;
	}

	public async Task<ConversionResult> ConvertDatabaseAsync(PennMUSHDatabase pennDatabase, CancellationToken cancellationToken = default)
	{
		return await ConvertDatabaseAsync(pennDatabase, null, cancellationToken);
	}

	public async Task<ConversionResult> ConvertDatabaseAsync(
		PennMUSHDatabase pennDatabase,
		IProgress<ConversionProgress>? progress,
		CancellationToken cancellationToken = default)
	{
		// Per-conversion, never a field: the converter is a singleton, so state kept on it is shared
		// with every other import running at the same time. See PennMUSHConversionContext.
		var context = new PennMUSHConversionContext { SourceName = pennDatabase.SourceName };
		var errors = context.Errors;
		var warnings = context.Warnings;
		warnings.AddRange(pennDatabase.ImportNotes);
		context.Notes.AddRange(pennDatabase.RoutineNotes);
		RenameAttributes(pennDatabase, context);
		var rewrites = pennDatabase.SoftcodeRewrites;
		if (rewrites.Count > 0)
		{
			warnings.Add(new ImportWarning(ImportWarningKind.Softcode, RewriteSummary(pennDatabase.SourceName, rewrites),
				NeedsAction: rewrites.Any(rewrite => rewrite.ByHand)));
		}

		var stopwatch = Stopwatch.StartNew();
		var result = new ConversionResult { SourceName = pennDatabase.SourceName, SoftcodeRewrites = rewrites };

		var totalObjects = pennDatabase.Objects.Count;
		var playersConverted = 0;
		var roomsConverted = 0;
		var thingsConverted = 0;
		var exitsConverted = 0;
		var attributesConverted = 0;
		var locksConverted = 0;
		var mailAliasesConverted = 0;
		var mailMessagesConverted = 0;
		var channelsConverted = 0;
		var channelMembersConverted = 0;

		_logger.LogInformation("Converting {Count} {Source} objects to SharpMUSH format", totalObjects, pennDatabase.SourceName);

		void ReportProgress(string phase, double percentComplete, int? processed = null)
		{
			if (progress == null) return;

			var elapsed = stopwatch.Elapsed;
			TimeSpan? estimatedRemaining = percentComplete > 0.001
				? TimeSpan.FromSeconds(elapsed.TotalSeconds / percentComplete * (1 - percentComplete))
				: null;

			progress.Report(new ConversionProgress
			{
				TotalObjects = totalObjects,
				ProcessedObjects = processed ?? playersConverted + roomsConverted + thingsConverted + exitsConverted,
				PlayersCreated = playersConverted,
				RoomsCreated = roomsConverted,
				ThingsCreated = thingsConverted,
				ExitsCreated = exitsConverted,
				AttributesCreated = attributesConverted,
				LocksCreated = locksConverted,
				CurrentPhase = phase,
				PercentageComplete = percentComplete * 100,
				ElapsedTime = elapsed,
				EstimatedTimeRemaining = estimatedRemaining,
				RecentErrors = errors.TakeLast(5).ToList(),
				RecentWarnings = warnings.TakeLast(5).Select(warning => warning.Text).ToList()
			});
		}

		// Within a phase, a report each half percent of the source's objects: a large game spends minutes in one.
		var (phase, phaseStart, phaseEnd) = ("Creating objects", 0.0, 0.25);
		var step = Math.Max(1, totalObjects / 200);
		context.Advance = done =>
		{
			if (done % step == 0)
			{
				// Until the objects exist, how many have been made is the count to show.
				ReportProgress(phase, phaseStart + (phaseEnd - phaseStart) * Math.Min(done, totalObjects) / totalObjects,
					phase == "Creating objects" ? done : null);
			}
		};

		try
		{
			// Ahead of the first progress report, since nothing to report on exists until it has run.
			await ImportDefinitionsAsync(pennDatabase, context, cancellationToken);
			ReportProgress("Creating objects", 0.0);

			var objectCounts = await CreateObjectsAsync(pennDatabase, context, cancellationToken);
			playersConverted = objectCounts.players;
			roomsConverted = objectCounts.rooms;
			thingsConverted = objectCounts.things;
			exitsConverted = objectCounts.exits;
			ReportProgress("Objects created", 0.25);

			(phase, phaseStart, phaseEnd) = ("Linking objects", 0.25, 0.50);
			await EstablishRelationshipsAsync(pennDatabase, context, cancellationToken);
			await GrantPermissionsAsync(pennDatabase, context, cancellationToken);
			await ImportRealityAsync(pennDatabase, context, cancellationToken);
			await ImportTagsAsync(pennDatabase, context, cancellationToken);
			context.ReportUnconverted();
			ReportProgress("Relationships established", 0.50);

			CarryHooks(pennDatabase, context);
			RewriteForcedSpeech(pennDatabase, context);

			(phase, phaseStart, phaseEnd) = ("Creating attributes", 0.50, 0.75);
			attributesConverted = await CreateAttributesAsync(pennDatabase, context, cancellationToken);
			ReportProgress("Attributes created", 0.75);

			(phase, phaseStart, phaseEnd) = ("Creating locks", 0.75, 0.90);
			locksConverted = await CreateLocksAsync(pennDatabase, context, cancellationToken);
			ReportProgress("Locks created", 0.90);
			context.Advance = null;

			mailAliasesConverted = await ImportMailAliasesAsync(pennDatabase, context, cancellationToken);
			mailMessagesConverted = await ImportMailMessagesAsync(pennDatabase, context, cancellationToken);
			ReportUnreadMail(pennDatabase.Mail, context);
			ReportProgress("Mail imported", 0.95);

			(channelsConverted, channelMembersConverted) = await ImportChannelsAsync(pennDatabase, context, cancellationToken);
			ReportProgress("Channels imported", 0.97);

			var onRecoverList = await RetireRecoverListedAsync(pennDatabase, context, cancellationToken);
			await QuarantineSourceGarbageAsync(context, cancellationToken);
			await ReinstallPackagesAsync(context);
			await EnableSourceOptionsAsync(pennDatabase, context, cancellationToken);
			// Last: the admin page takes 100% as the end of the import and stops polling.
			ReportProgress("Complete", 1.0);

			stopwatch.Stop();

			result = result with
			{
				PlayersConverted = playersConverted,
				RoomsConverted = roomsConverted,
				ThingsConverted = thingsConverted,
				ExitsConverted = exitsConverted,
				ObjectsOnRecoverList = onRecoverList,
				AttributesConverted = attributesConverted,
				LocksConverted = locksConverted,
				MailAliasesConverted = mailAliasesConverted,
				MailMessagesConverted = mailMessagesConverted,
				ChannelsConverted = channelsConverted,
				ChannelMembersConverted = channelMembersConverted,
				Errors = errors,
				Warnings = warnings,
				Notes = context.Notes,
				Duration = stopwatch.Elapsed
			};

			_logger.LogInformation(
				"Conversion completed in {Duration}. Players: {Players}, Rooms: {Rooms}, Things: {Things}, Exits: {Exits}, Attributes: {Attributes}",
				stopwatch.Elapsed, playersConverted, roomsConverted, thingsConverted, exitsConverted, attributesConverted);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error during database conversion");
			errors.Add($"Fatal error: {ex.Message}");
			// The packages were uninstalled before the failure; don't leave the world without them.
			await ReinstallPackagesAsync(context);
			stopwatch.Stop();
			result = result with { Errors = errors, Warnings = warnings, Notes = context.Notes, Duration = stopwatch.Elapsed, Aborted = true };
		}

		return result;
	}

	/// <summary>
	/// RhostMUSH keeps a destroyed object whole, with RECOVER set, until a wizard purges it. Such an object goes onto
	/// the recover list here rather than coming back to life, with the RECOVER flag taken off. One that something is
	/// still inside is left as it is and reported, since retiring it would leave its contents nowhere.
	/// </summary>
	/// <returns>How many objects went onto the recover list.</returns>
	private async Task<int> RetireRecoverListedAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var recoverFlag = await _mediator.Send(new GetObjectFlagQuery("RECOVER"), cancellationToken);
		var retired = 0;
		foreach (var source in pennDatabase.Objects.Where(obj => obj.Flags.Contains("RECOVER", StringComparer.OrdinalIgnoreCase)))
		{
			if (!context.DbrefMapping.TryGetValue(source.DBRef, out var imported)
				|| await _mediator.Send(new GetObjectNodeQuery(imported), cancellationToken) is not AnySharpObject obj)
			{
				continue;
			}

			if (obj.IsContainer && await _mediator.CreateStream(new GetContentsQuery(imported), cancellationToken).AnyAsync(cancellationToken))
			{
				context.Warnings.Add(new ImportWarning(ImportWarningKind.Objects,
					$"#{source.DBRef} was on RhostMUSH's recover list but still holds objects, so it was imported as a live object.",
					NeedsAction: true));
				continue;
			}

			if (recoverFlag is not null) await _mediator.Send(new UnsetObjectFlagCommand(obj, recoverFlag), cancellationToken);
			if (await _mediator.Send(new RetireObjectCommand(imported, null), cancellationToken)) retired++;
		}

		if (retired > 0)
		{
			context.Notes.Add(retired == 1
				? "1 object on RhostMUSH's recover list was put on the recover list; @recover lists it."
				: $"{retired} objects on RhostMUSH's recover list were put on the recover list; @recover lists them.");
		}

		return retired;
	}

	/// <summary>
	/// The numbers the source held as garbage stay free here, but softcode written there may still name them, so they
	/// wait out recover_keep_objects before a creation takes one unasked, as a destroyed object's number does.
	/// </summary>
	private async Task QuarantineSourceGarbageAsync(PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		var keep = RecoverRetention.TryParse(RecoverKeepObjects(), out var retention) ? retention : null;
		var held = await _mediator.Send(new RecordUntrackedHolesCommand(DateTimeOffset.UtcNow + keep), cancellationToken);
		if (held == 0) return;

		context.Notes.Add(keep is { } days
			? $"{held} object numbers that were garbage in {context.SourceName} wait {days.TotalDays:0} days before a new object takes one unasked."
			: $"{held} object numbers that were garbage in {context.SourceName} are only given to a new object that asks for one.");
	}

	/// <summary>recover_keep_objects, or its default when the configuration cannot be read.</summary>
	private string RecoverKeepObjects()
	{
		try
		{
			return _options.CurrentValue.Dump.RecoverKeepObjects;
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			_logger.LogWarning(exception, "Could not read recover_keep_objects; source garbage waits {Default}", RecoverRetention.ObjectsDefault);
			return RecoverRetention.ObjectsDefault;
		}
	}

	/// <summary>The warning that heads the report when the import rewrote softcode, pointing at the full list.</summary>
	internal static string RewriteSummary(string sourceName, IReadOnlyCollection<SoftcodeRewrite> rewrites)
	{
		var byHand = rewrites.Count(rewrite => rewrite.ByHand);
		var removed = rewrites.Count(rewrite => rewrite.ColourRemoved);
		return $"Softcode was rewritten in {rewrites.Count} attribute(s) so SharpMUSH reads it as {sourceName} did; " +
			"each one is listed under Rewritten softcode" +
			(byHand > 0 ? $", and {byHand} of them say check by hand where the rewrite could not carry the code over exactly." : ".") +
			(removed > 0 ? $" In {removed} of them a colour code that could not be converted was removed, so that text is no longer coloured." : "");
	}

	/// <summary>
	/// SharpMUSH's own system objects past the three PennMUSH also has, as migration seeds them. None
	/// of them exists in PennMUSH, whose dumps put players and objects at these numbers.
	/// </summary>
	private static readonly (int Number, string Name, string Type)[] SeededSystemObjects =
	[
		(3, "Ancestor Room", "ROOM"), (4, "Ancestor Player", "THING"), (5, "Ancestor Exit", "THING"),
		(6, "Ancestor Thing", "THING"), (7, "Package Manager", "PLAYER"), (8, "HTTP Handler", "THING"),
		(9, "Event Handler", "THING")
	];

	/// <summary>
	/// Clears #3-#9 so every source object keeps its own dbref: the imported world is PennMUSH's, and
	/// PennMUSH has no ancestors, package manager or HTTP/event handlers (its defaults leave the
	/// ancestor options unset). The options that named the removed objects are unset with them, so
	/// nothing points at a number that now belongs to an imported object. An administrator who wants
	/// those extras creates them again and sets the options. The installed packages go first, since the
	/// bundled ones a fresh server installs put their objects at #10 and up; they are installed again
	/// once the import is written (<see cref="ReinstallPackagesAsync"/>). The dbref counter is then
	/// lowered to one past #2, so it ends one past the highest imported object rather than at the seeds' 10.
	/// </summary>
	/// <remarks>
	/// Only a world still as migration seeded it is cleared: #0-#9 all present and all carrying the one
	/// creation time migration stamped them with, and #3-#9 still the seeds' names and types. Nothing a
	/// user does changes a creation time, and an import stamps #0-#2 and everything it creates with the
	/// source's times, so a second import finds no seeds and deletes nothing; its source objects that
	/// need #3-#9 are reported as numbers already taken.
	/// </remarks>
	private async Task RemoveSeededSystemObjectsAsync(PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		if (!await IsSeededWorldAsync(cancellationToken))
		{
			return;
		}

		var packageObjects = await UninstallPackagesAsync(context, cancellationToken);
		await GiveSeedHoldingsToGodAsync(context, packageObjects, cancellationToken);
		await DeletePackageObjectsAsync(context, packageObjects, cancellationToken);

		var removed = new HashSet<uint>();
		foreach (var (number, name, _) in SeededSystemObjects)
		{
			if (!await _mediator.Send(new DeleteObjectCommand(new DBRef(number)), cancellationToken))
			{
				context.WarnNeedsAction(ImportWarningKind.Objects, $"SharpMUSH's seeded {name} (#{number}) could not be removed before the import.");
				continue;
			}

			removed.Add((uint)number);
			context.Notes.Add($"Removed SharpMUSH's seeded {name} (#{number}) so the imported object numbers are kept; " +
				$"{context.SourceName} has no such object.");
		}

		await _mediator.Send(new ReleaseTrailingDbrefsCommand(), cancellationToken);

		if (removed.Count == 0) return;

		try
		{
			var options = _options.CurrentValue;
			var database = options.Database;

			// An option the source game's mush.cnf named is the source's object at that number, which the import
			// is about to write there; only one that names a seed because it is SharpMUSH's default is unset.
			var named = await SourceConfigurationReferencesAsync(cancellationToken);
			var kept = new List<string>();
			var unset = new List<string>();
			uint? Unset(string property, uint? value)
			{
				if (value is not { } v || !removed.Contains(v)) return value;
				if (!named.Named(property, value))
				{
					unset.Add(ConfigMetadata.PropertyToAttributeName[property]);
					return null;
				}

				kept.Add($"{ConfigMetadata.PropertyToAttributeName[property]} #{v}");
				return value;
			}

			var cleared = database with
			{
				AncestorRoom = Unset(nameof(DatabaseOptions.AncestorRoom), database.AncestorRoom),
				AncestorExit = Unset(nameof(DatabaseOptions.AncestorExit), database.AncestorExit),
				AncestorThing = Unset(nameof(DatabaseOptions.AncestorThing), database.AncestorThing),
				AncestorPlayer = Unset(nameof(DatabaseOptions.AncestorPlayer), database.AncestorPlayer),
				PackageManager = Unset(nameof(DatabaseOptions.PackageManager), database.PackageManager),
				HttpHandler = Unset(nameof(DatabaseOptions.HttpHandler), database.HttpHandler),
				EventHandler = Unset(nameof(DatabaseOptions.EventHandler), database.EventHandler)
			};
			if (kept.Count > 0)
			{
				context.Notes.Add($"Kept {string.Join(", ", kept)}: the imported mush.cnf names them, so they are " +
					"the source game's objects at those numbers.");
			}

			if (cleared == database) return;

			await _mediator.Send(new SetExpandedServerDataCommand(nameof(SharpMUSHOptions),
				options with { Database = cleared }), cancellationToken);
			context.WrittenDatabaseOptions = cleared;
			_configurationReload?.SignalChange();
			// Only the options this import cleared: one the mush.cnf named was kept, and is reported above.
			context.Notes.Add($"Unset {string.Join(", ", unset)}: they named the removed objects.");
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "Could not unset the options that named SharpMUSH's seeded system objects");
			context.WarnNeedsAction(ImportWarningKind.Configuration, $"The ancestor, package_manager, http_handler and event_handler options could not be " +
				$"unset ({ex.Message}); they still name #3-#9, which now hold imported objects. Unset them in the configuration.");
		}
	}

	/// <summary>
	/// The object-reference options the source game's <c>mush.cnf</c> named, when one was imported before this
	/// database; none otherwise.
	/// </summary>
	private async ValueTask<MushCnfObjectReferences> SourceConfigurationReferencesAsync(CancellationToken cancellationToken)
	{
		var stored = await _mediator.Send(new ExpandedServerDataQuery(nameof(MushCnfObjectReferences)), cancellationToken);
		return stored is null
			? new MushCnfObjectReferences()
			: System.Text.Json.JsonSerializer.Deserialize<MushCnfObjectReferences>(
				System.Text.Json.JsonSerializer.Serialize(stored)) ?? new MushCnfObjectReferences();
	}

	/// <summary>
	/// Hands God (#1) everything the seeds own, carry or are home to, before the seeds are deleted and
	/// every edge pointing at them goes with them. A fresh server's bundled packages create their objects
	/// owned by, inside and homed at the Package Manager: among them the Scene Logger that SAY, POSE,
	/// SEMIPOSE and @EMIT are @hook/override'd to. Left ownerless, every command such an object runs
	/// throws, and the hooked speech commands say nothing at all.
	/// </summary>
	/// <remarks>
	/// PennMUSH gives an object with no valid owner to God (dbck, src/destroy.c) and a destroyed player's
	/// surviving possessions to the probate judge, God by default. Flags are kept as dbck keeps them: the
	/// Scene Logger has to stay WIZARD to run its hooks.
	/// </remarks>
	private async Task GiveSeedHoldingsToGodAsync(PennMUSHConversionContext context, IReadOnlySet<int> packageObjects,
		CancellationToken cancellationToken)
	{
		if (await _mediator.Send(new GetObjectNodeQuery(new DBRef(1)), cancellationToken) is not
			(AnySharpObject and SharpPlayer god))
		{
			return;
		}

		// The package objects go too, and whatever their lifecycle softcode made keeps working the same way.
		var seeds = SeededSystemObjects.Select(seed => seed.Number).Concat(packageObjects).ToHashSet();

		// Materialised: the writes below change the rows the stream would still be reading.
		var survivors = await _mediator.CreateStream(new GetFilteredObjectsQuery(), cancellationToken)
			.Where(candidate => !seeds.Contains(candidate.Key))
			.Select(candidate => candidate.DBRef)
			.ToListAsync(cancellationToken);

		var handed = new List<int>();
		foreach (var dbref in survivors)
		{
			if (await _mediator.Send(new GetObjectNodeQuery(dbref), cancellationToken) is not AnySharpObject survivor)
			{
				continue;
			}

			var changed = false;
			var owner = await survivor.Object().Owner.WithCancellation(cancellationToken);
			if (seeds.Contains(owner.Object.Key))
			{
				await _mediator.Send(new SetObjectOwnerCommand(survivor, god), cancellationToken);
				changed = true;
			}

			if (survivor.AsOptionalContent is AnySharpContent content)
			{
				if (seeds.Contains((await content.Location()).Object().Key))
				{
					await _mediator.Send(new SetObjectLocationCommand(content, god), cancellationToken);
					changed = true;
				}

				// An exit's home is its destination, which is not a possession to hand over.
				if (!survivor.IsExit && await content.Home() is AnySharpContainer home && seeds.Contains(home.Object().Key))
				{
					await _mediator.Send(new SetObjectHomeCommand(content, god), cancellationToken);
					changed = true;
				}
			}

			if (changed)
			{
				handed.Add(dbref.Number);
			}
		}

		foreach (var (number, _, type) in SeededSystemObjects)
		{
			if (type != "PLAYER" ||
				await _mediator.Send(new GetObjectNodeQuery(new DBRef(number)), cancellationToken) is not
					(AnySharpObject and SharpPlayer seededPlayer))
			{
				continue;
			}

			await foreach (var channel in _mediator.CreateStream(new GetChannelsOwnedByQuery(seededPlayer.Object.DBRef),
								cancellationToken))
			{
				await _mediator.Send(new UpdateChannelOwnerCommand(channel, god), cancellationToken);
			}

			await _mediator.Send(new ReassignAttributeOwnerCommand(seededPlayer, god), cancellationToken);
		}

		if (handed.Count > 0)
		{
			context.Warn(ImportWarningKind.Objects, $"Gave God (#1) {handed.Count} object(s) that SharpMUSH's seeded system objects owned or " +
				$"held, so they keep working once the seeds are removed: {string.Join(", ", handed.Select(n => $"#{n}"))}.");
		}
	}

	/// <summary>
	/// Whether #0-#9 are still the objects migration seeded: all ten present with one shared creation
	/// time, and #3-#9 still named and typed as seeded.
	/// </summary>
	private async Task<bool> IsSeededWorldAsync(CancellationToken cancellationToken)
	{
		long? seededAt = null;
		for (var number = 0; number <= 9; number++)
		{
			if (await _mediator.Send(new GetObjectNodeQuery(new DBRef(number)), cancellationToken) is not AnySharpObject node)
			{
				return false;
			}

			var obj = node.Object();
			seededAt ??= obj.CreationTime;
			if (obj.CreationTime != seededAt)
			{
				return false;
			}

			if (number < 3)
			{
				continue;
			}

			var (_, name, type) = SeededSystemObjects[number - 3];
			if (!obj.Name.Equals(name, StringComparison.Ordinal) || !obj.Type.Equals(type, StringComparison.Ordinal))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Hands a seeded object the identity of the source object it stands in for: its name, God's
	/// password, and its PennMUSH times.
	/// </summary>
	/// <remarks>
	/// #0, #1 and #2 already exist in a migrated database, so the importer reuses them instead of
	/// creating them and never reaches the timestamp-aware create path. Left unstamped they keep the
	/// seed's startup time and their PennMUSH objids do not resolve — God's especially, which imported
	/// softcode references constantly. Every write goes through the Mediator: a running game has
	/// usually read these three already, and a raw store write would leave its cached copies stale.
	/// </remarks>
	private async Task<DBRef> AdoptSeededObjectAsync(AnySharpObject seeded, PennMUSHObject pennObject,
		CancellationToken cancellationToken)
	{
		var number = seeded.Object().Key;
		await _mediator.Send(new SetNameCommand(seeded, MarkupText.Plain(pennObject.Name)), cancellationToken);

		// Before the restamp, because the command carries the object as read before it. The order is
		// otherwise free: an imported PennMUSH hash validates against salt + plaintext, never the objid.
		if (seeded is SharpPlayer seededPlayer && !string.IsNullOrEmpty(pennObject.Password))
		{
			await _mediator.Send(new SetPlayerPasswordCommand(seededPlayer, ImportedPassword(pennObject.Password),
				StoredVerbatim), cancellationToken);
		}

		var (created, modified) = PennTimestamps(pennObject);
		if (created is null && modified is null)
		{
			return new DBRef(number);
		}

		// A source with no creation time keeps the seeded one, and with it the objid.
		var creation = created ?? seeded.Object().CreationTime;
		await _mediator.Send(new SetObjectTimestampsCommand(new DBRef(number), creation, modified),
			cancellationToken);
		_logger.LogDebug("Restamped reused object #{DBRef} with creation time {Created}", number, creation);

		return new DBRef(number, creation);
	}

	/// <summary>
	/// PennMUSH's creation/modification stamps, scaled into the milliseconds SharpMUSH stores.
	/// </summary>
	/// <remarks>
	/// PennMUSH keeps a <c>time_t</c> in seconds (<c>src/db.c</c> writes <c>o-&gt;creation_time</c>
	/// as an int) while SharpMUSH keeps milliseconds and puts them in the objid, so unscaled stamps
	/// would date every imported object to January 1970.
	/// <para>An object with no recorded creation time (a 0 field) defaults to now, since 1970 is not
	/// a more truthful answer than the import date.</para>
	/// </remarks>
	internal static (long? Created, long? Modified) PennTimestamps(PennMUSHObject pennObject)
		=> (pennObject.CreationTime > 0 ? pennObject.CreationTime * 1000 : null,
			pennObject.ModificationTime > 0 ? pennObject.ModificationTime * 1000 : null);

	/// <summary>
	/// The source's definition tables — its flags, powers and standard attributes — before the object,
	/// flag and attribute writes that resolve names against them.
	/// </summary>
	/// <remarks>
	/// <para>A definition this server already has, by name or by alias, is left exactly as it is: a
	/// built-in flag's permissions and type restrictions gate this server's own <c>@set</c> and
	/// permission checks, and a system definition cannot be rewritten at all. What the source has and
	/// this server does not is created without <see cref="SharpObjectFlag.System"/>, so an administrator
	/// can still drop it afterwards.</para>
	/// <para>PennMUSH's own definitions stay behind: <c>internal</c> among a flag's permissions marks
	/// server state rather than site configuration — CONNECTED is a live session, GOING a queued
	/// destruction — and the one internal standard attribute, XYXXY, is the password slot the parser
	/// lifts into <see cref="PennMUSHObject.Password"/>.</para>
	/// <para>Four collection reads front the pass and one create covers each new definition, so a stock
	/// table costs those reads rather than a point query per row. Every write goes through the Mediator,
	/// which invalidates the definition caches a running game has already read.</para>
	/// </remarks>
	private async Task ImportDefinitionsAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		await ImportFlagDefinitionsAsync(pennDatabase.FlagDefinitions, context, cancellationToken);
		await ImportPowerDefinitionsAsync(pennDatabase.PowerDefinitions, context, cancellationToken);
		await ImportAttributeDefinitionsAsync(pennDatabase, context, cancellationToken);
		await ImportRolesAsync(pennDatabase.Roles, pennDatabase.RoleCategories, context, cancellationToken);
		await ImportConfiguredAliasesAsync(pennDatabase, context, cancellationToken);
	}

	/// <summary>
	/// The roles the source's staff levels need. A role the world already has, by slug, is left as it is, so a
	/// second import keeps what an administrator changed. Written straight to the role registry, as the depowers are.
	/// </summary>
	private async Task ImportRolesAsync(List<SharpRole> roles, List<RoleCategory> categories, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		if (roles.Count == 0)
		{
			return;
		}

		if (_roleRegistry is null)
		{
			context.Warn(ImportWarningKind.Powers, $"Roles {string.Join(", ", roles.Select(r => r.Slug))} not imported: they need the role registry this import runs without");
			return;
		}

		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		var existing = (await _roleRegistry.Value.GetCategoriesAsync(CategoryKind.Role, cancellationToken))
			.Select(category => category.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var category in categories.Where(category => !existing.Contains(category.Name)))
		{
			await _roleRegistry.Value.UpsertCategoryAsync(CategoryKind.Role, category with { CreatedAt = now });
			context.Notes.Add($"Role category {category.Name}: created");
		}

		foreach (var role in roles)
		{
			if (await _roleRegistry.Value.GetRoleAsync(role.Slug, cancellationToken) is SharpRole kept)
			{
				if (string.Equals(kept.Category, role.Category, StringComparison.OrdinalIgnoreCase))
				{
					context.Notes.Add($"Role {role.Slug}: kept as this world has it");
				}
				else
				{
					context.WarnNeedsAction(ImportWarningKind.Powers, $"Role {role.Slug}: this world already has it, in {kept.Category}, " +
						$"so the objects that held {context.SourceName}'s {role.Name} get that role and what it allows. Rename one of them and assign it again");
				}

				continue;
			}

			await _roleRegistry.Value.UpsertRoleAsync(new SharpRole
			{
				Slug = role.Slug,
				Name = role.Name,
				Category = role.Category,
				Color = role.Color,
				Priority = role.Priority,
				Permissions = new Dictionary<string, PermissionState>(role.Permissions),
				CreatedAt = now,
				UpdatedAt = now
			});
			context.Notes.Add(role.Category == Categories.Staff
				? $"Role {role.Slug}: created at priority {role.Priority} for {context.SourceName}'s {role.Name} level"
				: $"Role {role.Slug}: created at priority {role.Priority} in {role.Category}");
		}
	}

	/// <summary>
	/// The source's object flags, under the rules in <see cref="ImportDefinitionsAsync"/>. A flag
	/// keeps every alias this server has not already spent elsewhere.
	/// </summary>
	private async Task ImportFlagDefinitionsAsync(List<PennMUSHFlagDefinition> definitions,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (definitions.Count == 0)
		{
			return;
		}

		var known = new KnownDefinitions(await _mediator.CreateStream(new GetAllObjectFlagsQuery(), cancellationToken)
			.Select(flag => new KnownDefinition(flag.Name, flag.Symbol, flag.TypeRestrictions, flag.Aliases ?? []))
			.ToArrayAsync(cancellationToken));

		var kept = new List<string>();
		var created = 0;

		foreach (var definition in definitions)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (definition.IsInternal)
			{
				continue;
			}

			if (known.Resolve(definition.Name) is { } existing)
			{
				kept.Add(definition.Name);
				ReportAliasesOfKept("Flag", definition, existing, known, context);
				ReportNarrowerKept("Flag", definition, existing, context);
				continue;
			}

			var letter = UsableLetter("Flag", definition, known, context);
			var aliases = UsableAliases("Flag", definition, known, context);
			var flag = await _mediator.Send(new CreateObjectFlagCommand(definition.Name, aliases, letter, false,
				[.. definition.SetPermissions], [.. definition.UnsetPermissions], [.. definition.Types]), cancellationToken);
			if (flag is null)
			{
				context.WarnNeedsAction(ImportWarningKind.Flags, $"Flag {definition.Name} from the source's flag table could not be created");
				continue;
			}

			known.Add(new KnownDefinition(flag.Name, flag.Symbol, flag.TypeRestrictions, aliases));
			created++;
		}

		ReportKept("flag", kept, context);
		_logger.LogInformation("Imported {Created} flag definitions, keeping SharpMUSH's for {Kept}", created, kept.Count);
	}

	/// <summary>
	/// The source's powers, under the rules in <see cref="ImportDefinitionsAsync"/>, every alias with them as
	/// a flag's are.
	/// </summary>
	private async Task ImportPowerDefinitionsAsync(List<PennMUSHFlagDefinition> definitions,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (definitions.Count == 0)
		{
			return;
		}

		var known = new KnownDefinitions(await _mediator.CreateStream(new GetPowersQuery(), cancellationToken)
			.Select(power => new KnownDefinition(power.Name, power.Symbol, power.TypeRestrictions, power.Aliases))
			.ToArrayAsync(cancellationToken));

		var kept = new List<string>();
		var created = 0;

		foreach (var definition in definitions)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (definition.IsInternal)
			{
				continue;
			}

			if (known.Resolve(definition.Name) is { } existing)
			{
				kept.Add(definition.Name);
				ReportAliasesOfKept("Power", definition, existing, known, context);
				ReportNarrowerKept("Power", definition, existing, context);
				continue;
			}

			var letter = UsableLetter("Power", definition, known, context);
			var aliases = UsableAliases("Power", definition, known, context);

			var power = await _mediator.Send(new CreatePowerCommand(definition.Name, aliases, letter, false,
				[.. definition.SetPermissions], [.. definition.UnsetPermissions], [.. definition.Types]), cancellationToken);
			if (power is null)
			{
				context.WarnNeedsAction(ImportWarningKind.Powers, $"Power {definition.Name} from the source's power table could not be created");
				continue;
			}

			known.Add(new KnownDefinition(power.Name, power.Symbol, power.TypeRestrictions, aliases));
			created++;
		}

		ReportKept("power", kept, context);
		_logger.LogInformation("Imported {Created} power definitions, keeping SharpMUSH's for {Kept}", created, kept.Count);
	}

	/// <summary>
	/// The source's standard attributes: the default flags an attribute of each name is created with.
	/// </summary>
	/// <remarks>
	/// The table is read whole through <see cref="GetAllAttributeEntriesQuery"/> rather than a point
	/// query per row, which a 213-name stock table would make 213 of.
	/// </remarks>
	private async Task ImportAttributeDefinitionsAsync(PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		var definitions = pennDatabase.AttributeDefinitions;
		if (definitions.Count == 0)
		{
			return;
		}

		var flagTable = await _mediator.CreateStream(new GetAttributeFlagsQuery(), cancellationToken)
			.ToArrayAsync(cancellationToken);
		var known = new HashSet<string>(await _mediator.CreateStream(new GetAllAttributeEntriesQuery(), cancellationToken)
			.Select(entry => entry.Name).ToArrayAsync(cancellationToken), StringComparer.OrdinalIgnoreCase);

		var kept = new List<string>();
		var aliased = new List<string>();
		var created = 0;

		foreach (var definition in definitions)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (definition.IsInternal)
			{
				continue;
			}

			// SharpMUSH reads through PennMUSH's own attralias (DESC is DESCRIBE) but has no table for
			// others, so only an alias beyond those is lost.
			aliased.AddRange(definition.Aliases.Where(alias =>
				!(AttributeService.StandardAttributeAliases.TryGetValue(alias, out var realName)
					&& realName.Equals(definition.Name, StringComparison.OrdinalIgnoreCase))));

			if (!known.Add(definition.Name))
			{
				await SetWriteKeyAsync(definition, cancellationToken);
				kept.Add(definition.Name);
				continue;
			}

			if (definition.Data.Length > 0)
			{
				context.Warn(ImportWarningKind.Attributes, $"Standard attribute {definition.Name}: its default value is not imported, " +
					"because SharpMUSH's attribute table holds none");
			}

			if (definition.Creator is { } creator && creator != 0 && creator != pennDatabase.GodPlayer)
			{
				context.Warn(ImportWarningKind.Attributes, $"Standard attribute {definition.Name}: #{creator} defined it in the source, " +
					"which SharpMUSH's attribute table does not record");
			}

			// One flag name SharpMUSH does not know fails the whole set, as string_to_atrflagsets does
			// (src/attrib.c): the definition arrives with no default flags rather than with some of them.
			var named = definition.Flags.Select(flagTable.Named).ToArray();
			string[] flags = [.. named.OfType<SharpAttributeFlag>().Select(flag => flag.Name)];
			if (flags.Length != named.Length)
			{
				context.Warn(ImportWarningKind.Attributes, $"Standard attribute {definition.Name}: its default flags " +
					$"[{string.Join(", ", definition.Flags)}] are not imported: {ErrorMessages.Returns.UnrecognizedAttributeFlag}");
				flags = [];
			}

			// Create-if-absent, not the upsert @attribute/access needs: the table was read once, up at
			// the top, so a name absent then can have been defined since by a concurrent import or by a
			// live @attribute. The check and the write have to be one step for this pass to keep the
			// promise it makes about definitions this server already has.
			if (await _mediator.Send(new CreateAttributeEntryIfAbsentCommand(definition.Name, flags), cancellationToken) is null)
			{
				await SetWriteKeyAsync(definition, cancellationToken);
				kept.Add(definition.Name);
				continue;
			}

			await SetWriteKeyAsync(definition, cancellationToken);
			created++;
		}

		ReportKept("standard attribute", kept, context);
		if (aliased.Count > 0)
		{
			context.Warn(ImportWarningKind.Attributes, $"{aliased.Count} source attribute alias(es) are not imported, because SharpMUSH " +
				$"resolves an attribute name without them ({Sample(aliased)})");
		}

		_logger.LogInformation("Imported {Created} standard attribute definitions, keeping SharpMUSH's for {Kept}",
			created, kept.Count);
	}

	/// <summary>
	/// Gives the attribute the write key the source calls for. A standard attribute this server already has takes it too,
	/// unless it has a key of its own.
	/// </summary>
	private async Task SetWriteKeyAsync(PennMUSHAttributeDefinition definition, CancellationToken cancellationToken)
	{
		if (definition.WriteKey is { } key
			&& await _mediator.Send(new GetAttributeEntryQuery(definition.Name.ToUpperInvariant()), cancellationToken) is { WriteLock: null } entry)
		{
			await _mediator.Send(new SetAttributeEntryLockCommand(entry.Name, AttributeLockKind.Write, key), cancellationToken);
		}
	}

	/// <summary>A definition this server already has, reduced to what an imported one is checked against.</summary>
	private sealed record KnownDefinition(string Name, string Symbol, string[] TypeRestrictions, string[] Aliases);

	/// <summary>
	/// The definitions this server already has, and every name — each one's own and its aliases — that
	/// resolves to one. A name wins over an alias, as it does in the store's own lookup.
	/// </summary>
	private sealed class KnownDefinitions
	{
		private readonly Dictionary<string, KnownDefinition> _byName = new(StringComparer.OrdinalIgnoreCase);
		private readonly List<KnownDefinition> _all;

		public KnownDefinitions(IEnumerable<KnownDefinition> definitions)
		{
			_all = [.. definitions];
			foreach (var definition in _all)
			{
				_byName[definition.Name] = definition;
			}

			foreach (var alias in _all.SelectMany(definition => definition.Aliases.Select(alias => (alias, definition))))
			{
				_byName.TryAdd(alias.alias, alias.definition);
			}
		}

		public KnownDefinition? Resolve(string name) => _byName.GetValueOrDefault(name);

		/// <summary>
		/// The definition already spending a letter on an object type one of <paramref name="types"/>
		/// covers, if any. PennMUSH allows a letter one meaning per type (<c>letter_to_flagptr</c>,
		/// src/flags.c), which is why SharpMUSH can seed ABODE and ANSI both on <c>A</c>.
		/// </summary>
		public KnownDefinition? LetterHolder(string letter, List<string> types)
			=> letter.Length == 0
				? null
				: _all.Find(definition => definition.Symbol == letter && Overlaps(definition.TypeRestrictions, types));

		public void Add(KnownDefinition definition)
		{
			_all.Add(definition);
			_byName[definition.Name] = definition;
			foreach (var alias in definition.Aliases)
			{
				_byName.TryAdd(alias, definition);
			}
		}

		/// <summary>Whether two type restrictions can meet on one object; empty means any type.</summary>
		private static bool Overlaps(string[] left, List<string> right)
			=> left.Length == 0 || right.Count == 0 || left.Intersect(right, StringComparer.OrdinalIgnoreCase).Any();
	}

	/// <summary>Where the report files a warning about a definition of <paramref name="kind"/>, Flag or Power.</summary>
	private static ImportWarningKind KindOf(string kind) => kind == "Power" ? ImportWarningKind.Powers : ImportWarningKind.Flags;

	/// <summary>
	/// The source aliases an imported definition may keep. One this server already resolves elsewhere
	/// would shadow that definition, so it is dropped and reported.
	/// </summary>
	private static string[] UsableAliases(string kind, PennMUSHFlagDefinition definition, KnownDefinitions known,
		PennMUSHConversionContext context)
	{
		var usable = new List<string>(definition.Aliases.Count);
		foreach (var alias in definition.Aliases)
		{
			if (known.Resolve(alias) is { } holder)
			{
				context.Warn(KindOf(kind),
					$"{kind} {definition.Name}: its alias {alias} is not imported, because {holder.Name} answers to it here");
			}
			else
			{
				usable.Add(alias);
			}
		}

		return [.. usable];
	}

	/// <summary>
	/// The letter an imported definition may keep. One this server already spends on a definition of an
	/// overlapping type is dropped and reported; the definition itself still arrives.
	/// </summary>
	private static string UsableLetter(string kind, PennMUSHFlagDefinition definition, KnownDefinitions known,
		PennMUSHConversionContext context)
	{
		if (known.LetterHolder(definition.Letter, definition.Types) is not { } holder)
		{
			return definition.Letter;
		}

		context.Warn(KindOf(kind),
			$"{kind} {definition.Name}: its letter {definition.Letter} is not imported, because {holder.Name} uses it here");
		return string.Empty;
	}

	/// <summary>
	/// What a source definition this server already has loses by that: a name it answered to there and
	/// does not here, or one that means something else here, both of which imported softcode may use.
	/// </summary>
	private static void ReportAliasesOfKept(string kind, PennMUSHFlagDefinition definition, KnownDefinition existing,
		KnownDefinitions known, PennMUSHConversionContext context)
	{
		foreach (var alias in definition.Aliases)
		{
			switch (known.Resolve(alias))
			{
				case null:
					context.Warn(KindOf(kind),
						$"{kind} {existing.Name}: SharpMUSH's own definition is kept and does not answer to {alias}");
					break;

				case { } other when !other.Name.Equals(existing.Name, StringComparison.OrdinalIgnoreCase):
					context.Warn(KindOf(kind), $"{kind} {existing.Name}: {alias} names it in the source, but {other.Name} here");
					break;
			}
		}
	}

	/// <summary>
	/// What an imported object loses to a definition this server keeps a narrower version of. A flag
	/// the source allowed on a type this server does not will be refused object by object in
	/// <see cref="SetFlagsAsync"/>, which is far from the table that knew the source's own type list.
	/// </summary>
	private static void ReportNarrowerKept(string kind, PennMUSHFlagDefinition definition, KnownDefinition existing,
		PennMUSHConversionContext context)
	{
		if (existing.TypeRestrictions.Length == 0 || definition.Types.Count == 0)
		{
			return;
		}

		var lost = definition.Types.Except(existing.TypeRestrictions, StringComparer.OrdinalIgnoreCase).ToArray();
		if (lost.Length == 0)
		{
			return;
		}

		context.Warn(KindOf(kind), $"{kind} {existing.Name}: the source allows it on {string.Join(" ", lost)}, " +
			"which SharpMUSH's own definition does not, so objects of those types will not keep it");
	}

	/// <summary>
	/// The source definitions this server already has, as one note for the lot: a stock PennMUSH table
	/// overlaps SharpMUSH's almost entirely, and a line each would bury the rest of the report.
	/// </summary>
	private static void ReportKept(string kind, List<string> kept, PennMUSHConversionContext context)
	{
		if (kept.Count == 0)
		{
			return;
		}

		context.Notes.Add($"{kept.Count} source {kind} definition(s) already exist here, " +
			$"so SharpMUSH's own are kept: {string.Join(" ", kept)}");
	}

	private static string Sample(List<string> names)
		=> $"{string.Join(" ", names.Take(10))}{(names.Count > 10 ? " ..." : "")}";

	private async Task<(int players, int rooms, int things, int exits)> CreateObjectsAsync(
		PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		_logger.LogInformation("Object creation phase - converting {Count} objects", pennDatabase.Objects.Count);

		if (pennDatabase.Objects.Count == 0)
		{
			_logger.LogInformation("Empty database - no objects to convert");
			return (0, 0, 0, 0);
		}

		await RemoveSeededSystemObjectsAsync(context, cancellationToken);

		var counts = new ConvertedCounts();

		// Migration seeds #0-#2 the way PennMUSH's create_minimal_db lays out every database: Room Zero,
		// God (PennMUSH hardcodes GOD as #1) and the Master Room (MASTER_ROOM must be a room). A seeded
		// object stands in for the source's only when both are the same type; a source object of any
		// other type at those numbers is created in the main loop like the rest. A source that lacks one
		// of them still maps its number onto the seeded object, so references to it resolve.
		var godPlayer = await SeedGodAsync(pennDatabase, context, counts, cancellationToken);
		var limboDbRef = await SeedLimboAsync(pennDatabase, context, counts, godPlayer, cancellationToken);
		await SeedMasterRoomAsync(pennDatabase, context, counts, cancellationToken);

		await CreateSourceObjectsAsync(pennDatabase, context, counts, godPlayer, limboDbRef, cancellationToken);

		var withPennies = pennDatabase.Objects.Count(o => o.Pennies > 0);
		if (withPennies > 0)
		{
			context.Warn(ImportWarningKind.Objects, $"Pennies on {withPennies} object(s) were not imported: SharpMUSH does not track money.");
		}

		return (counts.Players, counts.Rooms, counts.Things, counts.Exits);
	}

	/// <summary>How many objects of each type the object creation phase converted.</summary>
	private sealed class ConvertedCounts
	{
		public int Players { get; private set; }
		public int Rooms { get; private set; }
		public int Things { get; private set; }
		public int Exits { get; private set; }

		public void Add(PennMUSHObjectType type)
		{
			switch (type)
			{
				case PennMUSHObjectType.Player: Players++; break;
				case PennMUSHObjectType.Room: Rooms++; break;
				case PennMUSHObjectType.Thing: Things++; break;
				case PennMUSHObjectType.Exit: Exits++; break;
			}
		}
	}

	/// <summary>God, #1: the seeded player adopted, or created from the source's #1 or as a default.</summary>
	private async Task<SharpPlayer> SeedGodAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		ConvertedCounts counts, CancellationToken cancellationToken)
	{
		var godDbRef = await GodDbRefAsync(pennDatabase, context, counts, cancellationToken);

		return await _mediator.Send(new GetObjectNodeQuery(godDbRef), cancellationToken) is AnySharpObject and SharpPlayer godPlayer
			? godPlayer
			: throw new InvalidOperationException("Failed to retrieve God player after creation or reuse");
	}

	private async Task<DBRef> GodDbRefAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		ConvertedCounts counts, CancellationToken cancellationToken)
	{
		var dbrefMapping = context.DbrefMapping;
		var godPennObject = pennDatabase.GetObject(1);
		var existingPlayer1 = await _mediator.Send(new GetObjectNodeQuery(new DBRef(1)), cancellationToken);

		if (existingPlayer1 is AnySharpObject seededGod and SharpPlayer)
		{
			var seededGodDbRef = new DBRef(1);
			if (godPennObject?.Type == PennMUSHObjectType.Player)
			{
				seededGodDbRef = await AdoptSeededObjectAsync(seededGod, godPennObject, cancellationToken);
				counts.Add(PennMUSHObjectType.Player);
				_logger.LogInformation("Reusing existing God player #1 from database migration: {Name}", godPennObject.Name);
			}

			if (godPennObject is null || godPennObject.Type == PennMUSHObjectType.Player)
			{
				dbrefMapping[1] = seededGodDbRef;
			}

			return seededGodDbRef;
		}

		if (godPennObject?.Type == PennMUSHObjectType.Player)
		{
			var (godCreated, godModified) = PennTimestamps(godPennObject);
			var godDbRef = await _mediator.Send(new CreatePlayerCommand(
				godPennObject.Name,
				ImportedPassword(godPennObject.Password),
				new DBRef(0), // Limbo room (will create or reuse next)
				new DBRef(0), // Home is also Limbo
				QuotaFor(godPennObject, pennDatabase),
				StoredVerbatim,
				ApplyDefaultFlags: false,
				godCreated,
				godModified,
				godPennObject.DBRef), cancellationToken);

			dbrefMapping[1] = godDbRef;
			counts.Add(PennMUSHObjectType.Player);
			_logger.LogInformation("Created God player #{PennDBRef} -> {SharpDBRef}: {Name}", 1, godDbRef, godPennObject.Name);
			return godDbRef;
		}

		var defaultGodDbRef = await _mediator.Send(new CreatePlayerCommand(
			"God",
			PasswordService.LockedHash,
			new DBRef(0),
			new DBRef(0),
			10000,
			StoredVerbatim,
			ApplyDefaultFlags: false), cancellationToken);
		if (godPennObject is null)
		{
			dbrefMapping[1] = defaultGodDbRef;
		}

		_logger.LogWarning("Created default God player as #{PennDBRef} was not a player", 1);
		return defaultGodDbRef;
	}

	/// <summary>Room Zero, #0: the seeded room adopted, or created from the source's #0 or as a default.</summary>
	private async Task<DBRef> SeedLimboAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		ConvertedCounts counts, SharpPlayer godPlayer, CancellationToken cancellationToken)
	{
		var dbrefMapping = context.DbrefMapping;
		var room0Penn = pennDatabase.GetObject(0);
		var existingRoom0 = await _mediator.Send(new GetObjectNodeQuery(new DBRef(0)), cancellationToken);

		if (existingRoom0 is AnySharpObject seededRoom0 and SharpRoom)
		{
			var seededRoom0DbRef = new DBRef(0);
			if (room0Penn?.Type == PennMUSHObjectType.Room)
			{
				seededRoom0DbRef = await AdoptSeededObjectAsync(seededRoom0, room0Penn, cancellationToken);
				counts.Add(PennMUSHObjectType.Room);
				_logger.LogInformation("Reusing existing Limbo room #0 from database migration: {Name}", room0Penn.Name);
			}

			if (room0Penn is null || room0Penn.Type == PennMUSHObjectType.Room)
			{
				dbrefMapping[0] = seededRoom0DbRef;
			}

			return seededRoom0DbRef;
		}

		if (room0Penn?.Type == PennMUSHObjectType.Room)
		{
			var (room0Created, room0Modified) = PennTimestamps(room0Penn);
			var room0DbRef = await _mediator.Send(
				new CreateRoomCommand(room0Penn.Name, godPlayer, ApplyDefaultFlags: false, room0Created, room0Modified,
					room0Penn.DBRef),
				cancellationToken);
			dbrefMapping[0] = room0DbRef;
			counts.Add(PennMUSHObjectType.Room);
			_logger.LogInformation("Created Limbo room #{PennDBRef} -> {SharpDBRef}: {Name}", 0, room0DbRef, room0Penn.Name);
			return room0DbRef;
		}

		var defaultRoom0DbRef = await _mediator.Send(new CreateRoomCommand("Limbo", godPlayer, ApplyDefaultFlags: false),
			cancellationToken);
		if (room0Penn is null)
		{
			dbrefMapping[0] = defaultRoom0DbRef;
		}

		_logger.LogWarning("Created default Limbo room as #{PennDBRef} was not a room", 0);
		return defaultRoom0DbRef;
	}

	/// <summary>The Master Room, #2: the seeded room adopted when the source's #2 is a room too, or absent.</summary>
	private async Task SeedMasterRoomAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		ConvertedCounts counts, CancellationToken cancellationToken)
	{
		var room2Penn = pennDatabase.GetObject(2);
		if (await _mediator.Send(new GetObjectNodeQuery(new DBRef(2)), cancellationToken) is not (AnySharpObject seededRoom2 and SharpRoom))
		{
			return;
		}

		if (room2Penn?.Type == PennMUSHObjectType.Room)
		{
			context.DbrefMapping[2] = await AdoptSeededObjectAsync(seededRoom2, room2Penn, cancellationToken);
			counts.Add(PennMUSHObjectType.Room);
			_logger.LogInformation("Reusing existing Master Room #2 from database migration: {Name}", room2Penn.Name);
		}
		else if (room2Penn is null)
		{
			context.DbrefMapping[2] = new DBRef(2);
		}
	}

	/// <summary>Creates every source object no seeded object stands in for, recording what each became.</summary>
	private async Task CreateSourceObjectsAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		ConvertedCounts counts, SharpPlayer godPlayer, DBRef limboDbRef, CancellationToken cancellationToken)
	{
		var dbrefMapping = context.DbrefMapping;
		SharpRoom? room0 = null; // Cache the limbo room to avoid repeated lookups

		// A stable sort: every source object in dump order, then the #0-#2 that cannot keep their number.
		var done = 0;
		foreach (var pennObj in pennDatabase.Objects.OrderBy(o => o.DBRef <= 2))
		{
			cancellationToken.ThrowIfCancellationRequested();
			context.Advance?.Invoke(++done);

			// Skip the seeded objects already standing in for source objects
			if (dbrefMapping.ContainsKey(pennObj.DBRef))
			{
				continue;
			}

			if (pennObj.Type is not (PennMUSHObjectType.Player or PennMUSHObjectType.Room
					or PennMUSHObjectType.Thing or PennMUSHObjectType.Exit))
			{
				context.Warn(ImportWarningKind.Objects, $"Unknown object type for #{pennObj.DBRef}: {pennObj.Type}");
				continue;
			}

			try
			{
				// Only a source #0-#2 of another type than the seeded Room Zero, God or Master Room gets here,
				// and those three stay: it takes the next free number instead, and the summary says so. These
				// come last, so that number is past every source object's.
				int? requested = pennObj.DBRef > 2 ? pennObj.DBRef : null;

				var newDbRef = pennObj.Type switch
				{
					PennMUSHObjectType.Player => await CreatePlayerAsync(pennObj, pennDatabase, limboDbRef, requested, cancellationToken),
					PennMUSHObjectType.Room => await CreateRoomAsync(pennObj, godPlayer, requested, cancellationToken),
					PennMUSHObjectType.Thing => await CreateThingAsync(pennObj, godPlayer,
						room0 ??= await LimboRoomAsync(limboDbRef, cancellationToken), requested, cancellationToken),
					PennMUSHObjectType.Exit => await CreateExitAsync(pennObj, godPlayer,
						room0 ??= await LimboRoomAsync(limboDbRef, cancellationToken), requested, cancellationToken),
					_ => throw new UnreachableException()
				};
				counts.Add(pennObj.Type);

				dbrefMapping[pennObj.DBRef] = newDbRef;
				if (requested is null)
				{
					context.Warn(ImportWarningKind.Objects, $"#{pennObj.DBRef} ({pennObj.Name}) is a {pennObj.Type}, but SharpMUSH's #{pennObj.DBRef} " +
						$"must stay a {(pennObj.DBRef == 1 ? "player" : "room")}; it was imported as #{newDbRef.Number}.");
				}

				_logger.LogDebug("Created object #{PennDBRef} -> {SharpDBRef}: {Name}",
					pennObj.DBRef, newDbRef, pennObj.Name);
			}
			catch (Exception ex)
			{
				var error = $"Failed to convert object #{pennObj.DBRef} ({pennObj.Name}): {ex.Message}";
				_logger.LogError(ex, "Conversion error for object #{DBRef}", pennObj.DBRef);
				context.Errors.Add(error);
			}
		}
	}

	private async Task<SharpRoom> LimboRoomAsync(DBRef limboDbRef, CancellationToken cancellationToken)
		=> await _mediator.Send(new GetObjectNodeQuery(limboDbRef), cancellationToken) is AnySharpObject and SharpRoom limbo
			? limbo
			: throw new InvalidOperationException("Failed to retrieve Limbo room");

	// Players start in Limbo temporarily
	private async Task<DBRef> CreatePlayerAsync(PennMUSHObject pennObj, PennMUSHDatabase pennDatabase, DBRef limboDbRef,
		int? requested, CancellationToken cancellationToken)
	{
		var (created, modified) = PennTimestamps(pennObj);
		return await _mediator.Send(new CreatePlayerCommand(
			pennObj.Name,
			ImportedPassword(pennObj.Password),
			limboDbRef, // Start in Limbo
			limboDbRef, // Home is Limbo for now
			QuotaFor(pennObj, pennDatabase),
			StoredVerbatim,
			ApplyDefaultFlags: false,
			created,
			modified,
			requested), cancellationToken);
	}

	// Rooms are created with God as owner initially
	private async Task<DBRef> CreateRoomAsync(PennMUSHObject pennObj, SharpPlayer godPlayer, int? requested,
		CancellationToken cancellationToken)
	{
		var (created, modified) = PennTimestamps(pennObj);
		return await _mediator.Send(
			new CreateRoomCommand(pennObj.Name, godPlayer, ApplyDefaultFlags: false, created, modified, requested),
			cancellationToken);
	}

	// Things need location and home - use Limbo temporarily
	private async Task<DBRef> CreateThingAsync(PennMUSHObject pennObj, SharpPlayer godPlayer, SharpRoom limbo,
		int? requested, CancellationToken cancellationToken)
	{
		var (created, modified) = PennTimestamps(pennObj);
		return await _mediator.Send(new CreateThingCommand(
			pennObj.Name,
			limbo, // Start in Limbo
			godPlayer, // God owns it temporarily
			limbo, // Home is Limbo for now
			ApplyDefaultFlags: false,
			created,
			modified,
			requested), cancellationToken);
	}

	// Exits need location - use Limbo temporarily
	private async Task<DBRef> CreateExitAsync(PennMUSHObject pennObj, SharpPlayer godPlayer, SharpRoom limbo,
		int? requested, CancellationToken cancellationToken)
	{
		var (created, modified) = PennTimestamps(pennObj);
		var (exitName, aliases) = ExitNameAndAliases(pennObj);
		return await _mediator.Send(new CreateExitCommand(
			exitName,
			aliases,
			limbo, // Start in Limbo
			godPlayer, // God owns it temporarily
			ApplyDefaultFlags: false,
			created,
			modified,
			requested), cancellationToken);
	}

	/// <summary>
	/// A player's quota limit. SharpMUSH's quota is the limit itself; PennMUSH keeps what is left of it
	/// in the RQUOTA attribute (src/wiz.c, <c>do_quota</c>), so the limit is what the player owns plus
	/// that. Without RQUOTA PennMUSH would derive one from its own <c>starting_quota</c>, which the dump
	/// does not carry, so this game's stands in, never below what the player already owns.
	/// </summary>
	private int QuotaFor(PennMUSHObject player, PennMUSHDatabase pennDatabase)
	{
		// PennMUSH does not count the player itself (get_current_quota in src/predicat.c).
		var owned = pennDatabase.Objects.Count(o => o.Owner == player.DBRef && o.DBRef != player.DBRef);
		var remaining = player.Attributes.Find(a => a.Name.Equals(RemainingQuota, StringComparison.OrdinalIgnoreCase));
		return remaining is not null && int.TryParse(remaining.Value, out var left)
			? owned + left
			: Math.Max(owned, (int)_options.CurrentValue.Limit.StartingQuota);
	}

	/// <summary>PennMUSH's remaining-quota attribute, which becomes the player's quota rather than an attribute.</summary>
	private const string RemainingQuota = "RQUOTA";

	private async Task EstablishRelationshipsAsync(
		PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		_logger.LogInformation("Establishing object relationships for {Count} objects", pennDatabase.Objects.Count);

		foreach (var pennObj in ArrivalOrder(pennDatabase))
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!context.DbrefMapping.TryGetValue(pennObj.DBRef, out var sharpDbRef)
				|| await _mediator.Send(new GetObjectNodeQuery(sharpDbRef), cancellationToken) is not AnySharpObject sharpObj)
			{
				continue;
			}

			try
			{
				await SetLocationAsync(pennObj, sharpObj, context, cancellationToken);
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Location error for object #{DBRef}", pennObj.DBRef);
				context.Errors.Add($"Failed to set the location of object #{pennObj.DBRef}: {ex.Message}");
			}
		}

		var done = 0;
		foreach (var pennObj in pennDatabase.Objects)
		{
			cancellationToken.ThrowIfCancellationRequested();
			context.Advance?.Invoke(++done);

			if (!context.DbrefMapping.TryGetValue(pennObj.DBRef, out var sharpDbRef))
			{
				continue;
			}

			try
			{
				await EstablishObjectRelationshipsAsync(pennObj, sharpDbRef, context, cancellationToken);
			}
			catch (Exception ex)
			{
				var error = $"Failed to establish relationships for object #{pennObj.DBRef}: {ex.Message}";
				_logger.LogError(ex, "Relationship error for object #{DBRef}", pennObj.DBRef);
				context.Errors.Add(error);
			}
		}
	}

	private async Task EstablishObjectRelationshipsAsync(PennMUSHObject pennObj, DBRef sharpDbRef,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (await _mediator.Send(new GetObjectNodeQuery(sharpDbRef), cancellationToken) is not AnySharpObject sharpObj)
		{
			context.Warn(ImportWarningKind.Objects, $"Could not retrieve object #{sharpDbRef} for relationship setup");
			return;
		}

		await LinkExitAsync(pennObj, sharpObj, context, cancellationToken);
		await SetParentAsync(pennObj, sharpObj, context, cancellationToken);
		await SetZoneAsync(pennObj, sharpObj, context, cancellationToken);
		await SetOwnerAsync(pennObj, sharpObj, context, cancellationToken);
		await SetHomeOrDropToAsync(pennObj, sharpObj, context, cancellationToken);
		await SetLinkTypeAsync(pennObj, sharpObj, context, cancellationToken);
		await SetFlagsAsync(pennObj, sharpObj, context, cancellationToken);
		await SetPowersAsync(pennObj, sharpObj, context, cancellationToken);
		await AssignRolesAsync(pennObj, sharpObj, cancellationToken);
		await SetWarningsAsync(pennObj, sharpObj, context, cancellationToken);
	}

	/// <summary>
	/// The order to place objects in so that each container lists its contents as PennMUSH's contents
	/// list did. A container lists its newest arrival first, so the head of each list is placed last.
	/// An object no list reaches comes before them all, in dump order.
	/// </summary>
	internal static IEnumerable<PennMUSHObject> ArrivalOrder(PennMUSHDatabase pennDatabase)
	{
		var byDbref = pennDatabase.Objects.DistinctBy(o => o.DBRef).ToDictionary(o => o.DBRef);
		var position = new Dictionary<int, int>();
		foreach (var container in pennDatabase.Objects)
		{
			var index = 0;
			for (var next = container.Contents;
				next >= 0 && byDbref.TryGetValue(next, out var item) && item.Location == container.DBRef && position.TryAdd(next, index);
				next = item.Next)
			{
				index++;
			}
		}

		return pennDatabase.Objects.OrderByDescending(o => position.GetValueOrDefault(o.DBRef, int.MaxValue));
	}

	/// <summary>Handle location for content objects (players, things, exits).</summary>
	private async Task SetLocationAsync(PennMUSHObject pennObj, AnySharpObject sharpObj,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (pennObj.Type == PennMUSHObjectType.Room || pennObj.Location < 0)
		{
			return;
		}

		if (!context.DbrefMapping.TryGetValue(pennObj.Location, out var locationDbRef))
		{
			// PennMUSH's dbck sends a player or thing whose location is gone to its home. Anything else
			// stays in Limbo, where the conversion created it.
			if (pennObj.Type == PennMUSHObjectType.Exit || pennObj.Link < 0 || pennObj.Link == pennObj.DBRef
				|| !context.DbrefMapping.TryGetValue(pennObj.Link, out locationDbRef))
			{
				context.Warn(ImportWarningKind.Objects, $"Location #{pennObj.Location} of #{pennObj.DBRef} is not in the import; it was left in {await LimboAsync()}");
				return;
			}
		}

		var locationObj = await _mediator.Send(new GetObjectNodeQuery(locationDbRef), cancellationToken);

		// Rooms aren't content
		if (ContainerOf(locationObj) is not AnySharpContainer container || ContentOf(sharpObj) is not AnySharpContent content)
		{
			if (!context.DbrefMapping.ContainsKey(pennObj.Location))
				context.Warn(ImportWarningKind.Objects, $"Location #{pennObj.Location} of #{pennObj.DBRef} is not in the import, and its home #{pennObj.Link} cannot hold it; it was left in {await LimboAsync()}");
			return;
		}

		if (!context.DbrefMapping.ContainsKey(pennObj.Location))
			context.Warn(ImportWarningKind.Objects, $"Location #{pennObj.Location} of #{pennObj.DBRef} is not in the import; it was put in its home #{pennObj.Link}");

		// A conversion is building a world out of a dump, not moving anyone: there is no
		// actor, no parser and nobody present to notify, so this places the object
		// directly rather than going through the movement pipeline and its triads.
		var currentContainer = await content.Location();

		await _mediator.Send(new MoveObjectCommand(
			content,
			container,
			Enactor: null,
			IsSilent: true,
			Cause: "conversion",
			OldContainer: currentContainer.Object().DBRef), cancellationToken);
		return;

		// Where the conversion created the object, which is where it stays.
		async ValueTask<string> LimboAsync() => ContentOf(sharpObj) is AnySharpContent created
			? $"#{(await created.Location()).Object().DBRef.Number}"
			: "Limbo";
	}

	private async Task LinkExitAsync(PennMUSHObject pennObj, AnySharpObject sharpObj,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (pennObj.Type != PennMUSHObjectType.Exit || pennObj.Link < 0)
		{
			return;
		}

		if (!context.DbrefMapping.TryGetValue(pennObj.Link, out var destDbRef))
		{
			context.Warn(ImportWarningKind.Objects, $"Destination #{pennObj.Link} of exit #{pennObj.DBRef} is not in the import; the exit was left unlinked");
			return;
		}

		var destObj = await _mediator.Send(new GetObjectNodeQuery(destDbRef), cancellationToken);

		if (ContainerOf(destObj) is AnySharpContainer container && sharpObj is SharpExit exit)
		{
			await _mediator.Send(new LinkExitCommand(exit, container), cancellationToken);
			_logger.LogDebug("Linked exit #{PennDBRef} to destination #{DestDBRef}", pennObj.DBRef, pennObj.Link);
		}
	}

	private async Task SetParentAsync(PennMUSHObject pennObj, AnySharpObject sharpObj,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (pennObj.Parent < 0)
		{
			return;
		}

		if (!context.DbrefMapping.TryGetValue(pennObj.Parent, out var parentDbRef))
		{
			context.Warn(ImportWarningKind.Objects, $"Parent #{pennObj.Parent} of #{pennObj.DBRef} is not in the import; it was dropped");
			return;
		}

		if (await _mediator.Send(new GetObjectNodeQuery(parentDbRef), cancellationToken) is AnySharpObject parentObj)
		{
			await _mediator.Send(new SetObjectParentCommand(sharpObj, parentObj), cancellationToken);
			_logger.LogDebug("Set parent for #{PennDBRef} to #{ParentDBRef}", pennObj.DBRef, pennObj.Parent);
		}
		else
		{
			context.Warn(ImportWarningKind.Objects, $"Parent object #{pennObj.Parent} not found for object #{pennObj.DBRef}");
		}
	}

	/// <summary>
	/// Puts the object in the zones it was in, in order. A zone the import does not hold is dropped with a warning, and
	/// the next one up takes its place.
	/// </summary>
	private async Task SetZoneAsync(PennMUSHObject pennObj, AnySharpObject sharpObj,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		List<AnySharpObject> zones = [];
		foreach (var zone in pennObj.Zone < 0 ? pennObj.FurtherZones : [pennObj.Zone, .. pennObj.FurtherZones])
		{
			if (!context.DbrefMapping.TryGetValue(zone, out var zoneDbRef))
			{
				context.Warn(ImportWarningKind.Objects, $"Zone #{zone} of #{pennObj.DBRef} is not in the import; it was dropped");
			}
			else if (await _mediator.Send(new GetObjectNodeQuery(zoneDbRef), cancellationToken) is AnySharpObject zoneObj)
			{
				zones.Add(zoneObj);
			}
			else
			{
				context.Warn(ImportWarningKind.Objects, $"Zone object #{zone} not found for object #{pennObj.DBRef}");
			}
		}

		switch (zones)
		{
			case []:
				return;
			case [var only]:
				await _mediator.Send(new SetObjectZoneCommand(sharpObj, only), cancellationToken);
				break;
			default:
				await _mediator.Send(new SetObjectZonesCommand(sharpObj, zones), cancellationToken);
				break;
		}

		_logger.LogDebug("Set zones for #{PennDBRef}", pennObj.DBRef);
	}

	/// <summary>The SharpMUSH object a source dbref became, or none if it was not imported.</summary>
	private async Task<AnyOptionalSharpObject> MappedAsync(int pennDbref, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
		=> context.DbrefMapping.TryGetValue(pennDbref, out var dbref)
			? await _mediator.Send(new GetObjectNodeQuery(dbref), cancellationToken)
			: new None();

	/// <summary>
	/// The maildb's aliases, checked as <c>load_malias</c> checks them: an owner that is no imported player
	/// passes to the probate judge (God when that is no player either), and a member that is no imported
	/// player is dropped. Each change is a warning, so the summary says what did not come across as it was.
	/// </summary>
	private async Task<int> ImportMailAliasesAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var imported = 0;
		foreach (var alias in pennDatabase.Mail.Aliases)
		{
			var owner = await MappedAsync(alias.Owner, context, cancellationToken) is AnySharpObject and SharpPlayer ownerPlayer
				? ownerPlayer.Object.DBRef.Number
				: await ProbateJudgeAsync(cancellationToken);
			if (!context.DbrefMapping.TryGetValue(alias.Owner, out var mappedOwner) || mappedOwner.Number != owner)
			{
				context.Warn(ImportWarningKind.Mail, $"Mail alias +{alias.Name}: owner #{alias.Owner} is not an imported player; given to #{owner}");
			}

			var members = new List<int>();
			var dropped = new List<int>();
			foreach (var member in alias.Members)
			{
				if (await MappedAsync(member, context, cancellationToken) is AnySharpObject and SharpPlayer player)
				{
					members.Add(player.Object.DBRef.Number);
				}
				else
				{
					dropped.Add(member);
				}
			}

			if (dropped.Count > 0)
			{
				context.Warn(ImportWarningKind.Mail,
					$"Mail alias +{alias.Name}: dropped member(s) that are not imported players ({string.Join(" ", dropped.Select(d => $"#{d}"))})");
			}

			var created = await _mediator.Send(new CreateMailAliasCommand(new SharpMailAlias(alias.Name, alias.Description,
				owner, [.. members], (MailAliasPrivileges)alias.UsePrivileges, (MailAliasPrivileges)alias.SeePrivileges)),
				cancellationToken);

			switch (created)
			{
				case SharpMailAlias:
					imported++;
					break;
				case Error<string> error:
					context.Warn(ImportWarningKind.Mail, $"Mail alias +{alias.Name} not imported: {error.Value}");
					break;
			}
		}

		return imported;
	}

	/// <summary>
	/// The maildb's messages, checked as <c>load_mail</c> and its <c>@mail/debug fix</c> check them: a message
	/// to anything but an imported player is dropped, and one from a sender that was not imported is kept
	/// as from #0. Each recipient's messages are written in file order, which is the order PennMUSH lists
	/// them in. Folder 0 is <c>INBOX</c>; another folder takes the name the recipient's <c>MAILFOLDERS</c>
	/// gave it, or its number when it has none.
	/// </summary>
	/// <remarks>
	/// PennMUSH writes the time sent in the game's local time and reads it back in the local time of the
	/// machine loading it; this does the same. A sender whose creation time differs from the one the
	/// message recorded was destroyed and its dbref reused: PennMUSH shows such a message as from
	/// <c>!Purged!</c>, SharpMUSH has no record of the original, so the message keeps the dbref and is reported.
	/// </remarks>
	private async Task<int> ImportMailMessagesAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var imported = 0;
		var noRecipient = new SortedDictionary<int, int>();
		var noSender = new SortedDictionary<int, int>();
		var reusedSender = new SortedDictionary<int, int>();
		var badTime = 0;
		var folderNames = new Dictionary<int, Dictionary<int, string>>();
		var mailboxes = new Dictionary<int, (SharpPlayer Recipient, SortedSet<int> Folders)>();
		var pennObjects = new Dictionary<int, PennMUSHObject>();
		foreach (var pennObject in pennDatabase.Objects)
		{
			pennObjects.TryAdd(pennObject.DBRef, pennObject);
		}

		foreach (var message in pennDatabase.Mail.Messages)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (await MappedAsync(message.To, context, cancellationToken) is not (AnySharpObject and SharpPlayer recipient))
			{
				noRecipient[message.To] = noRecipient.GetValueOrDefault(message.To) + 1;
				continue;
			}

			var sender = await MappedAsync(message.From, context, cancellationToken);
			if (sender is not AnySharpObject)
			{
				noSender[message.From] = noSender.GetValueOrDefault(message.From) + 1;
				sender = await MappedAsync(0, context, cancellationToken);
				if (sender is not AnySharpObject)
				{
					sender = await _mediator.Send(new GetObjectNodeQuery(new DBRef(pennDatabase.GodPlayer)), cancellationToken);
				}
			}
			else if (message.FromCreationTime != 0
							 && pennObjects.GetValueOrDefault(message.From) is { } source
							 && source.CreationTime != message.FromCreationTime)
			{
				reusedSender[message.From] = reusedSender.GetValueOrDefault(message.From) + 1;
			}

			if (sender is not AnySharpObject from)
			{
				context.Errors.Add($"Mail message to #{message.To} from #{message.From} not imported: neither #0 nor God was imported to send it");
				continue;
			}

			if (!TryParsePennTime(message.Time, out var sent))
			{
				badTime++;
				sent = DateTimeOffset.UtcNow;
			}

			if (!folderNames.TryGetValue(message.To, out var names))
			{
				folderNames[message.To] = names = MailFolderNames(pennObjects.GetValueOrDefault(message.To));
			}

			if (!mailboxes.TryGetValue(message.To, out var mailbox))
			{
				mailboxes[message.To] = mailbox = (recipient, []);
			}

			mailbox.Folders.Add(message.Folder);

			// No limit: load_mail keeps every message whatever the recipient's mail_limit.
			await _mediator.Send(new SendMailCommand(from.Object(), recipient, new SharpMail
			{
				DateSent = sent,
				Fresh = !message.IsRead,
				Read = message.IsRead,
				Tagged = message.IsTagged,
				Urgent = message.IsUrgent,
				Forwarded = message.IsForwarded,
				Cleared = message.IsCleared,
				Folder = message.Folder == 0 ? "INBOX" : names.GetValueOrDefault(message.Folder, $"{message.Folder}"),
				Content = MarkupString.Ansi.AnsiEscapeParser.Parse(message.Body),
				Subject = MarkupString.Ansi.AnsiEscapeParser.Parse(message.Subject),
				Anonymous = message.IsAnonymous,
				From = new AsyncLazy<AnyOptionalSharpObject>(_ => Task.FromResult(from.WithNoneOption()))
			}), cancellationToken);
			imported++;
		}

		foreach (var (pennRecipient, (recipient, folders)) in mailboxes)
		{
			await RecordMailFolderNumbersAsync(recipient, folders, folderNames[pennRecipient], cancellationToken);
		}

		if (noRecipient.Count > 0)
		{
			context.Warn(ImportWarningKind.Mail, $"{noRecipient.Values.Sum()} mail message(s) not imported: the recipient is not an imported player " +
				$"({Tally(noRecipient)})");
		}

		if (noSender.Count > 0)
		{
			context.Warn(ImportWarningKind.Mail, $"{noSender.Values.Sum()} mail message(s) from a sender that was not imported are from #0, " +
				$"as @mail/debug fix leaves them ({Tally(noSender)})");
		}

		if (reusedSender.Count > 0)
		{
			context.Warn(ImportWarningKind.Mail, $"{reusedSender.Values.Sum()} mail message(s) name a sender whose creation time differs from " +
				$"the one the message recorded, so {context.SourceName} showed them as from !Purged!; they are imported as from that dbref " +
				$"({Tally(reusedSender)})");
		}

		if (badTime > 0)
		{
			context.Warn(ImportWarningKind.Mail, $"{badTime} mail message(s) had a time sent that could not be read and are dated at the import, " +
				"as load_mail dates them");
		}

		return imported;

		static string Tally(SortedDictionary<int, int> counts)
			=> string.Join(" ", counts.Select(c => $"#{c.Key}: {c.Value}"));
	}

	/// <summary>
	/// A player's <c>MAILFOLDERS</c> attribute, <c>N:NAME:N</c> entries as <c>add_folder_name</c> writes
	/// them, as folder number to name.
	/// </summary>
	/// <summary>
	/// Keeps each imported folder's PennMUSH number (<see cref="ExpandedMailData.FolderNumbers"/>), so
	/// <c>maillist()</c> and <c>&lt;folder&gt;:&lt;message&gt;</c> name the same folders they did in PennMUSH: every
	/// folder that holds mail, and every folder <c>MAILFOLDERS</c> names.
	/// </summary>
	private async ValueTask RecordMailFolderNumbersAsync(SharpPlayer recipient, IEnumerable<int> folders,
		Dictionary<int, string> names, CancellationToken cancellationToken)
	{
		// Messages are stored under their folder's name, so two folders PennMUSH gave one name share a folder here,
		// under the lower number.
		var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var number in folders.Concat(names.Keys).Where(number => number is > 0 and <= ExpandedMailData.MaxFolder)
			.Distinct().Order())
		{
			numbers.TryAdd(names.GetValueOrDefault(number, $"{number}"), number);
		}

		if (numbers.Count == 0)
		{
			return;
		}

		await _mediator.Send(new SetExpandedDataCommand(recipient.Object, nameof(ExpandedMailData),
			JsonSerializer.Serialize(new ExpandedMailData(Folders: [.. numbers.Keys],
				FolderNumbers: new Dictionary<string, int>(numbers, StringComparer.Ordinal)))),
			cancellationToken);
	}

	private static Dictionary<int, string> MailFolderNames(PennMUSHObject? player)
	{
		var names = new Dictionary<int, string>();
		var value = player?.Attributes.FirstOrDefault(a => a.Name.Equals("MAILFOLDERS", StringComparison.OrdinalIgnoreCase))?.Value;
		foreach (var parts in (value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split(':')))
		{
			if (parts.Length == 3 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
					&& parts[1].Length > 0)
			{
				names[number] = parts[1];
			}
		}

		return names;
	}

	/// <summary>
	/// A time as <c>show_time</c> writes it (<c>asctime</c>'s <c>Thu Sep  4 12:01:45 2026</c>), read in the
	/// local time zone as <c>do_convtime</c> and <c>mktime</c> read it.
	/// </summary>
	internal static bool TryParsePennTime(string text, out DateTimeOffset time)
	{
		var collapsed = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
		if (DateTime.TryParseExact(collapsed, ["ddd MMM d HH:mm:ss yyyy", "MMM d HH:mm:ss yyyy"],
					CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
		{
			time = new DateTimeOffset(parsed);
			return true;
		}

		time = default;
		return false;
	}

	/// <summary>Says what of the maildb could not be read, so the summary does not read as a full mail import.</summary>
	private static void ReportUnreadMail(PennMUSHMailDatabase mail, PennMUSHConversionContext context)
	{
		if (mail.ReadError is not null)
		{
			context.WarnNeedsAction(ImportWarningKind.Mail, $"The maildb could not be read, so no mail aliases or messages were imported: {mail.ReadError}");
			return;
		}

		if (mail.MessageCount is null)
		{
			context.WarnNeedsAction(ImportWarningKind.Mail, "The maildb's message count could not be read; its messages were not imported");
		}
		else if (mail.MessageReadError is not null)
		{
			context.WarnNeedsAction(ImportWarningKind.Mail, $"The maildb holds {mail.MessageCount} mail message(s) but only {mail.Messages.Count} could be read: " +
				mail.MessageReadError);
		}
	}

	/// <summary>
	/// The <c>CHANNEL_*</c> bits (<c>hdrs/extchat.h</c>) and the privilege each is in SharpMUSH, named as
	/// <c>ChannelHelper</c>'s table names them, since the permission checks compare those names.
	/// </summary>
	private static readonly (int Bit, string Name)[] ChannelPrivilegeBits =
	[
		(0x1, "Player"),
		(0x2, "Object"),
		(0x4, "Disabled"),
		(0x8, "Quiet"),
		(0x10, "Admin"),
		(0x20, "Wizard"),
		(0x40, "Hide_Ok"),
		(0x80, "Open"),
		(0x100, "NoTitles"),
		(0x200, "NoNames"),
		(0x400, "NoCemit"),
		(0x800, "Interact")
	];

	/// <summary>The <c>CU_*</c> bits (<c>hdrs/extchat.h</c>).</summary>
	private const int ChannelUserQuiet = 0x1, ChannelUserHide = 0x2, ChannelUserCombine = 0x8;

	/// <summary>What <c>unparse_boolexp</c> writes for a channel lock that is not set.</summary>
	private const string UnlockedKey = "*UNLOCKED*";

	/// <summary>
	/// The chatdb's channels, read as <c>load_labeled_channel</c> reads them: the creator becomes the
	/// owner (the probate judge when it is no imported player), the <c>CHANNEL_*</c> bits become
	/// privileges, the five locks keep their keys, and the members keep their dbrefs, flags and titles.
	/// <c>load_labeled_chanusers</c> drops a member that is not a player on a player channel or a thing
	/// on an object channel, and clears <c>CU_GAG</c> on any load that is not a reboot; so does this.
	/// Everything that did not come across as PennMUSH had it is a warning.
	/// </summary>
	private async Task<(int Channels, int Members)> ImportChannelsAsync(PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		var chat = pennDatabase.Chat;
		if (chat.ReadError is not null)
		{
			context.WarnNeedsAction(ImportWarningKind.Channels, $"The chatdb could not be read, so no channels were imported: {chat.ReadError}");
			return (0, 0);
		}

		if (chat.Channels.Count > 0 && chat.SavedTime is { } chatSaved
			&& pennDatabase.Configuration.TryGetValue("savedtime", out var dumpSaved) && chatSaved != dumpSaved)
		{
			// load_chatdb's own warning: the two files are not one save of the game.
			context.Warn(ImportWarningKind.Channels, $"The chatdb was saved at {chatSaved} and the database at {dumpSaved}; " +
				"channel members may name objects as they were at a different time");
		}

		var channels = 0;
		var members = 0;
		var costs = new List<string>();
		foreach (var pennChannel in chat.Channels)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var label = $"Channel {pennChannel.Name}";

			SharpPlayer owner;
			if (await MappedAsync(pennChannel.Creator, context, cancellationToken) is AnySharpObject and SharpPlayer creator)
			{
				owner = creator;
			}
			else if (await _mediator.Send(new GetObjectNodeQuery(new DBRef(await ProbateJudgeAsync(cancellationToken))),
					cancellationToken) is AnySharpObject and SharpPlayer judge)
			{
				owner = judge;
				context.Warn(ImportWarningKind.Channels,
					$"{label}: owner #{pennChannel.Creator} is not an imported player; given to #{judge.Object.DBRef.Number}");
			}
			else
			{
				context.Warn(ImportWarningKind.Channels, $"{label} not imported: owner #{pennChannel.Creator} is not an imported player, " +
					"and neither the probate judge nor God is one to give it to");
				continue;
			}

			var privileges = ChannelPrivilegeBits.Where(p => (pennChannel.Flags & p.Bit) != 0).Select(p => p.Name).ToArray();
			var unknownBits = pennChannel.Flags & ~ChannelPrivilegeBits.Sum(p => p.Bit);
			if (unknownBits != 0)
			{
				context.Warn(ImportWarningKind.Channels, $"{label}: unknown channel flag bits 0x{unknownBits:x} were dropped");
			}

			var name = MarkupString.Ansi.AnsiEscapeParser.Parse(pennChannel.Name);
			var creation = await _mediator.Send(new CreateChannelCommand(name, privileges, owner), cancellationToken);
			if (!creation.IsSuccess)
			{
				context.Warn(ImportWarningKind.Channels, creation.Value is Error<string> error
					? $"{label} not imported: {error.Value}"
					: $"{label} not imported: a channel of that name already exists");
				continue;
			}

			var channel = await _mediator.Send(new GetChannelQuery(name.ToPlainText()), cancellationToken);
			if (channel is null)
			{
				context.Warn(ImportWarningKind.Channels, $"{label} not imported: it could not be read back after it was created");
				continue;
			}

			channels++;
			if (pennChannel.Cost != 0)
			{
				costs.Add($"{pennChannel.Name} ({pennChannel.Cost})");
			}

			foreach (var lockName in pennChannel.Locks.Keys.Except(["join", "speak", "modify", "see", "hide"]))
			{
				context.Warn(ImportWarningKind.Channels, $"{label}: unknown lock '{lockName}' was dropped");
			}

			await _mediator.Send(new UpdateChannelCommand(channel,
				Name: null,
				Description: MarkupString.Ansi.AnsiEscapeParser.Parse(pennChannel.Description),
				Privs: null,
				JoinLock: ChannelLock(pennChannel, "join", label, context),
				SpeakLock: ChannelLock(pennChannel, "speak", label, context),
				SeeLock: ChannelLock(pennChannel, "see", label, context),
				HideLock: ChannelLock(pennChannel, "hide", label, context),
				ModLock: ChannelLock(pennChannel, "modify", label, context),
				Mogrifier: await ChannelMogrifierAsync(pennChannel, label, context, cancellationToken),
				Buffer: pennChannel.Buffer), cancellationToken);

			members += await ImportChannelMembersAsync(pennChannel, channel, owner, label, context, cancellationToken);
		}

		if (costs.Count > 0)
		{
			// SharpMUSH neither charges for a channel nor refunds one on @channel/delete, so the price paid has nowhere to go.
			context.Warn(ImportWarningKind.Channels, $"Channel creation costs were not kept, as SharpMUSH does not refund them: {string.Join(", ", costs)}");
		}

		_logger.LogInformation("Imported {Channels} channel(s) with {Members} member(s)", channels, members);
		return (channels, members);
	}

	/// <summary>
	/// A channel lock's key, with each object it names by dbref under the number that object was imported
	/// as. Most keep their number; a source #0-#2 of the wrong type is imported elsewhere.
	/// </summary>
	private static string ChannelLock(PennMUSHChannel channel, string lockName, string label,
		PennMUSHConversionContext context)
	{
		if (!channel.Locks.TryGetValue(lockName, out var key) || key == UnlockedKey)
		{
			return string.Empty;
		}

		return RemappedLockKey(key, $"{label}: {lockName} lock", context);
	}

	/// <summary>
	/// A lock key with each object it names by dbref under the number that object was imported as,
	/// with a warning naming what moved when any did.
	/// </summary>
	private static string RemappedLockKey(string key, string label, PennMUSHConversionContext context)
	{
		var moved = new List<string>();
		var remapped = LockKeyReferences.Rewrite(key, source =>
		{
			if (!context.DbrefMapping.TryGetValue(source, out var imported) || imported.Number == source)
			{
				return null;
			}

			moved.Add($"#{source} as #{imported.Number}");
			return $"#{imported.Number}";
		});

		if (moved.Count > 0)
		{
			context.Warn(ImportWarningKind.Channels, $"{label} names objects imported under new numbers ({string.Join(", ", moved)}); " +
				$"'{key}' became '{remapped}'");
		}

		return remapped;
	}

	/// <summary>The mogrifier as <c>@channel/mogrifier</c> stores it, or none when it was not imported.</summary>
	private async Task<string> ChannelMogrifierAsync(PennMUSHChannel channel, string label,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (channel.Mogrifier < 0)
		{
			return string.Empty;
		}

		if (await MappedAsync(channel.Mogrifier, context, cancellationToken) is AnySharpObject mogrifier)
		{
			return mogrifier.Object().DBRef.ToString();
		}

		context.Warn(ImportWarningKind.Channels, $"{label}: mogrifier #{channel.Mogrifier} is not an imported object and was dropped");
		return string.Empty;
	}

	private async Task<int> ImportChannelMembersAsync(PennMUSHChannel pennChannel, SharpChannel channel,
		SharpPlayer owner, string label, PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		var players = (pennChannel.Flags & 0x1) != 0;
		var things = (pennChannel.Flags & 0x2) != 0;
		var joined = new HashSet<int>();
		var dropped = new List<int>();
		foreach (var user in pennChannel.Users)
		{
			var mapped = await MappedAsync(user.DBRef, context, cancellationToken);
			var member = mapped switch
			{
				AnySharpObject { IsPlayer: true } player when players => player,
				AnySharpObject { IsThing: true } thing when things => thing,
				_ => null
			};

			if (member is null)
			{
				dropped.Add(user.DBRef);
				continue;
			}

			if (!joined.Add(member.Object().DBRef.Number))
			{
				continue;
			}

			// CreateChannelCommand has already made the owner a member.
			if (member.Object().DBRef.Number != owner.Object.DBRef.Number)
			{
				await _mediator.Send(new AddUserToChannelCommand(channel, member), cancellationToken);
			}

			await _mediator.Send(new UpdateChannelUserStatusCommand(channel, member, new SharpChannelStatus(
				Combine: (user.Flags & ChannelUserCombine) != 0,
				// Cleared as load_labeled_chanusers clears it on any load that is not a reboot.
				Gagged: false,
				Hide: (user.Flags & ChannelUserHide) != 0,
				Mute: (user.Flags & ChannelUserQuiet) != 0,
				Title: MarkupString.Ansi.AnsiEscapeParser.Parse(user.Title))), cancellationToken);
		}

		if (!joined.Contains(owner.Object.DBRef.Number))
		{
			await _mediator.Send(new RemoveUserFromChannelCommand(channel, owner), cancellationToken);
		}

		if (dropped.Count > 0)
		{
			context.Warn(ImportWarningKind.Channels, $"{label}: dropped member(s) that are not an imported " +
				$"{(things ? players ? "player or thing" : "thing" : "player")} ({string.Join(" ", dropped.Select(d => $"#{d}"))})");
		}

		return joined.Count;
	}

	/// <summary><c>options.probate_judge</c> when it is a player, otherwise God.</summary>
	private async Task<int> ProbateJudgeAsync(CancellationToken cancellationToken)
	{
		var configured = (int)_options.CurrentValue.Command.ProbateJudge;
		return await _mediator.Send(new GetObjectNodeQuery(new DBRef(configured)), cancellationToken) is AnySharpObject and SharpPlayer
			? configured
			: 1;
	}

	/// <summary>The source owner, resolved through the conversion's mapping. A player owns itself.</summary>
	private async Task SetOwnerAsync(PennMUSHObject pennObj, AnySharpObject target, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		if (pennObj.Owner < 0)
		{
			return;
		}

		if (await MappedAsync(pennObj.Owner, context, cancellationToken) is not (AnySharpObject and SharpPlayer owner))
		{
			context.Warn(ImportWarningKind.Players, $"Owner #{pennObj.Owner} of #{pennObj.DBRef} is not an imported player; God keeps it");
			return;
		}

		await _mediator.Send(new SetObjectOwnerCommand(target, owner), cancellationToken);
	}

	/// <summary>
	/// PennMUSH keeps a thing's or player's home, and a room's drop-to, in the link field the parser
	/// hands over as <see cref="PennMUSHObject.Link"/>. An exit's link is its destination, set above.
	/// </summary>
	private async Task SetHomeOrDropToAsync(PennMUSHObject pennObj, AnySharpObject target,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		if (pennObj.Type == PennMUSHObjectType.Exit || pennObj.Link < 0)
		{
			return;
		}

		if (ContainerOf(await MappedAsync(pennObj.Link, context, cancellationToken)) is not AnySharpContainer container)
		{
			context.Warn(ImportWarningKind.Objects,
				$"{(target.IsRoom ? "Drop-to" : "Home")} #{pennObj.Link} of #{pennObj.DBRef} is not an imported room, thing or player");
			return;
		}

		if (target is SharpRoom targetRoom)
		{
			await _mediator.Send(new LinkRoomCommand(targetRoom, container.WithNoneOption()), cancellationToken);
		}
		else if (target.AsOptionalContent is AnySharpContent content)
		{
			await _mediator.Send(new SetObjectHomeCommand(content, container), cancellationToken);
		}
	}

	/// <summary>
	/// A TinyMUX or RhostMUSH game's command hooks. Those servers keep each hook's code on the <c>hook_obj</c> object, in
	/// an attribute named for the hook (<c>B_LOOK</c> for a before hook on <c>look</c>), and turn hooks on with
	/// <c>hook_cmd</c> lines in their configuration file or with <c>@hook/&lt;type&gt; &lt;command&gt;</c>, which in
	/// SharpMUSH, as in PennMUSH, clears a hook. So every such <c>@hook</c> in the game's softcode is written out
	/// with the object and attribute (<see cref="HookCommandRewriter"/>), and the <c>hook_cmd</c> lines become
	/// <c>@hook</c> commands in God's <c>STARTUP</c>, which sets them again each time the server starts.
	/// </summary>
	private static void CarryHooks(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context)
	{
		if (pennDatabase.Dialect is not (DatabaseDialect.TinyMUX or DatabaseDialect.RhostMUSH))
		{
			return;
		}

		var hooks = pennDatabase.Hooks;
		var hookObject = Mapped(hooks.HookObject);
		var rewritten = RewriteHookCommands(pennDatabase, hookObject);
		if (rewritten > 0)
		{
			context.Warn(ImportWarningKind.Softcode,
				$"Command hooks: {rewritten} attribute(s) ran {pennDatabase.SourceName}'s @hook/<type> <command>, which SharpMUSH reads as " +
				"clearing a hook; the import wrote each one out with the hook object and attribute, as @hook/before look=#12,B_LOOK.");
		}

		if (!hooks.Any)
		{
			return;
		}

		var file = pennDatabase.Dialect == DatabaseDialect.RhostMUSH ? "netrhost.conf" : "netmux.conf";
		if (hooks.Commands.Count > 0)
		{
			if (hookObject is null)
			{
				context.WarnNeedsAction(ImportWarningKind.Configuration,
					$"Command hooks: {file} turns on hooks for {string.Join(", ", hooks.Commands.Select(c => c.Command))}, but its hook_obj " +
					(hooks.HookObject is { } missing ? $"#{missing} is not in the import" : "is not set") + ", so there is nothing for them to run.");
			}
			else
			{
				var lines = hooks.Commands
					.SelectMany(command => HookCommandRewriter.Lines(command.Command, command.Hooks, hookObject))
					.ToList();
				if (lines.Count > 0 && pennDatabase.Objects.Find(o => o.DBRef == 1) is { } god && Mapped(1) is { } godRef)
				{
					AppendStartup(god, string.Join(";", lines));
					context.Warn(ImportWarningKind.Configuration,
						$"Command hooks: {file} turned these on at startup; the import added them to {godRef}'s STARTUP, so they are set " +
						$"each time the server starts. Type them now to have them before then: {string.Join("; ", lines)}");
				}
				else if (lines.Count > 0)
				{
					context.WarnNeedsAction(ImportWarningKind.Configuration,
						$"Command hooks: {pennDatabase.SourceName} turned these on at startup from {file}. SharpMUSH keeps hooks only while it " +
						$"runs, so put these lines in a wizard's @startup: {string.Join("; ", lines)}");
				}
			}

			var dropped = hooks.Commands
				.SelectMany(command => command.Hooks.Where(hook => !HookCommandRewriter.IsHook(hook))
					.Select(hook => $"{command.Command} ({hook})"))
				.ToList();
			if (dropped.Count > 0)
			{
				context.Warn(ImportWarningKind.Configuration,
					$"Command hooks with no SharpMUSH form, not carried over: {string.Join(", ", dropped)}");
			}
		}

		if (hooks.GlobalErrorObject is { } errorSource)
		{
			context.WarnNeedsAction(ImportWarningKind.Configuration, Mapped(errorSource) is { } errorObject
				? $"global_error_obj: {pennDatabase.SourceName} showed what {errorObject}'s VA evaluates to in place of Huh?. To keep that, " +
					$"set &HUH_HANDLER {errorObject}=$*:@pemit %#=[u(me/VA,%0)] and put @hook/override huh_command={errorObject},HUH_HANDLER " +
					"in a wizard's @startup."
				: $"global_error_obj: #{errorSource} is not in the import, so unmatched commands answer Huh? as usual.");
		}

		string? Mapped(int? source)
			=> source is { } number && context.DbrefMapping.TryGetValue(number, out var mapped) ? $"#{mapped.Number}" : null;
	}

	/// <summary>Adds <paramref name="commands"/> to the end of <paramref name="obj"/>'s <c>STARTUP</c>, which it creates if need be.</summary>
	private static void AppendStartup(PennMUSHObject obj, string commands)
	{
		var index = obj.Attributes.FindIndex(a => a.Name.Equals("STARTUP", StringComparison.OrdinalIgnoreCase));
		if (index < 0)
		{
			obj.Attributes.Add(new PennMUSHAttribute { Name = "STARTUP", Value = commands });
			return;
		}

		var previous = obj.Attributes[index];
		obj.Attributes[index] = new PennMUSHAttribute
		{
			Name = previous.Name, Owner = previous.Owner, Flags = previous.Flags, DerefCount = previous.DerefCount,
			Value = previous.Value.Length == 0 ? commands : $"{previous.Value};{commands}"
		};
	}

	/// <summary>
	/// Writes out every TinyMUX-style <c>@hook</c> in the game's attributes (<see cref="HookCommandRewriter"/>), each
	/// change a line of the import's softcode rewrites.
	/// </summary>
	/// <returns>How many attributes changed.</returns>
	private static int RewriteHookCommands(PennMUSHDatabase pennDatabase, string? hookObject)
		=> RewriteAttributes(pennDatabase, value => HookCommandRewriter.Rewrite(value, hookObject));

	/// <summary>
	/// A TinyMUX or RhostMUSH game's <c>@femit</c>, <c>@fpose</c> and <c>@fsay</c>, which SharpMUSH does not have,
	/// written as <c>@force</c> (<see cref="ForcedSpeechRewriter"/>).
	/// </summary>
	private static void RewriteForcedSpeech(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context)
	{
		if (pennDatabase.Dialect is not (DatabaseDialect.TinyMUX or DatabaseDialect.RhostMUSH))
		{
			return;
		}

		var rewritten = RewriteAttributes(pennDatabase, ForcedSpeechRewriter.Rewrite);
		if (rewritten > 0)
		{
			context.Warn(ImportWarningKind.Softcode,
				$"Forced speech: {rewritten} attribute(s) ran {pennDatabase.SourceName}'s @femit, @fpose or @fsay, which the import " +
				"wrote as @force, as @force Lackey=@emit The lackey bows.");
		}
	}

	/// <summary>
	/// PennMUSH takes <c>/</c> in an attribute name (<c>POSE/BEFORE</c>), where SharpMUSH reads it as the end of an object
	/// (<see cref="HelperFunctions.AttributeNameCharacters"/>). Each such attribute becomes a tree (<c>POSE`BEFORE</c>) through
	/// <see cref="AttributeNameRewriter"/>, as do the <c>@attribute</c> entries, and the code and lock keys that name it whole are
	/// rewritten. TinyMUX and RhostMUSH reads have renamed theirs already, so for them this finds nothing.
	/// </summary>
	private static void RenameAttributes(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context)
	{
		var names = AttributeNameRewriter.For(pennDatabase.Objects.SelectMany(obj => obj.Attributes.Select(attribute => attribute.Name))
			.Concat(pennDatabase.AttributeDefinitions.Select(definition => definition.Name)));
		if (names.Renames.Count == 0)
		{
			return;
		}

		foreach (var obj in pennDatabase.Objects)
		{
			for (var i = 0; i < obj.Attributes.Count; i++)
			{
				var attribute = obj.Attributes[i];
				var name = names.Name(attribute.Name);
				var (value, changed) = names.Rewrite(attribute.Value);
				if (changed)
				{
					pennDatabase.SoftcodeRewrites.Add(new SoftcodeRewrite($"#{obj.DBRef}/{name}",
						"names an attribute whose / became `", attribute.Value, value));
				}

				if (changed || !ReferenceEquals(name, attribute.Name))
				{
					obj.Attributes[i] = new PennMUSHAttribute
					{
						Name = name, Owner = attribute.Owner, Flags = attribute.Flags, DerefCount = attribute.DerefCount, Value = value
					};
				}
			}

			foreach (var (lockName, key) in obj.Locks.ToList())
			{
				if (names.RewriteLock(key.Expression) is (var expression, true))
				{
					obj.Locks[lockName] = key with { Expression = expression };
				}
			}
		}

		pennDatabase.AttributeDefinitions = [.. pennDatabase.AttributeDefinitions.Select(definition => names.Renames.ContainsKey(definition.Name)
			? new PennMUSHAttributeDefinition
			{
				Name = names.Name(definition.Name), Flags = definition.Flags, Creator = definition.Creator, Data = definition.Data,
				WriteKey = definition.WriteKey, Aliases = definition.Aliases
			}
			: definition)];

		foreach (var (from, to) in names.Renames.OrderBy(rename => rename.Key, StringComparer.Ordinal))
		{
			context.Warn(ImportWarningKind.Attributes, AttributeNameRewriter.Note(from, to));
		}
	}

	/// <summary>Applies <paramref name="rewrite"/> to every attribute, each change a line of the import's softcode rewrites.</summary>
	/// <returns>How many attributes changed.</returns>
	private static int RewriteAttributes(PennMUSHDatabase pennDatabase, Func<string, SoftcodeRewriteResult> rewrite)
	{
		var changed = 0;
		foreach (var obj in pennDatabase.Objects)
		{
			for (var i = 0; i < obj.Attributes.Count; i++)
			{
				var attribute = obj.Attributes[i];
				var result = rewrite(attribute.Value);
				if (result.Notes.Count == 0)
				{
					continue;
				}

				pennDatabase.SoftcodeRewrites.Add(new SoftcodeRewrite($"#{obj.DBRef}/{attribute.Name}", string.Join("; ", result.Notes),
					attribute.Value, result.Text));
				if (!result.Changed)
				{
					continue;
				}

				changed++;
				obj.Attributes[i] = new PennMUSHAttribute
				{
					Name = attribute.Name, Owner = attribute.Owner, Flags = attribute.Flags, DerefCount = attribute.DerefCount, Value = result.Text
				};
			}
		}

		return changed;
	}

	/// <summary>
	/// An exit leading HOME or with a variable destination, and a room whose drop-to is HOME: the source keeps
	/// these as the pseudo-dbrefs <c>HOME</c> (-3) and <c>AMBIGUOUS</c> (-2) in the link field, and SharpMUSH
	/// keeps them in <see cref="LinkTypes.Attribute"/>, as <c>@link</c> writes it. Runs after the owner is set,
	/// so the attribute is the owner's.
	/// </summary>
	private async Task SetLinkTypeAsync(PennMUSHObject pennObj, AnySharpObject target,
		PennMUSHConversionContext context, CancellationToken cancellationToken)
	{
		var keyword = (pennObj.Type, pennObj.Link) switch
		{
			(PennMUSHObjectType.Exit or PennMUSHObjectType.Room, LinkTypes.HomeDbref) => LinkTypes.Home,
			(PennMUSHObjectType.Exit, LinkTypes.VariableDbref) => LinkTypes.Variable,
			_ => null
		};
		if (keyword is null)
		{
			return;
		}

		var owner = await target.Object().Owner.WithCancellation(cancellationToken);
		var write = new AttributeWrite([LinkTypes.Attribute], MString.Plain(keyword), owner, []);
		if (!await _mediator.Send(new SetAttributesCommand(target.Object().DBRef, [write]), cancellationToken))
		{
			context.Warn(ImportWarningKind.Objects,
				$"{(target.IsRoom ? "Drop-to" : "Destination")} {keyword.ToUpperInvariant()} of #{pennObj.DBRef} was not imported: the store refused it");
		}
	}

	/// <summary>
	/// Imported objects are created without this game's default flags, so the source's are the whole
	/// set. CONNECTED is session state that PennMUSH itself clears on every load (db_read in src/db.c).
	/// </summary>
	private async Task SetFlagsAsync(PennMUSHObject pennObj, AnySharpObject target, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		foreach (var name in pennObj.Flags.Where(name => !name.Equals("CONNECTED", StringComparison.OrdinalIgnoreCase)))
		{
			var flag = await _mediator.Send(new GetObjectFlagQuery(name), cancellationToken);
			if (flag is null)
			{
				context.NoteUnconverted(ImportWarningKind.Flags, $"Flag {name.ToUpperInvariant()}, which SharpMUSH does not have", pennObj.DBRef);
			}
			else if (!AllowedOn(flag.TypeRestrictions, target))
			{
				context.NoteUnconverted(ImportWarningKind.Flags, $"Flag {flag.Name}, which SharpMUSH does not allow on a {target.Object().Type}", pennObj.DBRef);
			}
			else
			{
				await _mediator.Send(new SetObjectFlagCommand(target, flag), cancellationToken);
			}
		}
	}

	/// <summary>Whether a flag or power with these type restrictions may sit on the target; none means any.</summary>
	private static bool AllowedOn(string[] typeRestrictions, AnySharpObject target)
		=> typeRestrictions.Length == 0 || typeRestrictions.Contains(target.Object().Type, StringComparer.OrdinalIgnoreCase);

	private async Task SetPowersAsync(PennMUSHObject pennObj, AnySharpObject target, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		foreach (var name in pennObj.Powers)
		{
			var power = await _mediator.Send(new GetPowerQuery(name), cancellationToken);
			if (power is null)
			{
				context.NoteUnconverted(ImportWarningKind.Powers, $"Power {name}, which SharpMUSH does not have", pennObj.DBRef);
			}
			else if (!AllowedOn(power.TypeRestrictions, target))
			{
				context.NoteUnconverted(ImportWarningKind.Powers, $"Power {power.Name}, which SharpMUSH does not allow on a {target.Object().Type}", pennObj.DBRef);
			}
			else
			{
				await _mediator.Send(new SetObjectPowerCommand(target, power), cancellationToken);
			}
		}
	}

	/// <summary>
	/// The source's reality levels as reality layers, and each object's masks as the layers it receives and
	/// transmits. RhostMUSH and TinyMUX let one object perceive another when the first one's receiving mask shares a bit with
	/// the other's transmitting mask, so each bit a level names is a layer. The first bit, where both put
	/// everything by default, is the <c>normal</c> layer every object here starts on, so what is created later
	/// shares it. A level of several bits is the layers of its bits. An object whose layers come to <c>normal</c>
	/// both ways, with no description of its own, keeps no settings of its own. Reality is turned on when any
	/// object keeps settings of its own.
	/// </summary>
	private async Task ImportRealityAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var levels = pennDatabase.Reality.Levels;
		var holders = pennDatabase.Objects.Count(o => o.Reality is not null);
		if (levels.Count == 0)
		{
			if (holders > 0)
			{
				context.WarnNeedsAction(ImportWarningKind.Objects, $"Reality levels on {holders} object(s) not imported: {context.SourceName}'s " +
					"configuration file names them, so import it with the database to keep them");
			}

			return;
		}

		if (_reality is null)
		{
			context.Warn(ImportWarningKind.Objects, "Reality levels not imported: they need the reality settings this import runs without");
			return;
		}

		var layers = RealityLayers(levels, context);
		var config = await _reality.ConfigurationAsync(cancellationToken);
		var added = layers.Values.Distinct().Where(layer => !config.Layers.Contains(layer)).ToArray();
		if (config.Layers.Length + added.Length > RealityLayerLimit)
		{
			context.WarnNeedsAction(ImportWarningKind.Objects, $"Reality levels not imported: they need {added.Length} more layer(s) than the {RealityLayerLimit} a world may have");
			return;
		}

		var written = 0;
		foreach (var pennObj in pennDatabase.Objects)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!context.DbrefMapping.TryGetValue(pennObj.DBRef, out var mapped)
					|| await _mediator.Send(new GetObjectNodeQuery(mapped), cancellationToken) is not AnySharpObject found
					|| found.Object().Id is not { } id)
			{
				continue;
			}

			var type = pennObj.Type.ToString().ToLowerInvariant();
			var receive = LayersOf(pennObj.Reality?.Receive ?? pennDatabase.Reality.Default(type, "rx"));
			var transmit = LayersOf(pennObj.Reality?.Transmit ?? pennDatabase.Reality.Default(type, "tx"));
			var descriptions = levels
				.Select(level => layers.TryGetValue(level.Value, out var layer) ? (Layer: layer, Attribute: level.DescriptionAttribute) : default)
				.Where(level => level.Layer is not null && level.Attribute != "DESC" && transmit.Contains(level.Layer)
					&& pennObj.Attributes.Any(attribute => attribute.Name.Equals(level.Attribute, StringComparison.OrdinalIgnoreCase)))
				.DistinctBy(level => level.Layer)
				.ToDictionary(level => level.Layer, level => level.Attribute, StringComparer.OrdinalIgnoreCase);

			if (receive is [NormalLayer] && transmit is [NormalLayer] && descriptions.Count == 0)
			{
				continue;
			}

			await _reality.SaveObjectAsync(id, new ObjectReality(1, found.Object().DBRef, receive, transmit, descriptions), cancellationToken);
			written++;
		}

		var inUse = written > 0;
		// Softcode names a level as the source did: Real for the normal layer, say.
		var aliases = new Dictionary<string, string>(config.Aliases ?? []);
		foreach (var level in levels)
		{
			var name = level.Name.ToLowerInvariant();
			if (layers.TryGetValue(level.Value, out var layer) && name != layer && RealityPolicy.ValidLayerName(name))
			{
				aliases.TryAdd(name, layer);
			}
		}

		// The attribute each level describes things with, for rxdesc(): the first level on a layer names it.
		var levelDescriptions = new Dictionary<string, string>(config.Descriptions ?? []);
		foreach (var level in levels.Where(level => level.DescriptionAttribute is { Length: > 0 } attribute
			&& !attribute.Equals("DESC", StringComparison.OrdinalIgnoreCase)))
		{
			if (layers.TryGetValue(level.Value, out var layer)) levelDescriptions.TryAdd(layer, level.DescriptionAttribute!);
		}

		await _reality.SaveConfigurationAsync(config with
		{
			Layers = [.. config.Layers, .. added],
			Enabled = config.Enabled || inUse,
			Aliases = aliases,
			Descriptions = levelDescriptions.Count > 0 ? levelDescriptions : null
		}, cancellationToken);
		context.Notes.Add($"Reality: {layers.Count} reality level bit(s) imported as layers ({string.Join(", ", layers.Values)}); " +
			$"{written} object(s) given layers of their own{(inUse ? ", and reality turned on" : "")}");

		string[] LayersOf(uint mask)
			=> [.. layers.Where(layer => (mask & layer.Key) != 0).Select(layer => layer.Value).Distinct()];
	}

	private const int RealityLayerLimit = 32;

	/// <summary>
	/// The tags that name each object, as the world's tags or their owners' own. A tag whose object or owner was not
	/// imported, or that the registry refuses (a name it does not take, one too many on an object), is reported.
	/// </summary>
	private async Task ImportTagsAsync(PennMUSHDatabase pennDatabase, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var tagged = pennDatabase.Objects.Where(o => o.Tags.Count > 0).ToList();
		if (tagged.Count == 0)
		{
			return;
		}

		if (_tags is null)
		{
			context.Warn(ImportWarningKind.Objects, $"Tags on {tagged.Count} object(s) not imported: they need the tag registry this import runs without");
			return;
		}

		var imported = 0;
		foreach (var pennObj in tagged)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (!context.DbrefMapping.TryGetValue(pennObj.DBRef, out var target))
			{
				context.Warn(ImportWarningKind.Objects, $"Tags {string.Join(", ", pennObj.Tags.Select(tag => tag.Name))} on #{pennObj.DBRef} not imported: the object was not");
				continue;
			}

			// Personal tags first: one is taken only while the object has few tags, which a dump's globals could
			// already fill.
			foreach (var tag in pennObj.Tags.OrderBy(tag => tag.Owner is null))
			{
				DBRef? owner = null;
				if (tag.Owner is { } sourceOwner)
				{
					if (!context.DbrefMapping.TryGetValue(sourceOwner, out var mappedOwner))
					{
						context.Warn(ImportWarningKind.Objects, $"Tag {tag.Name} on #{pennObj.DBRef} not imported: its owner #{sourceOwner} was not");
						continue;
					}

					owner = mappedOwner;
				}

				switch (await _tags.AddAsync(tag.Name, target, owner, cancellationToken))
				{
					case Error<string> refused:
						context.Warn(ImportWarningKind.Objects, $"Tag {tag.Name} on #{pennObj.DBRef} not imported: {refused.Value}");
						break;
					default:
						imported++;
						break;
				}
			}
		}

		context.Notes.Add($"Tags: {imported} tag(s) imported");
	}

	private const string NormalLayer = "normal";

	/// <summary>
	/// The layer for each bit a level names: the first bit is <c>normal</c>, and any other the name of the level on
	/// that bit alone, in lower case, with each character a layer name may not hold made a <c>_</c>. A bit only a
	/// level of several bits names takes that level's name. A name another bit already has gets the bit's number
	/// after a <c>-</c>, so two bits never become one layer. A level of several bits is noted as the layers of its
	/// bits.
	/// </summary>
	private static Dictionary<uint, string> RealityLayers(IReadOnlyList<RealityLevelDirective> levels,
		PennMUSHConversionContext context)
	{
		var layers = new Dictionary<uint, string> { [1] = NormalLayer };
		foreach (var level in levels.Where(level => BitOperations.IsPow2(level.Value)))
		{
			if (level.Value != 1 && !layers.TryAdd(level.Value, UniqueLayerName(level.Name, level.Value, layers)))
			{
				continue;
			}

			context.Notes.Add($"Reality level {level.Name}: imported as the layer {layers[level.Value]}");
		}

		foreach (var level in levels.Where(level => !BitOperations.IsPow2(level.Value)))
		{
			for (var bit = 1u; bit != 0; bit <<= 1)
			{
				if ((level.Value & bit) != 0 && !layers.ContainsKey(bit))
				{
					layers[bit] = UniqueLayerName(level.Name, bit, layers);
					context.Notes.Add($"Reality level {level.Name}: bit {BitOperations.Log2(bit)} has no level of its own, imported as the layer {layers[bit]}");
				}
			}

			var bits = layers.Where(layer => (level.Value & layer.Key) != 0).Select(layer => layer.Value).ToArray();
			context.Notes.Add($"Reality level {level.Name}: spans several bits, so an object on it is on the layers of those bits ({string.Join(", ", bits)})");
		}

		return layers;
	}

	/// <summary>A layer name for <paramref name="bit"/> from a level's name, unlike any layer already named.</summary>
	private static string UniqueLayerName(string levelName, uint bit, Dictionary<uint, string> layers)
	{
		var name = new string([.. levelName.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_')]);
		var suffix = $"-{BitOperations.Log2(bit)}";
		name = name.Length == 0 ? $"level{suffix}" : name[..Math.Min(name.Length, 32 - suffix.Length)];
		return layers.ContainsValue(name) ? name + suffix : name;
	}

	/// <summary>Gives the object the roles the source's staff levels became; the object's grants are then reread.</summary>
	private async Task AssignRolesAsync(PennMUSHObject pennObj, AnySharpObject target,
		CancellationToken cancellationToken)
	{
		if (pennObj.Roles.Count == 0 || _roleRegistry is null)
		{
			return;
		}

		foreach (var slug in pennObj.Roles)
		{
			await _roleRegistry.Value.AssignRoleToObjectAsync(target.Object().Key, slug);
		}

		await _mediator.Send(new InvalidateGrantsCommand(target.Object().Key), cancellationToken);
	}

	private async Task SetWarningsAsync(PennMUSHObject pennObj, AnySharpObject target, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		if (pennObj.Warnings.Count == 0)
		{
			return;
		}

		var unknown = new List<string>();
		var warnings = WarningTypeHelper.ParseWarnings(string.Join(' ', pennObj.Warnings), unknown);
		foreach (var name in unknown)
		{
			context.NoteUnconverted(ImportWarningKind.Objects, $"Warning {name}, which SharpMUSH does not have", pennObj.DBRef);
		}

		await _mediator.Send(new SetObjectWarningsCommand(target, warnings), cancellationToken);
	}

	/// <summary>
	/// Every object's attributes, as one <see cref="SetAttributesCommand"/> per object.
	/// </summary>
	/// <remarks>
	/// <para>This loads a database; it is not a player typing <c>@set</c>. PennMUSH's loader applies each
	/// attribute's stored flags and creator as they are, with no permission check, so a wizard-only attribute
	/// on a mortal's object stays wizard-only and belongs to whoever set it. Two things are kept from
	/// <c>@set</c>. Flag names are matched the same way. One name SharpMUSH does not know fails the
	/// attribute's whole flag list, as it does in <c>string_to_atrflagsets</c>, so the attribute keeps its
	/// value, takes none of its flags, and is reported.</para>
	/// <para>One command per object means one cache invalidation and one store write per object. Doing it
	/// per attribute, with a read before each write, cost the import most of its time.</para>
	/// </remarks>
	private async Task<int> CreateAttributesAsync(
		PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var dbrefMapping = context.DbrefMapping;
		var errors = context.Errors;

		_logger.LogInformation("Creating attributes");
		var count = 0;
		var flagTable = await _mediator.CreateStream(new GetAttributeFlagsQuery(), cancellationToken)
			.ToArrayAsync(cancellationToken);
		var creators = new Dictionary<int, SharpPlayer?>();
		// PennMUSH stores each attribute's whole flag set and loads it as stored (atr_new_add); TinyMUX and
		// RhostMUSH store only what was set on the attribute and add the attribute table's flags as they read it.
		var storedFlags = pennDatabase.Dialect == DatabaseDialect.PennMUSH;
		var objids = new StoredObjids(dbrefMapping);
		var relocated = dbrefMapping.Where(m => m.Key != m.Value.Number).ToDictionary(m => m.Key, _ => new AttributeMentions());
		var pipedOutput = new AttributeMentions();
		var piping = new AttributeMentions();
		var tinyMuxSubstitutions = new AttributeMentions();
		var listSeparators = new AttributeMentions();

		var done = 0;
		foreach (var pennObj in pennDatabase.Objects)
		{
			cancellationToken.ThrowIfCancellationRequested();
			context.Advance?.Invoke(++done);

			if (!dbrefMapping.TryGetValue(pennObj.DBRef, out var sharpDbRef))
			{
				continue;
			}

			if (relocated.Count > 0)
			{
				NoteRelocatedReferences(pennObj, sharpDbRef, relocated);
			}

			NotePipedOutput(pennObj, sharpDbRef, pipedOutput, piping, tinyMuxSubstitutions, listSeparators, pennDatabase.SharesPipingSubstitutions);

			if (pennObj.Attributes.Count == 0)
			{
				continue;
			}

			try
			{
				if (await _mediator.Send(new GetObjectNodeQuery(sharpDbRef), cancellationToken) is not AnySharpObject sharpObj)
				{
					context.Warn(ImportWarningKind.Attributes, $"Could not retrieve object #{sharpDbRef} for attribute creation");
					continue;
				}

				var objectOwner = await sharpObj.Object().Owner.WithCancellation(cancellationToken);
				var writes = new List<(PennMUSHAttribute Source, AttributeWrite Write)>(pennObj.Attributes.Count);

				var converted = pennObj.Attributes.Where(pennAttr => pennObj.Type != PennMUSHObjectType.Player
					|| !pennAttr.Name.Equals(RemainingQuota, StringComparison.OrdinalIgnoreCase));
				foreach (var pennAttr in converted)
				{
					try
					{
						var named = pennAttr.Flags.Select(flagTable.Named).ToArray();
						SharpAttributeFlag[] flags = [.. named.OfType<SharpAttributeFlag>()];
						if (flags.Length != named.Length)
						{
							context.Warn(ImportWarningKind.Attributes,
								$"Failed to set flags [{string.Join(", ", storedFlags ? pennAttr.Flags.Where((_, index) => named[index] is null) : pennAttr.Flags)}] on attribute " +
								$"{pennAttr.Name} of #{pennObj.DBRef}: {ErrorMessages.Returns.UnrecognizedAttributeFlag}"
								+ (storedFlags ? "; its other flags are kept" : ""));
							// PennMUSH's loader (string_to_privs) skips a name it does not know and keeps the rest.
							if (!storedFlags) flags = [];
						}

						var creator = await CreatorAsync(pennAttr, dbrefMapping, creators, cancellationToken) ?? objectOwner;
						// An exit's ALIAS also holds the aliases its name carried (ExitNameAndAliases).
						var value = pennObj.Type == PennMUSHObjectType.Exit && PlayerAliases.IsAliasAttribute(pennAttr.Name)
							? MString.Plain(string.Join(PlayerAliases.Delimiter, ExitNameAndAliases(pennObj).Aliases))
							: MarkupString.Ansi.AnsiEscapeParser.Parse(objids.Rewrite(pennAttr.Value, $"#{sharpDbRef.Number}/{pennAttr.Name}"));
						writes.Add((pennAttr, new AttributeWrite(pennAttr.Name.Split('`'), value, creator, flags) { StoredFlags = storedFlags }));
					}
					catch (Exception ex)
					{
						context.Warn(ImportWarningKind.Attributes, $"Failed to set attribute {pennAttr.Name} on #{pennObj.DBRef}: {ex.Message}");
						_logger.LogDebug(ex, "Attribute creation error");
					}
				}

				count += await WriteAttributesAsync(pennObj, sharpDbRef, writes, context, cancellationToken);
			}
			catch (Exception ex)
			{
				var error = $"Failed to create attributes for object #{pennObj.DBRef}: {ex.Message}";
				_logger.LogError(ex, "Attribute creation error for object #{DBRef}", pennObj.DBRef);
				errors.Add(error);
			}
		}

		foreach (var (source, mentions) in relocated.Where(r => r.Value.Count > 0))
		{
			var more = mentions.Count > mentions.Shown.Count ? $" and {mentions.Count - mentions.Shown.Count} more" : string.Empty;
			context.WarnNeedsAction(ImportWarningKind.Softcode, $"{mentions.Count} attribute(s) mention #{source}, which was imported as #{dbrefMapping[source].Number}; " +
				$"softcode is not rewritten, so check them by hand: {string.Join(", ", mentions.Shown)}{more}");
		}

		if (objids.Rewritten.Count > 0)
		{
			var more = objids.Rewritten.Count > objids.Rewritten.Shown.Count
				? $" and {objids.Rewritten.Count - objids.Rewritten.Shown.Count} more" : string.Empty;
			context.Warn(ImportWarningKind.Softcode, $"{objids.Rewritten.Count} attribute(s) held {pennDatabase.SourceName} objids (#<dbref>:<seconds>), " +
				"rewritten as SharpMUSH's #<dbref>:<milliseconds>; an objid kept outside the game, such as in a SQL table, is read in " +
				$"seconds where code gives it, but compare it as text only through objid(): {string.Join(", ", objids.Rewritten.Shown)}{more}");
		}

		if (pipedOutput.Count > 0)
		{
			var more = pipedOutput.Count > pipedOutput.Shown.Count ? $" and {pipedOutput.Count - pipedOutput.Shown.Count} more" : string.Empty;
			context.WarnNeedsAction(ImportWarningKind.Softcode, $"{pipedOutput.Count} attribute(s) use %>, which {pennDatabase.SourceName} evaluates to > and SharpMUSH to the last command's output; " +
				$"softcode is not rewritten, so write > where > was meant: {string.Join(", ", pipedOutput.Shown)}{more}");
		}

		if (piping.Count > 0)
		{
			var more = piping.Count > piping.Shown.Count ? $" and {piping.Count - piping.Shown.Count} more" : string.Empty;
			context.WarnNeedsAction(ImportWarningKind.Softcode, $"{piping.Count} attribute(s) use %| or ;|, which {pennDatabase.SourceName} reads as a plain | and SharpMUSH as command piping; " +
				$"softcode is not rewritten, so write | where | was meant: {string.Join(", ", piping.Shown)}{more}");
		}

		if (tinyMuxSubstitutions.Count > 0 && pennDatabase.Dialect == DatabaseDialect.PennMUSH)
		{
			var more = tinyMuxSubstitutions.Count > tinyMuxSubstitutions.Shown.Count
				? $" and {tinyMuxSubstitutions.Count - tinyMuxSubstitutions.Shown.Count} more" : string.Empty;
			context.WarnNeedsAction(ImportWarningKind.Softcode, $"{tinyMuxSubstitutions.Count} attribute(s) use %m or %=<, which {pennDatabase.SourceName} evaluates to m and =< and SharpMUSH " +
				"to the running command and an attribute or argument; softcode is not rewritten, so write m or =< where they were meant: " +
				$"{string.Join(", ", tinyMuxSubstitutions.Shown)}{more}");
		}

		if (listSeparators.Count > 0)
		{
			var more = listSeparators.Count > listSeparators.Shown.Count
				? $" and {listSeparators.Count - listSeparators.Shown.Count} more" : string.Empty;
			context.WarnNeedsAction(ImportWarningKind.Softcode, $"{listSeparators.Count} attribute(s) use %*<, which PennMUSH evaluates to *< and SharpMUSH to a marked " +
				"list separator; softcode is not rewritten, so write *< where it was meant: " +
				$"{string.Join(", ", listSeparators.Shown)}{more}");
		}

		_logger.LogInformation("Created {Count} attributes", count);
		return count;
	}

	/// <summary>
	/// Records each of the object's attributes whose text mentions a source dbref that was imported under
	/// a new number. Attribute text is softcode, which cannot be told apart from prose reliably enough to
	/// rewrite, so it is reported instead, under the number the attribute's object was imported as.
	/// </summary>
	private static void NoteRelocatedReferences(PennMUSHObject pennObj, DBRef imported,
		Dictionary<int, AttributeMentions> relocated)
	{
		foreach (var pennAttr in pennObj.Attributes)
		{
			var mentioned = new HashSet<int>();
			var unrewritten = SecondsObjid().Replace(pennAttr.Value, match
				=> long.TryParse(match.Groups["seconds"].ValueSpan, out var seconds) && HelperFunctions.IsPennObjidSeconds(seconds) ? "" : match.Value);
			var numbers = TextDbref().Matches(unrewritten)
				.Select(match => int.TryParse(match.Groups["number"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture,
					out var number) ? number : -1);
			foreach (var number in numbers.Where(number => relocated.ContainsKey(number) && mentioned.Add(number)))
			{
				relocated[number].Add($"#{imported.Number}/{pennAttr.Name}");
			}
		}
	}

	/// <summary>
	/// Records each of the object's attributes whose text uses <c>%&gt;</c>, and each that pipes with
	/// <c>%|</c> or <c>;|</c>. PennMUSH has none of these: it evaluates <c>%&gt;</c> to <c>&gt;</c> and
	/// <c>%|</c> to <c>|</c>, and runs <c>;|</c> (or <c>; |</c>) as a <c>;</c> before a command starting with <c>|</c>.
	/// Here they are the last command's output and command piping. It also records each that uses
	/// <c>%m</c> or <c>%=&lt;</c>, which PennMUSH evaluates to <c>m</c> and <c>=&lt;</c> and SharpMUSH, as
	/// TinyMUX does, to the running command and an attribute or argument; and each that uses <c>%*&lt;</c>,
	/// which PennMUSH, RhostMUSH and TinyMUX evaluate to <c>*&lt;</c> and SharpMUSH to a marked list separator. A
	/// source that reads the others as SharpMUSH does (<paramref name="sharesPiping"/>, TinyMUX) is checked only
	/// for <c>%&gt;</c> and <c>%*&lt;</c>.
	/// </summary>
	private static void NotePipedOutput(PennMUSHObject pennObj, DBRef imported, AttributeMentions pipedOutput,
		AttributeMentions piping, AttributeMentions tinyMuxSubstitutions, AttributeMentions listSeparators, bool sharesPiping)
	{
		foreach (var pennAttr in pennObj.Attributes)
		{
			if (HasPair(pennAttr.Value, static (first, second) => first == '%' && second == '>'))
			{
				pipedOutput.Add($"#{imported.Number}/{pennAttr.Name}");
			}

			if (HasSubstitution(pennAttr.Value, "*<"))
			{
				listSeparators.Add($"#{imported.Number}/{pennAttr.Name}");
			}

			if (sharesPiping)
			{
				continue;
			}

			if (HasPair(pennAttr.Value, static (first, second) => first == '%' && second == '|') || PipesCommand(pennAttr.Value))
			{
				piping.Add($"#{imported.Number}/{pennAttr.Name}");
			}

			if (HasPair(pennAttr.Value, static (first, second) => first == '%' && second is 'm' or 'M')
				|| HasSubstitution(pennAttr.Value, "=<"))
			{
				tinyMuxSubstitutions.Add($"#{imported.Number}/{pennAttr.Name}");
			}
		}
	}

	/// <summary>
	/// The source's objids in attribute text. PennMUSH writes one as <c>#&lt;dbref&gt;:&lt;creation seconds&gt;</c>, and
	/// SharpMUSH keeps creation times in milliseconds, so each whose stamp is in the seconds range
	/// (<see cref="HelperFunctions.IsPennObjidSeconds"/>) is written in milliseconds, under the number its object was
	/// imported as. A stamp outside that range, such as <c>#3:12</c>, is not an objid and is left alone.
	/// </summary>
	private sealed class StoredObjids(IReadOnlyDictionary<int, DBRef> mapping)
	{
		public AttributeMentions Rewritten { get; } = new();

		public string Rewrite(string text, string attribute)
		{
			if (!text.Contains(':') || !text.Contains('#')) return text;
			var changed = false;
			var rewritten = SecondsObjid().Replace(text, match =>
			{
				if (!int.TryParse(match.Groups["number"].ValueSpan, out var number)
						|| !long.TryParse(match.Groups["seconds"].ValueSpan, out var seconds)
						|| !HelperFunctions.IsPennObjidSeconds(seconds))
					return match.Value;
				changed = true;
				return $"#{(mapping.TryGetValue(number, out var imported) ? imported.Number : number)}:{seconds * 1000}";
			});
			if (changed) Rewritten.Add(attribute);
			return rewritten;
		}
	}

	/// <summary>
	/// Attributes a warning names: how many, and the first few by name.
	/// </summary>
	private sealed class AttributeMentions
	{
		private const int MaxShown = 20;

		public int Count { get; private set; }
		public List<string> Shown { get; } = [];

		public void Add(string attribute)
		{
			Count++;
			if (Shown.Count < MaxShown)
			{
				Shown.Add(attribute);
			}
		}
	}

	/// <summary>An objid in attribute text, <c>#N:&lt;stamp&gt;</c>, not part of a longer number.</summary>
	[GeneratedRegex(@"(?<![\d#])#(?<number>\d+):(?<seconds>\d+)(?!\d)")]
	private static partial Regex SecondsObjid();

	/// <summary>A <c>#N</c> in attribute text that is not part of a longer number.</summary>
	[GeneratedRegex(@"(?<![\d#])#(?<number>\d+)(?!\d)")]
	private static partial Regex TextDbref();

	/// <summary>
	/// Whether the text has two characters that evaluation reads together, such as the substitution
	/// <c>%&gt;</c>. A <c>\</c> escapes the character after it and a <c>%</c> takes the one after it, so
	/// each such pair is read as a unit.
	/// </summary>
	private static bool HasPair(string text, Func<char, char, bool> matches)
	{
		for (var i = 0; i < text.Length - 1; i++)
		{
			if (matches(text[i], text[i + 1])) return true;
			if (text[i] is '%' or '\\') i++;
		}

		return false;
	}

	/// <summary>
	/// Whether the text has an unescaped <c>%</c> followed by <paramref name="after"/>, read as
	/// <see cref="HasPair"/> reads its pairs.
	/// </summary>
	private static bool HasSubstitution(string text, string after)
	{
		for (var i = 0; i < text.Length - 1; i++)
		{
			if (text[i] == '%' && text.AsSpan(i + 1).StartsWith(after, StringComparison.Ordinal)) return true;
			if (text[i] is '%' or '\\') i++;
		}

		return false;
	}

	/// <summary>
	/// Whether the text has a <c>;</c> whose next command starts with <c>|</c>, spaces between allowed.
	/// Escapes are read as in <see cref="HasPair"/>.
	/// </summary>
	private static bool PipesCommand(string text)
	{
		for (var i = 0; i < text.Length - 1; i++)
		{
			switch (text[i])
			{
				case ';':
					var next = i + 1;
					while (next < text.Length && text[next] == ' ') next++;
					if (next < text.Length && text[next] == '|') return true;
					break;
				case '%' or '\\':
					i++;
					break;
			}
		}

		return false;
	}

	/// <summary>
	/// The player who set an attribute in the source (PennMUSH's <c>AL_CREATOR</c>), or null when it names
	/// no player that was imported. Remembered per source dbref, since a handful of players set nearly all
	/// of a game's attributes.
	/// </summary>
	private async ValueTask<SharpPlayer?> CreatorAsync(PennMUSHAttribute pennAttr, IReadOnlyDictionary<int, DBRef> dbrefMapping,
		Dictionary<int, SharpPlayer?> creators, CancellationToken cancellationToken)
	{
		if (pennAttr.Owner is not { } source)
		{
			return null;
		}

		if (!creators.TryGetValue(source, out var creator))
		{
			creator = dbrefMapping.TryGetValue(source, out var mapped)
				&& await _mediator.Send(new GetObjectNodeQuery(mapped), cancellationToken) is AnySharpObject and SharpPlayer node
					? node
					: null;
			creators[source] = creator;
		}

		return creator;
	}

	/// <summary>
	/// One object's attributes in one write. Should that fail, each is written alone, so the warnings
	/// name the attributes that did not arrive rather than the object's whole list.
	/// </summary>
	private async Task<int> WriteAttributesAsync(PennMUSHObject pennObj, DBRef target,
		List<(PennMUSHAttribute Source, AttributeWrite Write)> writes, PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		if (writes.Count == 0)
		{
			return 0;
		}

		try
		{
			if (await _mediator.Send(new SetAttributesCommand(target, [.. writes.Select(w => w.Write)]), cancellationToken))
			{
				return writes.Count;
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogDebug(ex, "Batched attribute write for #{DBRef} failed; writing its attributes singly", pennObj.DBRef);
		}

		var written = 0;
		foreach (var (source, write) in writes)
		{
			try
			{
				if (await _mediator.Send(new SetAttributesCommand(target, [write]), cancellationToken))
				{
					written++;
				}
				else
				{
					context.Warn(ImportWarningKind.Attributes, $"Failed to set attribute {source.Name} on #{pennObj.DBRef}: the store refused it");
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				context.Warn(ImportWarningKind.Attributes, $"Failed to set attribute {source.Name} on #{pennObj.DBRef}: {ex.Message}");
				_logger.LogDebug(ex, "Attribute creation error");
			}
		}

		return written;
	}

	private async Task<int> CreateLocksAsync(
		PennMUSHDatabase pennDatabase,
		PennMUSHConversionContext context,
		CancellationToken cancellationToken)
	{
		var dbrefMapping = context.DbrefMapping;
		var errors = context.Errors;

		_logger.LogInformation("Creating locks");
		var count = 0;

		var done = 0;
		foreach (var pennObj in pennDatabase.Objects)
		{
			cancellationToken.ThrowIfCancellationRequested();
			context.Advance?.Invoke(++done);

			if (!dbrefMapping.TryGetValue(pennObj.DBRef, out var sharpDbRef))
			{
				continue;
			}

			if (pennObj.Locks.Count == 0)
			{
				continue;
			}

			try
			{
				if (await _mediator.Send(new GetObjectNodeQuery(sharpDbRef), cancellationToken) is not AnySharpObject sharpObj)
				{
					context.Warn(ImportWarningKind.Locks, $"Could not retrieve object #{sharpDbRef} for lock creation");
					continue;
				}

				foreach (var (lockName, importedLock) in pennObj.Locks)
				{
					try
					{
						var creator = importedLock.Creator is { } creatorNumber && context.DbrefMapping.TryGetValue(creatorNumber, out var mappedCreator)
							? (DBRef?)mappedCreator : null;
						var key = RemappedLockKey(importedLock.Expression, $"#{pennObj.DBRef} {lockName} lock", context);
						await _mediator.Send(new ImportLockCommand(sharpObj.Object(), lockName,
							(importedLock with { Expression = key }).ToSharpLockData(creator)), cancellationToken);

						count++;
						_logger.LogTrace("Set lock {LockName} on object #{DBRef}", lockName, pennObj.DBRef);
					}
					catch (Exception ex)
					{
						context.Warn(ImportWarningKind.Locks, $"Failed to set lock {lockName} on #{pennObj.DBRef}: {ex.Message}");
						_logger.LogDebug(ex, "Lock creation error");
					}
				}
			}
			catch (Exception ex)
			{
				var error = $"Failed to create locks for object #{pennObj.DBRef}: {ex.Message}";
				_logger.LogError(ex, "Lock creation error for object #{DBRef}", pennObj.DBRef);
				errors.Add(error);
			}
		}

		_logger.LogInformation("Created {Count} locks", count);
		return count;
	}

	/// <summary>
	/// An exit's name and the aliases SharpMUSH matches it by. PennMUSH 1.8 keeps the aliases in the
	/// ALIAS attribute, which the parser lifts into <see cref="PennMUSHObject.Aliases"/>; a name written
	/// as <c>north;n</c>, as in <c>@open north;n</c>, carries its own.
	/// </summary>
	private static (string Name, string[] Aliases) ExitNameAndAliases(PennMUSHObject exit)
	{
		var parts = exit.Name.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var name = parts.Length > 0 ? parts[0] : exit.Name;
		return (name, [.. parts.Skip(1).Concat(exit.Aliases).Distinct(StringComparer.OrdinalIgnoreCase)]);
	}

	/// <summary>The object as a container, or none when it is None or an Exit (which can't be containers).</summary>
	private static AnyOptionalSharpContainer ContainerOf(AnyOptionalSharpObject obj) => obj switch
	{
		AnySharpObject and SharpPlayer player => player,
		AnySharpObject and SharpRoom room => room,
		AnySharpObject and SharpThing thing => thing,
		_ => new None()
	};

	/// <summary>The object as content, or none when it is a Room (which can't be content).</summary>
	private static AnyOptionalSharpContent ContentOf(AnySharpObject obj) => obj switch
	{
		SharpPlayer player => player,
		SharpExit exit => exit,
		SharpThing thing => thing,
		SharpRoom => new None()
	};

	/// <summary>
	/// The stored password an imported player gets: the source value exactly as the source stored it,
	/// or <see cref="PasswordService.LockedHash"/> when it has none. <see cref="PasswordService"/>
	/// verifies every shape PennMUSH accepts, so the value is never hashed again here.
	/// </summary>
	private static string ImportedPassword(string? password)
		=> string.IsNullOrEmpty(password) ? PasswordService.LockedHash : password;

	/// <summary>
	/// The salt to pass alongside <see cref="ImportedPassword"/>. The providers keep a password verbatim
	/// only when a salt accompanies it; without one they hash it as plaintext, which would make the
	/// stored hash string itself the password. Nothing reads the salt back.
	/// </summary>
	private const string StoredVerbatim = "";

}
