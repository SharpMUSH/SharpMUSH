using Microsoft.Extensions.DependencyInjection;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Definitions;
using SharpMUSH.Implementation.Services;
using SharpMUSH.Library;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ExpandedObjectData;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Time;
using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	// Generated regex for parsing duration strings
	// Matches: number + optional unit (y/year/years, w/week/weeks, d/day/days, h/hour/hours, m/minute/minutes, s/second/seconds)
	[GeneratedRegex(@"(?<number>[-+]?\d+(?:\.\d+)?)\s*(?<unit>y(?:ears?)?|w(?:eeks?)?|d(?:ays?)?|h(?:ours?)?|m(?:inutes?)?|s(?:econds?)?)?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
	private static partial Regex DurationPattern();

	// Generated regex for parsing etimefmt format codes
	// Matches: $ + optional width + optional flags (x,z,t) + code letter
	[GeneratedRegex(@"\$(?<width>\d*)(?<flags>[xzt]*)(?<code>[yYwWdDhHmMsS$])", RegexOptions.Compiled)]
	private static partial Regex ETimeFmtPattern();

	// Generated regex for parsing timefmt format codes
	// Matches: $ + format code letter
	[GeneratedRegex(@"\$(?<code>.)", RegexOptions.Compiled)]
	private static partial Regex TimeFmtPattern();

	/// <summary>
	/// Reads the trailing precision argument. Absent means <see cref="TimePrecision.Seconds"/>, so
	/// every PennMUSH call site keeps PennMUSH's unit without saying so.
	/// </summary>
	private static bool TryPrecision(IReadOnlyDictionary<string, CallState> args, string key,
		out TimePrecision precision)
		=> TimePrecisions.TryParse(
			args.TryGetValue(key, out var arg) ? arg.Message.ToPlainText() : null,
			out precision);

	/// <summary>
	/// PennMUSH's time-string format, shared by time(), ctime(), mtime(), convsecs(), starttime()
	/// and restarttime() so they cannot drift apart.
	/// </summary>
	private const string PennTimeFormat = "ddd MMM dd HH:mm:ss yyyy";

	[SharpFunction(Name = "ctime", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object", "utc"])]
	public async ValueTask<CallState> CreationTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var targetArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var utc = parser.CurrentState.ArgumentList.TryGet(1, out var utcArgument) && utcArgument.Message.Truthy(parser);

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, targetArg,
			LocateFlags.All,
			found => FormatInstant(found.Object().CreationTime, utc));
	}

	// PennMUSH renders a time string from both branches of ctime()/mtime(); <utc> chooses the zone.
	private static string FormatInstant(long milliseconds, bool utc)
	{
		var instant = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
		return (utc ? instant.UtcDateTime : instant.ToLocalTime().DateTime)
			.ToString(PennTimeFormat, CultureInfo.InvariantCulture);
	}

	[SharpFunction(Name = "isdaylight", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular,
		ParameterNames = ["seconds", "timezone"])]
	public ValueTask<CallState> IsDaylight(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var secs = args.TryGetValue("0", out var value) ? value.Message.ToPlainText() : null;
		var timezone = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, TimeZoneInfo.Utc.Id).ToPlainText();

		if (!TimeZones.TryFind(timezone, out var tz))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.NoSuchTimezone);
		}

		if (string.IsNullOrWhiteSpace(secs))
		{
			if (SideEffectFreeEvaluation.RefuseNonDeterministic()) return ValueTask.FromResult<CallState>(ErrorMessages.Returns.FunctionDisabled);
			return ValueTask.FromResult<CallState>(tz.IsDaylightSavingTime(DateTimeOffset.UtcNow));
		}

		if (!TimePrecisions.TryParseInstant(secs, out var instant))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.TimeInteger);
		}

		return ValueTask.FromResult<CallState>(tz.IsDaylightSavingTime(instant));
	}

	[SharpFunction(Name = "mtime", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object", "utc"])]
	public async ValueTask<CallState> ModifiedTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// Every write to the object or attribute moves this time, and memo() does not notice each of them.
		AttributeReadLog.Untracked();
		var targetArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var utc = parser.CurrentState.ArgumentList.TryGet(1, out var utcArgument) && utcArgument.Message.Truthy(parser);
		if (HelperFunctions.SplitObjectAndAttr(targetArg) is { } attribute)
		{
			return await AttributeModifiedTimeAsync(parser, attribute, modified => new CallState(FormatInstant(modified, utc)));
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, targetArg,
			LocateFlags.All,
			async found => await PermissionService.CanExamine(executor, found)
				? new CallState(FormatInstant(found.Object().ModifiedTime, utc))
				: PermissionRefusal.Examine(found).Return);
	}

	/// <remarks>
	/// TinyMUX's form is <c>secs([utc|local][, &lt;digits&gt;])</c>: a zone first, then how many decimal places.
	/// A first argument of <c>utc</c> or <c>local</c> is read that way; anything else is SharpMUSH's precision.
	/// </remarks>
	[SharpFunction(Name = "secs", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["precision"])]
	public ValueTask<CallState> Secs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var now = DateTimeOffset.UtcNow;
		var zone = args.TryGetValue("0", out var zoneArg) ? zoneArg.Message.ToPlainText().Trim() : string.Empty;
		var isZone = zone.Equals("utc", StringComparison.OrdinalIgnoreCase) || zone.Equals("local", StringComparison.OrdinalIgnoreCase);
		if (!isZone)
		{
			return ValueTask.FromResult<CallState>(args.Count > 1
				? ErrorMessages.Returns.ArgumentCount("SECS", 0, 1, args.Count)
				: TryPrecision(args, "0", out var precision)
					? TimePrecisions.Format(now.ToUnixTimeMilliseconds(), precision)
					: ErrorMessages.Returns.InvalidPrecision);
		}

		var milliseconds = now.ToUnixTimeMilliseconds()
			+ (zone.Equals("local", StringComparison.OrdinalIgnoreCase)
				? (long)TimeZoneInfo.Local.GetUtcOffset(now).TotalMilliseconds
				: 0L);
		return ValueTask.FromResult<CallState>(args.TryGetValue("1", out var digitsArg)
			? MuxSeconds(milliseconds, digitsArg.Message.ToPlainText())
			: TimePrecisions.Format(milliseconds, TimePrecision.Seconds));
	}

	/// <summary>Milliseconds as seconds with TinyMUX's count of decimal places, 0 to 7; places past the third are 0.</summary>
	private static CallState MuxSeconds(long milliseconds, string digitsText)
	{
		if (!int.TryParse(digitsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var digits)
			|| digits is < 0 or > 7)
		{
			return ErrorMessages.Returns.InvalidPrecision;
		}

		// Cut to the places asked for rather than round, so secs(utc,0) is the whole second secs(utc) gives.
		var scale = Math.Min(digits, 3) switch { 0 => 1000L, 1 => 100L, 2 => 10L, _ => 1L };
		var seconds = Math.Floor((decimal)milliseconds / scale) * scale / 1000m;
		return seconds.ToString("F" + digits, CultureInfo.InvariantCulture);
	}

	[SharpFunction(Name = "secscalc", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["timestring"])]
	public ValueTask<CallState> SecsCalc(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var timeStr = args["0"].Message.ToPlainText().Trim();
		if (timeStr.Equals("now", StringComparison.OrdinalIgnoreCase) && SideEffectFreeEvaluation.RefuseNonDeterministic())
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.FunctionDisabled));
		}

		if (!TryParseSecsCalcBase(timeStr, out var baseTime))
		{
			// If we can't parse it, try simple duration parsing for backward compatibility
			return ValueTask.FromResult(SecsCalcDuration(timeStr));
		}

		var result = CalcModifiers(args)
			.Aggregate(baseTime, (time, modifier) =>
				ApplyCalcModifier(time, modifier.ToLower(), trimStartOfUnit: true, ApplySecsCalcOffset));

		return ValueTask.FromResult<CallState>(result.ToUnixTimeSeconds().ToString());
	}

	private static bool TryParseSecsCalcBase(string timeStr, out DateTimeOffset baseTime)
	{
		if (timeStr.Equals("now", StringComparison.OrdinalIgnoreCase))
		{
			baseTime = DateTimeOffset.UtcNow;
			return true;
		}

		if (long.TryParse(timeStr, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var epoch))
		{
			baseTime = DateTimeOffset.FromUnixTimeSeconds(epoch);
			return true;
		}

		return DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture, out baseTime);
	}

	/// <summary>A secscalc() time string that is not a time, read as a duration in seconds.</summary>
	private static CallState SecsCalcDuration(string timeStr)
	{
		var matches = DurationPattern().Matches(timeStr);
		if (matches.Count == 0)
		{
			return ErrorMessages.Returns.BadArgumentFormat.Replace("{0}", "SECSCALC");
		}

		long totalSeconds = 0;
		foreach (Match match in matches)
		{
			if (!double.TryParse(match.Groups["number"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
			{
				return ErrorMessages.Returns.Integer;
			}

			totalSeconds += match.Groups["unit"].Value.ToLower() switch
			{
				['y', ..] => (long)(value * 365 * 24 * 3600),
				['w', ..] => (long)(value * 7 * 24 * 3600),
				['d', ..] => (long)(value * 24 * 3600),
				['h', ..] => (long)(value * 3600),
				['m', ..] => (long)(value * 60),
				['s', ..] => (long)value,
				"" => (long)value,
				_ => 0
			};
		}

		return totalSeconds.ToString();
	}

	/// <summary>Parses numeric modifiers like "5 days", "3 hours", etc.</summary>
	private static DateTimeOffset ApplySecsCalcOffset(DateTimeOffset time, string modifier)
		=> SplitOffset(modifier) is (var amount, var unit)
			? unit switch
			{
				"years" or "year" => time.AddYears((int)amount),
				"months" or "month" => time.AddMonths((int)amount),
				"days" or "day" => time.AddDays(amount),
				"hours" or "hour" => time.AddHours(amount),
				"minutes" or "minute" => time.AddMinutes(amount),
				"seconds" or "second" => time.AddSeconds(amount),
				_ => time
			}
			: time;

	/// <summary>The modifiers after a secscalc()/timecalc() time string, each trimmed.</summary>
	private static IEnumerable<string> CalcModifiers(ArgumentList args)
		=> Enumerable.Range(1, args.Count - 1)
			.Select(i => args[i.ToString()].Message.ToPlainText().Trim());

	/// <summary>
	/// One secscalc()/timecalc() modifier, already lower-cased: <c>unixepoch</c> (the time is already
	/// one), <c>localtime</c>, <c>utc</c>, <c>start of day|month|year</c> and <c>weekday N</c>. Anything
	/// else is an offset, which each function reads its own way through <paramref name="applyOffset"/>.
	/// </summary>
	private static DateTimeOffset ApplyCalcModifier(DateTimeOffset time, string modifier, bool trimStartOfUnit,
		Func<DateTimeOffset, string, DateTimeOffset> applyOffset)
		=> modifier switch
		{
			"unixepoch" => time,
			"localtime" => time.ToLocalTime(),
			"utc" => time.ToUniversalTime(),
			_ when modifier.StartsWith("start of ") =>
				StartOf(time, trimStartOfUnit ? modifier[9..].Trim() : modifier[9..]),
			_ when modifier.StartsWith("weekday ") => NextWeekday(time, modifier.AsSpan(8)),
			_ => applyOffset(time, modifier)
		};

	private static DateTimeOffset StartOf(DateTimeOffset time, string unit)
		=> unit switch
		{
			"day" => new DateTimeOffset(time.Year, time.Month, time.Day, 0, 0, 0, time.Offset),
			"month" => new DateTimeOffset(time.Year, time.Month, 1, 0, 0, 0, time.Offset),
			"year" => new DateTimeOffset(time.Year, 1, 1, 0, 0, 0, time.Offset),
			_ => time
		};

	private static DateTimeOffset NextWeekday(DateTimeOffset time, ReadOnlySpan<char> weekday)
		=> int.TryParse(weekday.Trim(), out var targetWeekday)
			? time.AddDays((targetWeekday - (int)time.DayOfWeek + 7) % 7)
			: time;

	/// <summary>An offset modifier's amount and unit ("5 days"), or null when it is not one.</summary>
	private static (double Amount, string Unit)? SplitOffset(string modifier)
		=> modifier.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var amountText, var unit]
			&& double.TryParse(amountText, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
				? (amount, unit)
				: null;

	[SharpFunction(Name = "starttime", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular, ParameterNames = [])]
	public async ValueTask<CallState> StartTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var data = await ObjectDataService.GetExpandedServerDataAsync<UptimeData>();
		return data!.StartTime.ToLocalTime().ToString(PennTimeFormat, CultureInfo.InvariantCulture);
	}

	[SharpFunction(Name = "stringsecs", MinArgs = 1, MaxArgs = 2,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["timestring", "precision"])]
	public ValueTask<CallState> StringSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TryPrecision(parser.CurrentState.ArgumentList, "1", out var precision))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.InvalidPrecision);
		}

		var timeStr = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();

		if (!TryParseDurationMilliseconds(timeStr, out var milliseconds, out var error))
		{
			return new ValueTask<CallState>(error!);
		}

		return ValueTask.FromResult<CallState>(TimePrecisions.Format(milliseconds, precision));
	}

	/// <summary>
	/// Parses a duration such as "1d 2h 3m 4s" into milliseconds, accumulating in decimal so a
	/// fractional component ("1.5s") survives to the millisecond rather than being truncated at
	/// each term.
	/// </summary>
	private static bool TryParseDurationMilliseconds(string timeStr, out long milliseconds, out string? error)
	{
		milliseconds = 0;
		error = null;

		var matches = DurationPattern().Matches(timeStr);
		if (matches.Count == 0)
		{
			error = ErrorMessages.Returns.InvalidTimestring;
			return false;
		}

		// The whole accumulation sits inside the guard, not just the final cast: each term is a
		// user-supplied decimal scaled by up to 31,536,000,000, so the multiplication and the running
		// sum can both overflow, and softcode can reach either.
		try
		{
			decimal total = 0;
			foreach (Match match in matches)
			{
				if (!decimal.TryParse(match.Groups["number"].Value,
							NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
							CultureInfo.InvariantCulture, out var value))
				{
					error = ErrorMessages.Returns.Integer;
					return false;
				}

				total += match.Groups["unit"].Value.ToLowerInvariant() switch
				{
					['y', ..] => value * 365 * 24 * 3600 * 1000,
					['w', ..] => value * 7 * 24 * 3600 * 1000,
					['d', ..] => value * 24 * 3600 * 1000,
					['h', ..] => value * 3600 * 1000,
					['m', ..] => value * 60 * 1000,
					['s', ..] => value * 1000,
					"" => value * 1000, // Empty unit defaults to seconds
					_ => 0 // Unknown unit returns 0 instead of throwing
				};
			}

			milliseconds = (long)decimal.Round(total, MidpointRounding.AwayFromZero);
			return true;
		}
		catch (OverflowException)
		{
			error = ErrorMessages.Returns.InvalidTimestring;
			return false;
		}
	}

	/// <remarks>A second argument, as TinyMUX takes it, is the number of decimal places on the seconds
	/// (<see cref="MuxDateString"/>), and a zone of <c>local</c> is the server's.</remarks>
	[SharpFunction(Name = "time", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["timezone", "precision"])]
	public async ValueTask<CallState> Time(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var arg0 = parser.CurrentState.ArgumentList.TryGet(0, out var arg0Value)
			? arg0Value.Message.ToPlainText()
			: null;
		var digits = MuxFractionDigits(parser.CurrentState.ArgumentList, "1");

		if (string.IsNullOrEmpty(arg0) || arg0.Equals("local", StringComparison.OrdinalIgnoreCase))
		{
			return MuxDateString(DateTimeOffset.Now.ToLocalTime(), digits ?? 0);
		}

		return await TimeZoneArgumentAsync(parser, executor, arg0) switch
		{
			TimeZoneInfo zone => MuxDateString(TimeZoneInfo.ConvertTime(DateTimeOffset.Now, zone), digits ?? 0),
			TimeSpan offset => MuxDateString(new DateTimeOffset(DateTime.UtcNow + offset, TimeSpan.Zero), digits ?? 0),
			Error<string> error => error.Value
		};
	}

	/// <summary>
	/// <c>timezone(&lt;object&gt;)</c>: the zone <c>time(&lt;object&gt;)</c> reads, as written in the <c>TZ</c> attribute
	/// it comes from: the object's own, else, for a player, its account's (<c>#acct:&lt;key&gt;/TZ</c>). Empty when
	/// neither has one the executor may read, which is when time() uses the server's zone.
	/// </summary>
	[SharpFunction(Name = "timezone", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object"])]
	public async ValueTask<CallState> TimeZone(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var argument = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim();
		if (await TimeZoneHolderAsync(parser, executor, argument) is not AnySharpObject holder)
		{
			return ErrorMessages.Returns.NoMatch;
		}

		return await AttributeService.GetAttributeAsync(executor, holder, "TZ", IAttributeService.AttributeMode.Read, true) switch
		{
			SharpAttribute[] tz => tz.Last().Value.ToPlainText(),
			Error<string> refused => refused.Value,
			_ => await AccountTimeZoneOrUnsetAsync(executor, holder)
		};
	}

	/// <summary>
	/// What timezone() returns for an object with no TZ of its own: its account's, read as get() reads it, or what
	/// get() returns for an unset attribute (empty, or <c>#-1 NO PERMISSION TO GET ATTRIBUTE</c>).
	/// </summary>
	private async ValueTask<CallState> AccountTimeZoneOrUnsetAsync(AnySharpObject executor, AnySharpObject holder)
		=> holder is SharpPlayer player && await AccountHolderOfAsync(player) is SharpAccountHolder account
			? await AttributeService.GetAttributeAsync(executor, new AnySharpObject(account), "TZ",
					IAttributeService.AttributeMode.Read, false) switch
			{
				SharpAttribute[] tz => tz.Last().Value.ToPlainText(),
				Error<string> refused => refused.Value,
				_ => await MissingAttributeGetResultAsync(executor, holder, "TZ")
			}
			: await MissingAttributeGetResultAsync(executor, holder, "TZ");

	/// <summary>
	/// The decimal places TinyMUX's time() and convsecs() take as their last argument: its leading integer, 0 to 7,
	/// or null when the argument is not there.
	/// </summary>
	private static int? MuxFractionDigits(IReadOnlyDictionary<string, CallState> args, string key)
		=> args.TryGetValue(key, out var arg)
			? Math.Clamp(SearchSpecEngine.LeadingInteger(arg.Message.ToPlainText().Trim()), 0, 7)
			: null;

	/// <summary>
	/// <paramref name="instant"/> in PennMUSH's time-string format, with up to <paramref name="digits"/> decimal
	/// places on the seconds as TinyMUX writes them: trailing zeros dropped, and the point too when nothing is left.
	/// </summary>
	private static string MuxDateString(DateTimeOffset instant, int digits)
	{
		var fraction = digits > 0
			? (instant.Ticks % TimeSpan.TicksPerSecond).ToString("D7", CultureInfo.InvariantCulture)[..digits].TrimEnd('0')
			: string.Empty;
		return instant.ToString("ddd MMM dd HH:mm:ss", CultureInfo.InvariantCulture)
			+ (fraction.Length > 0 ? "." + fraction : string.Empty)
			+ instant.ToString(" yyyy", CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// The zone time() reads: a named zone, or a number of hours east of UTC added as it is, as Penn adds
	/// <c>tz_offset</c> (<c>src/funtime.c:153</c>). An offset is not a <see cref="TimeZoneInfo"/>, which
	/// allows only whole minutes within 14 hours.
	/// </summary>
	private union TimeZoneArgument(TimeZoneInfo, TimeSpan, Error<string>);

	/// <summary>
	/// PennMUSH's <c>parse_timezone_arg</c> (<c>src/tz.c:445-518</c>): <c>UTC</c>, a zone name, an integer as the
	/// hours east of GMT (<c>Etc/GMT</c> with the sign turned round), or any number of hours under 24; otherwise
	/// an object's <c>TZ</c> attribute (<see cref="ObjectTimeZoneAsync"/>), or the server's zone when it has none.
	/// Penn takes only a dbref or objid for the object; SharpMUSH also finds one by name, such as <c>*player</c>,
	/// once the argument is no zone, and an account by its <c>#acct:&lt;key&gt;</c>.
	/// </summary>
	private async ValueTask<TimeZoneArgument> TimeZoneArgumentAsync(IMUSHCodeParser parser, AnySharpObject executor,
		string argument)
	{
		var direct = NamedOrNumericTimeZone(argument);
		if (direct is not Error<string>)
		{
			return direct;
		}

		if (await TimeZoneHolderAsync(parser, executor, argument) is not AnySharpObject found)
		{
			return new Error<string>(ErrorMessages.Returns.InvalidTimezone);
		}

		return await ObjectTimeZoneAsync(executor, found) is string zone
			? NamedOrNumericTimeZone(zone)
			: TimeZoneInfo.Local;
	}

	/// <summary>
	/// The zone <paramref name="holder"/> keeps in its <c>TZ</c> attribute, as <paramref name="executor"/> may read it.
	/// A player that has none of its own falls back to its account's (<c>#acct:&lt;key&gt;/TZ</c>), so a person sets
	/// one zone for every character; a <c>TZ</c> the executor may not read is not passed over for the account's.
	/// </summary>
	private async ValueTask<Found<string>> ObjectTimeZoneAsync(AnySharpObject executor, AnySharpObject holder)
	{
		var own = await AttributeService.GetAttributeAsync(executor, holder, "TZ", IAttributeService.AttributeMode.Read, true);
		return own switch
		{
			SharpAttribute[] tz => tz.Last().Value.ToPlainText(),
			None when holder is SharpPlayer player => await AccountTimeZoneAsync(executor, player),
			_ => new NotFound()
		};
	}

	private async ValueTask<Found<string>> AccountTimeZoneAsync(AnySharpObject executor, SharpPlayer player)
		=> await AccountHolderOfAsync(player) is SharpAccountHolder account
			&& await AttributeService.GetAttributeAsync(executor, new AnySharpObject(account), "TZ",
				IAttributeService.AttributeMode.Read, false) is SharpAttribute[] tz
				? tz.Last().Value.ToPlainText()
				: new NotFound();

	/// <summary>The <c>#acct:&lt;key&gt;</c> holder of <paramref name="player"/>'s account.</summary>
	private async ValueTask<Found<SharpAccountHolder>> AccountHolderOfAsync(SharpPlayer player)
	{
		var token = ExecutionBudget.CurrentToken;
		return AccountHolders.ForAccount((await AccountService.GetAccountForCharacterAsync(player.Object.DBRef, token))?.Id)
				is DBRef reference
			? await Mediator.Send(new GetAccountHolderQuery(reference), token)
			: new NotFound();
	}

	private async ValueTask<AnyOptionalSharpObject> TimeZoneHolderAsync(IMUSHCodeParser parser, AnySharpObject executor,
		string argument)
		=> HelperFunctions.ParseDbRef(argument) switch
		{
			DBRef account when account.IsAccountHolder()
				=> await Mediator.Send(new GetAccountHolderQuery(account)) is SharpAccountHolder holder
					? new AnyOptionalSharpObject(new AnySharpObject(holder))
					: new AnyOptionalSharpObject(new None()),
			DBRef dbref => await Mediator.Send(new GetObjectNodeQuery(dbref)),
			_ => await LocateService.Locate(parser, executor, executor, argument, LocateFlags.All) switch
			{
				AnySharpObject named => new AnyOptionalSharpObject(named),
				_ => new AnyOptionalSharpObject(new None())
			}
		};

	/// <summary>
	/// The zone a function's <c>timezone</c> argument names, read as time()'s is (<see cref="TimeZoneArgumentAsync"/>),
	/// with <c>local</c> the server's. Any name the zone database knows comes first, Windows names with spaces included.
	/// </summary>
	private ValueTask<TimeZoneArgument> GivenTimeZoneAsync(IMUSHCodeParser parser, AnySharpObject executor, string argument)
		=> argument.Equals("local", StringComparison.OrdinalIgnoreCase)
			? ValueTask.FromResult<TimeZoneArgument>(TimeZoneInfo.Local)
			: TimeZones.TryFind(argument, out var named)
				? ValueTask.FromResult<TimeZoneArgument>(named)
				: TimeZoneArgumentAsync(parser, executor, argument);

	/// <summary><paramref name="instant"/> as the wall clock of <paramref name="zone"/>.</summary>
	private static DateTimeOffset InTimeZone(DateTimeOffset instant, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(instant, zone);

	/// <summary>
	/// <paramref name="instant"/> moved by a number of hours east of UTC, written with no offset of its own, as time() does.
	/// </summary>
	private static DateTimeOffset ByOffset(DateTimeOffset instant, TimeSpan offset)
		=> new(instant.UtcDateTime + offset, TimeSpan.Zero);

	private static TimeZoneArgument NamedOrNumericTimeZone(string argument)
	{
		if (argument.Equals("UTC", StringComparison.OrdinalIgnoreCase))
		{
			return TimeZoneInfo.Utc;
		}

		if (TimeZoneNamePattern().IsMatch(argument) && TimeZones.TryFind(argument, out var named))
		{
			return named;
		}

		if (int.TryParse(argument, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var hours)
				&& TimeZones.TryFind($"Etc/GMT{-(long)hours:+0;-0;+0}", out var etc))
		{
			return etc;
		}

		return decimal.TryParse(argument, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
				CultureInfo.InvariantCulture, out var offset) && Math.Abs(offset) < 24
			? TimeSpan.FromSeconds((double)Math.Floor(offset * 3600))
			: new Error<string>(ErrorMessages.Returns.InvalidTimezone);
	}

	/// <summary><c>is_valid_tzname</c> (<c>src/tz.c:96-126</c>), but with any number of parts: Penn refuses installed
	/// zones such as <c>America/Argentina/Buenos_Aires</c>.</summary>
	[GeneratedRegex(@"\A[A-Z][A-Za-z0-9_+-]+(?:/[A-Z][A-Za-z0-9_+-]+)*\z")]
	private static partial Regex TimeZoneNamePattern();

	[SharpFunction(Name = "timecalc", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["timestring"])]
	public ValueTask<CallState> TimeCalc(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var timeStr = args["0"].Message.ToPlainText().Trim();
		if (timeStr.Equals("now", StringComparison.OrdinalIgnoreCase) && SideEffectFreeEvaluation.RefuseNonDeterministic())
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.FunctionDisabled));
		}

		if (!TryParseTimeCalcBase(timeStr, out var baseTime))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.BadArgumentFormat.Replace("{0}", "TIMECALC"));
		}

		var result = CalcModifiers(args)
			.Aggregate(baseTime, (time, modifier) =>
				ApplyCalcModifier(time, modifier.ToLowerInvariant(), trimStartOfUnit: false, ApplyTimeCalcOffset));

		// PennMUSH: "timecalc() returns a time in the same format as time()".
		return ValueTask.FromResult<CallState>(result.ToString(PennTimeFormat, CultureInfo.InvariantCulture));
	}

	private static bool TryParseTimeCalcBase(string timeStr, out DateTimeOffset baseTime)
	{
		if (timeStr.Equals("now", StringComparison.OrdinalIgnoreCase))
		{
			baseTime = DateTimeOffset.UtcNow;
			return true;
		}

		if (long.TryParse(timeStr, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var secs))
		{
			baseTime = DateTimeOffset.FromUnixTimeSeconds(secs);
			return true;
		}

		if (DateTime.TryParse(timeStr, CultureInfo.InvariantCulture, out var parsed))
		{
			baseTime = new DateTimeOffset(parsed);
			return true;
		}

		baseTime = default;
		return false;
	}

	/// <summary>Parses a time offset like "+100 years", "-5 days", etc.</summary>
	private static DateTimeOffset ApplyTimeCalcOffset(DateTimeOffset time, string modifier)
		=> SplitOffset(modifier) is (var amount, var unit)
			? unit.TrimEnd('s') switch
			{
				"year" => time.AddYears((int)amount),
				"month" => time.AddMonths((int)amount),
				"week" => time.AddDays(amount * 7),
				"day" => time.AddDays(amount),
				"hour" => time.AddHours(amount),
				"minute" => time.AddMinutes(amount),
				"second" => time.AddSeconds(amount),
				_ => time
			}
			: time;

	/// <summary>
	/// <c>timeofday([&lt;room&gt;[, &lt;seconds&gt;]])</c>: the time of day in a room, <c>HH:MM</c>, now or at an instant. See
	/// <see cref="TimeOfDayService"/> for where it comes from.
	/// </summary>
	[SharpFunction(Name = "timeofday", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["room", "seconds"])]
	public async ValueTask<CallState> TimeOfDay(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var name = args.TryGet(0, out var roomArg) ? roomArg.Message.ToPlainText().Trim() : "";
		DateTimeOffset? instant = null;
		if (args.TryGet(1, out var secondsArg) && secondsArg.Message.ToPlainText().Trim() is { Length: > 0 } seconds)
		{
			if (!TimePrecisions.TryParseInstant(seconds, out var given)) return ErrorMessages.Returns.TimeInteger;
			instant = given;
		}

		if (name.Length == 0) return await InRoomAsync((await LocateService.Room(executor)).WithExitOption());
		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, name, LocateFlags.All,
			async found => found.IsRoom ? await InRoomAsync(found) : ErrorMessages.Returns.NotARoom);

		async ValueTask<CallState> InRoomAsync(AnySharpObject room)
			=> (await parser.ServiceProvider.GetRequiredService<TimeOfDayService>().InAsync(parser, room, instant)).ToString("HH:mm", CultureInfo.InvariantCulture);
	}

	[SharpFunction(Name = "timefmt", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["format", "seconds", "timezone"])]
	public async ValueTask<CallState> TimeFmt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var format = args["0"].Message.ToPlainText();

		DateTimeOffset dt;
		if (args.TryGetValue("1", out var secsArg))
		{
			var secsStr = secsArg.Message.ToPlainText();
			if (!TimePrecisions.TryParseInstant(secsStr, out dt))
			{
				return ErrorMessages.Returns.TimeInteger;
			}
		}
		else if (SideEffectFreeEvaluation.RefuseNonDeterministic())
		{
			return ErrorMessages.Returns.FunctionDisabled;
		}
		else
		{
			dt = DateTimeOffset.Now;
		}

		if (args.TryGetValue("2", out var tzArg))
		{
			var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
			switch (await GivenTimeZoneAsync(parser, executor, tzArg.Message.ToPlainText()))
			{
				case TimeZoneInfo tz:
					dt = InTimeZone(dt, tz);
					break;
				case TimeSpan offset:
					dt = ByOffset(dt, offset);
					break;
				default:
					return ErrorMessages.Returns.NoSuchTimezone;
			}
		}
		else
		{
			dt = dt.ToLocalTime();
		}

		var result = TimeFmtPattern().Replace(format, match =>
			TimeFmtCodes.TryGetValue(match.Groups["code"].Value[0], out var render)
				? render(dt)
				: ErrorMessages.Returns.InvalidEscapeCode);

		return result;
	}

	/// <summary>
	/// <c>timefmt()</c>'s <c>$</c>-escapes, each to what it writes. A code missing here is
	/// <see cref="ErrorMessages.Returns.InvalidEscapeCode"/>.
	/// </summary>
	private static readonly FrozenDictionary<char, Func<DateTimeOffset, string>> TimeFmtCodes =
		new Dictionary<char, Func<DateTimeOffset, string>>
		{
			['$'] = _ => "$",
			['a'] = dt => dt.ToString("ddd"),
			['A'] = dt => dt.ToString("dddd"),
			['b'] = dt => dt.ToString("MMM"),
			['B'] = dt => dt.ToString("MMMM"),
			['c'] = dt => dt.ToString("f"),
			['d'] = dt => dt.ToString("dd"),
			['H'] = dt => dt.ToString("HH"),
			['I'] = dt => dt.ToString("hh"),
			['j'] = dt => dt.DayOfYear.ToString("D3"),
			['m'] = dt => dt.ToString("MM"),
			['M'] = dt => dt.ToString("mm"),
			['p'] = dt => dt.ToString("tt"),
			['P'] = dt => dt.ToString("tt"),
			['S'] = dt => dt.ToString("ss"),
			['U'] = CalculateWeekOfYearFromSunday,
			['w'] = dt => ((int)dt.DayOfWeek).ToString(),
			['W'] = CalculateWeekOfYearFromMonday,
			['x'] = dt => dt.ToString("d"),
			['X'] = dt => dt.ToString("T"),
			['y'] = dt => dt.ToString("yy"),
			['Y'] = dt => dt.ToString("yyyy"),
			['Z'] = dt => dt.ToString("zzz")
		}.ToFrozenDictionary();

	private static string CalculateWeekOfYearFromSunday(DateTimeOffset dt)
	{
		var startOfYear = new DateTimeOffset(dt.Year, 1, 1, 0, 0, 0, dt.Offset);
		var daysOffset = (int)startOfYear.DayOfWeek;
		var firstSunday = daysOffset == 0 ? startOfYear : startOfYear.AddDays(7 - daysOffset);
		var weekNumber = dt < firstSunday ? 0 : (int)((dt - firstSunday).TotalDays / 7) + 1;
		return weekNumber.ToString("D2");
	}

	private static string CalculateWeekOfYearFromMonday(DateTimeOffset dt)
	{
		var startOfYear = new DateTimeOffset(dt.Year, 1, 1, 0, 0, 0, dt.Offset);
		var daysOffset = (int)startOfYear.DayOfWeek;
		var firstMonday = daysOffset <= 1 ? startOfYear.AddDays(1 - daysOffset) : startOfYear.AddDays(8 - daysOffset);
		var weekNumber = dt < firstMonday ? 0 : (int)((dt - firstMonday).TotalDays / 7) + 1;
		return weekNumber.ToString("D2");
	}

	[SharpFunction(Name = "timestring", MinArgs = 1, MaxArgs = 3,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["seconds", "pad", "precision"])]
	public ValueTask<CallState> TimeString(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		if (!TryPrecision(args, "2", out var precision))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.InvalidPrecision);
		}

		var secsStr = args["0"].Message.ToPlainText();
		var padFlag = ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, "0").ToPlainText();

		if (!TimePrecisions.TryParseSecondsParts(secsStr, out var totalSecs, out var fractionMs))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.Integer);
		}

		// Both parts carry the sign, so a sub-second negative — where the whole part is 0 — is only
		// visible in the remainder.
		if (totalSecs < 0 || fractionMs < 0)
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.SecondsMustNotBeNegative);
		}

		// fun_timestring refuses a pad that is_uinteger does not accept with e_uints
		// (src/funtime.c:494-497) rather than quietly not padding. An empty pad ahead of a precision,
		// which PennMUSH's two-argument form cannot have, is an omitted one, as etime()'s width is.
		var pad = 0;
		if (!(padFlag.Length == 0 && args.ContainsKey("2")) && !ArgHelpers.TryUnsignedInteger(parser, padFlag, out pad))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.UIntegers);
		}

		// Divided out rather than handed to TimeSpan, which overflows past ~9.2e11 seconds and made
		// the function return EMPTY — the one answer a caller cannot tell from a real one. Integer
		// division covers the whole non-negative long and cannot throw.
		//
		// PennMUSH stops well short of that: fun_timestring reads its seconds into an "unsigned int"
		// (src/funtime.c:484-501), so it refuses anything past 32 bits. That ceiling is a property of
		// the C type rather than of timestring, and SharpMUSH is 64-bit throughout, so it is not
		// reproduced here.
		var days = totalSecs / 86400;
		var hours = totalSecs % 86400 / 3600;
		var minutes = totalSecs % 3600 / 60;
		var secondsField = TimePrecisions.FormatSecondsField(totalSecs % 60, fractionMs, precision);

		// fun_timestring (src/funtime.c:509-519) prints each field with printf's "%2u" — right-aligned
		// in two columns — and separates fields with ONE space. Two-digit values therefore close up
		// ("timestring(281)" is " 4m 41s", not " 4m  41s"), and only the leading field of the days
		// form is unpadded. Joining single-digit fields with two spaces happens to agree; anything
		// that reaches ten does not, which is what made every rendered age in the game an hour into
		// its life read wrong.
		if (pad == 2)
		{
			return ValueTask.FromResult<CallState>(
				$"{days:D2}d {hours:D2}h {minutes:D2}m {PadSecondsField(secondsField, 2)}s");
		}

		var seconds = AlignSecondsField(secondsField, 2);

		// "pad || days > 0" in Penn: any non-zero pad, or a span that reached a day, shows every unit.
		if (pad != 0 || days > 0)
		{
			return ValueTask.FromResult<CallState>(
				$"{days}d {hours,2}h {minutes,2}m {seconds}");
		}

		return ValueTask.FromResult<CallState>(hours > 0
			? $"{hours,2}h {minutes,2}m {seconds}"
			: minutes > 0
				? $"{minutes,2}m {seconds}"
				: seconds);
	}

	/// <summary>
	/// Right-aligns the whole-seconds part of a rendered seconds field to <paramref name="width"/>
	/// with spaces and appends the unit, so a fraction (which widens the field on its own) is never
	/// counted towards the alignment.
	/// </summary>
	private static string AlignSecondsField(string text, int width)
	{
		var point = text.IndexOf('.');
		return point < 0
			? text.PadLeft(width) + "s"
			: text[..point].PadLeft(width) + text[point..] + "s";
	}

	/// <summary>
	/// Zero-pads the whole-seconds part of a rendered seconds field, leaving any fraction alone.
	/// PennMUSH's pad flag widens the number to two digits, so 1.5s pads to "01.500s" — padding the
	/// whole rendered field instead would give "1.500s" no padding at all, since it is already wide.
	/// </summary>
	private static string PadSecondsField(string text, int width)
	{
		var point = text.IndexOf('.');
		return point < 0
			? text.PadLeft(width, '0')
			: text[..point].PadLeft(width, '0') + text[point..];
	}

	/// <remarks>
	/// PennMUSH's uptime() is seconds for every type, and -1 for an event that has not happened or
	/// is disabled. SharpMUSH has no save or dbck scheduler, so those report -1 rather than a
	/// plausible "now" that softcode would treat as a real timestamp.
	/// </remarks>
	[SharpFunction(Name = "uptime", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.StripAnsi | FunctionFlags.NonDeterministic,
		ParameterNames = ["type", "precision"])]
	public async ValueTask<CallState> Uptime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TryPrecision(parser.CurrentState.ArgumentList, "1", out var precision))
		{
			return ErrorMessages.Returns.InvalidPrecision;
		}

		var arg0 = parser.CurrentState.ArgumentList.TryGet(0, out var arg0Value)
			? arg0Value.Message.ToPlainText()
			: null;

		var data = (await ObjectDataService.GetExpandedServerDataAsync<UptimeData>())!;

		long? milliseconds = arg0?.ToLowerInvariant() switch
		{
			null or "" or "upsince" => data.StartTime.ToUnixTimeMilliseconds(),
			"reboot" => data.LastRebootTime.ToUnixTimeMilliseconds(),
			"purge" => data.NextPurgeTime.ToUnixTimeMilliseconds(),
			"warnings" => data.NextWarningTime.ToUnixTimeMilliseconds(),
			"save" or "nextsave" or "dbck" => null,
			_ => data.StartTime.ToUnixTimeMilliseconds()
		};

		return milliseconds is null
			? "-1"
			: TimePrecisions.Format(milliseconds.Value, precision);
	}

	[SharpFunction(Name = "utctime", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic, ParameterNames = [])]
	public ValueTask<CallState> CurrentCoordinatedUniversalTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult<CallState>(
			DateTimeOffset.UtcNow.ToString(PennTimeFormat, CultureInfo.InvariantCulture));

	/// <summary>
	/// An object's creation time, in PennMUSH's unit — seconds since the epoch — unless a precision
	/// argument asks otherwise.
	/// </summary>
	/// <remarks>
	/// <para>PennMUSH has no &lt;utc&gt; argument here and none is possible: a Unix epoch value names
	/// one instant, with no timezone to vary by. Slot 2 is the precision argument instead.</para>
	/// <para>SharpMUSH's objid carries milliseconds, so unlike PennMUSH,
	/// <c>[num(%0)]:[csecs(%0)]</c> does not reconstruct one. <c>csecs(&lt;object&gt;,ms)</c> is the
	/// field objid actually holds.</para>
	/// </remarks>
	[SharpFunction(Name = "csecs", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object", "precision"])]
	public async ValueTask<CallState> CSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TryPrecision(parser.CurrentState.ArgumentList, "1", out var precision))
		{
			return ErrorMessages.Returns.InvalidPrecision;
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var targetArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, targetArg,
			LocateFlags.All,
			found => TimePrecisions.Format(found.Object().CreationTime, precision));
	}

	/// <remarks>See <see cref="CSecs"/> on why slot 2 is precision rather than &lt;utc&gt;.</remarks>
	[SharpFunction(Name = "msecs", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["object", "precision"])]
	public async ValueTask<CallState> ModifiedSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// Every write to the object or attribute moves this time, and memo() does not notice each of them.
		AttributeReadLog.Untracked();
		if (!TryPrecision(parser.CurrentState.ArgumentList, "1", out var precision))
		{
			return ErrorMessages.Returns.InvalidPrecision;
		}

		var targetArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		if (HelperFunctions.SplitObjectAndAttr(targetArg) is { } attribute)
		{
			return await AttributeModifiedTimeAsync(parser, attribute, modified => new CallState(TimePrecisions.Format(modified, precision)));
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser, executor, executor, targetArg,
			LocateFlags.All,
			async found => await PermissionService.CanExamine(executor, found)
				? new CallState(TimePrecisions.Format(found.Object().ModifiedTime, precision))
				: PermissionRefusal.Examine(found).Return);
	}

	/// <summary>
	/// <c>mtime()</c> and <c>msecs()</c> given <c>&lt;object&gt;/&lt;attribute&gt;</c>: when that attribute's value was last
	/// written, found as <c>get()</c> finds it (through <c>@parent</c>, readable by whoever may read the value).
	/// Empty when the attribute has no recorded time.
	/// </summary>
	private async ValueTask<CallState> AttributeModifiedTimeAsync(IMUSHCodeParser parser, ObjectAttribute target,
		Func<long, CallState> format)
	{
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await LocateService.LocateAndNotifyIfInvalid(parser, executor, executor, target.Object, LocateFlags.All) switch
		{
			AnySharpObject found => await AttributeService.GetAttributeAsync(executor, found, target.Attribute,
					mode: IAttributeService.AttributeMode.Read, parent: true) switch
			{
				SharpAttribute[] chain => chain[^1].ModifiedTime is { } modified ? format(modified) : new CallState(string.Empty),
				None => new CallState(ErrorMessages.Returns.NoSuchAttribute),
				Error<string> error => new CallState(error.Value)
			},
			_ => new CallState(ErrorMessages.Returns.NotVisible)
		};
	}

	[SharpFunction(Name = "etime", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["seconds", "width", "precision"])]
	public ValueTask<CallState> ETime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		if (!TryPrecision(args, "2", out var precision))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.InvalidPrecision);
		}

		var secsStr = args["0"].Message.ToPlainText();
		var width = args.TryGetValue("1", out var widthArg)
			? widthArg.Message.ToPlainText()
			: null;

		if (!TimePrecisions.TryParseSecondsParts(secsStr, out var totalSecs, out var fractionMs))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.Integer);
		}

		// PennMUSH's fun_etime rejects a negative (src/funtime.c: "secs < 0" -> e_range). Both parts
		// carry the sign, so a sub-second negative shows up only in the remainder.
		if (totalSecs < 0 || fractionMs < 0)
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.SecondsMustNotBeNegative);
		}

		// An empty width argument is an omitted one. It is reachable whenever a caller skips the
		// slot to reach precision — etime(<secs>,,ms) — and treating it as a malformed width would
		// make the third argument unreachable without inventing a width.
		// A width is read as fun_etime reads it, with is_integer, and a negative one is out of range
		// (src/funtime.c:375-383).
		var maxWidth = int.MaxValue;
		if (!string.IsNullOrWhiteSpace(width))
		{
			if (!ArgHelpers.TryInteger(parser, width, out maxWidth))
			{
				return new ValueTask<CallState>(ErrorMessages.Returns.WidthMustBeANumber);
			}

			if (maxWidth < 0)
			{
				return new ValueTask<CallState>(ErrorMessages.Returns.OutOfRange);
			}
		}

		var years = totalSecs / (365L * 86400L);
		var remainingDays = totalSecs / 86400L % 365;
		var weeks = remainingDays / 7;
		var days = remainingDays % 7;
		var hours = totalSecs % 86400L / 3600L;
		var minutes = totalSecs % 3600L / 60L;
		var seconds = totalSecs % 60L;

		var parts = new List<string>();

		if (years > 0) parts.Add($"{years}y");
		if (weeks > 0) parts.Add($"{weeks}w");
		if (days > 0) parts.Add($"{days}d");
		if (hours > 0) parts.Add($"{hours}h");
		if (minutes > 0) parts.Add($"{minutes}m");
		if (seconds > 0 || fractionMs > 0 || parts.Count == 0)
			parts.Add($"{TimePrecisions.FormatSecondsField(seconds, fractionMs, precision)}s");

		const string separator = "  ";
		var result = string.Join(separator, parts);

		// Trim from the end until it fits width
		if (result.Length > maxWidth && parts.Count > 1)
		{
			parts = parts.TakeWhile((_, index) =>
				string.Join(separator, parts.Take(index + 1)).Length <= maxWidth || index == 0
			).ToList();
			result = string.Join(separator, parts);
		}

		return ValueTask.FromResult<CallState>(result);
	}

	[SharpFunction(Name = "etimefmt", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["format", "seconds", "precision"])]
	public ValueTask<CallState> ETimeFmt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		if (!TryPrecision(args, "2", out var precision))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.InvalidPrecision);
		}

		var format = args["0"].Message.ToPlainText();
		var secsStr = args["1"].Message.ToPlainText();

		if (!TimePrecisions.TryParseSecondsParts(secsStr, out var totalSecs, out var fractionMs))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.Integer);
		}

		// PennMUSH: negative seconds return error. Both parts carry the sign, so a sub-second
		// negative shows up only in the remainder.
		if (totalSecs < 0 || fractionMs < 0)
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.SecondsMustNotBeNegative);
		}

		var years = totalSecs / (365L * 86400L);
		var remainingDays = totalSecs / 86400L % 365;
		var weeks = remainingDays / 7;
		var days = remainingDays % 7;
		var hours = totalSecs % 86400L / 3600L;
		var minutes = totalSecs % 3600L / 60L;
		var seconds = totalSecs % 60L;

		// Total values (for $t codes)
		var totalDays = totalSecs / 86400L;
		var totalHours = totalSecs / 3600L;
		var totalMinutes = totalSecs / 60L;

		var result = ETimeFmtPattern().Replace(format, match =>
		{
			var widthStr = match.Groups["width"].Value;
			var flags = match.Groups["flags"].Value.ToLowerInvariant();
			var codeChar = match.Groups["code"].Value;

			// The pattern's width group is \d* with no length bound, so "$99999999999s" overflows
			// Int32. A width nobody could render falls back to no padding.
			var width = int.TryParse(widthStr, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedWidth)
				? parsedWidth
				: 0;
			var addSuffix = flags.Contains('x');
			var skipZero = flags.Contains('z');
			var useTotal = flags.Contains('t');
			var isUpperCase = char.IsUpper(codeChar[0]);
			var code = char.ToLowerInvariant(codeChar[0]);
			var padChar = isUpperCase && width > 0 ? '0' : ' ';

			if (code == '$') return "$";

			// The seconds field is the only one precision reaches: every larger unit is whole by
			// construction, so rendering a fraction anywhere else would invent digits.
			if (code == 's')
			{
				var wholeSeconds = useTotal ? totalSecs : seconds;
				if (skipZero && wholeSeconds == 0 && fractionMs == 0) return "";

				var secondsText = TimePrecisions.FormatSecondsField(wholeSeconds, fractionMs, precision);
				var padded = width > 0
					? (padChar == '0' ? PadSecondsField(secondsText, width) : secondsText.PadLeft(width, padChar))
					: secondsText;
				return addSuffix ? padded + "s" : padded;
			}

			var (value, suffix) = code switch
			{
				'y' => (years, "y"),
				'w' => (weeks, "w"),
				'd' => (useTotal ? totalDays : days, "d"),
				'h' => (useTotal ? totalHours : hours, "h"),
				'm' => (useTotal ? totalMinutes : minutes, "m"),
				_ => (0L, "")
			};

			if (skipZero && value == 0) return "";

			var valueStr = width > 0
				? value.ToString(CultureInfo.InvariantCulture).PadLeft(width, padChar)
				: value.ToString(CultureInfo.InvariantCulture);
			return addSuffix ? valueStr + suffix : valueStr;
		});

		return ValueTask.FromResult<CallState>(result);
	}

	/// <remarks>A third argument, as TinyMUX takes it, is the number of decimal places on the seconds
	/// (<see cref="MuxDateString"/>), and a zone of <c>local</c> or nothing is the server's.</remarks>
	[SharpFunction(Name = "CONVSECS", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["seconds", "timezone", "precision"])]
	public async ValueTask<CallState> ConvSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var secsStr = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var digits = MuxFractionDigits(parser.CurrentState.ArgumentList, "2");
		var timezone = parser.CurrentState.ArgumentList.TryGet(1, out var tzArg)
			? tzArg.Message.ToPlainText()
			: null;
		if (digits is not null && (timezone?.Length is null or 0 || timezone.Equals("local", StringComparison.OrdinalIgnoreCase)))
		{
			timezone = null;
		}

		if (!TimePrecisions.TryParseInstant(secsStr, out var dateTime))
		{
			return ErrorMessages.Returns.InvalidSeconds;
		}

		if (timezone == null)
		{
			return MuxDateString(dateTime.ToLocalTime(), digits ?? 0);
		}

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await GivenTimeZoneAsync(parser, executor, timezone) switch
		{
			TimeZoneInfo tz => MuxDateString(InTimeZone(dateTime, tz), digits ?? 0),
			TimeSpan offset => MuxDateString(ByOffset(dateTime, offset), digits ?? 0),
			Error<string> => ErrorMessages.Returns.InvalidTimezone
		};
	}

	[SharpFunction(Name = "CONVTIME", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular,
		ParameterNames = ["time-string", "timezone", "precision"])]
	public async ValueTask<CallState> ConvTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TryPrecision(parser.CurrentState.ArgumentList, "2", out var precision))
		{
			return ErrorMessages.Returns.InvalidPrecision;
		}

		var timeStr = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var timezone = parser.CurrentState.ArgumentList.TryGet(1, out var tzArg)
			? tzArg.Message.ToPlainText()
			: string.Empty;

		// Format: Ddd MMM DD HH:MM:SS YYYY, as time() and LASTLOGOUT write it, or any date and time .NET reads
		// (2026-12-31 20:00). A time that names no offset of its own is read in the given time zone (the
		// server's when none is given); one that does (2026-12-31T20:00Z, ...+02:00) keeps it.
		var zone = timezone.Length == 0
			? TimeZoneInfo.Local
			: await GivenTimeZoneAsync(parser, await parser.CurrentState.KnownExecutorObject(Mediator), timezone);

		if (zone is Error<string>)
		{
			return ErrorMessages.Returns.InvalidTimezone;
		}

		if (DateTime.TryParseExact(timeStr, PennTimeFormat, CultureInfo.InvariantCulture,
			DateTimeStyles.None, out var pennTime))
		{
			// PennMUSH's mktime() moves a time the clocks skip on past the gap; code that reads this format relies on it.
			return Instant(pennTime);
		}

		if (DateTime.TryParse(timeStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var local)
			&& local.Kind == DateTimeKind.Unspecified)
		{
			// Any other format: a wall-clock time the zone skips when summer time starts names no instant.
			return zone is TimeZoneInfo skipping && skipping.IsInvalidTime(local) ? ErrorMessages.Returns.InvalidTime : Instant(local);
		}

		if (!DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture, out var dateTime))
		{
			return ErrorMessages.Returns.InvalidTime;
		}

		return TimePrecisions.Format(dateTime.ToUnixTimeMilliseconds(), precision);

		CallState Instant(DateTime wallClock) => TimePrecisions.Format(zone switch
		{
			TimeZoneInfo inZone => new DateTimeOffset(wallClock, inZone.GetUtcOffset(wallClock)).ToUnixTimeMilliseconds(),
			TimeSpan offset => new DateTimeOffset(DateTime.SpecifyKind(wallClock - offset, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
			_ => 0
		}, precision);
	}

	[SharpFunction(Name = "CONVUTCSECS", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular,
		ParameterNames = ["seconds"])]
	public ValueTask<CallState> ConvUtcSecs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var secsStr = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		if (!TimePrecisions.TryParseInstant(secsStr, out var dateTime))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.InvalidSeconds);
		}

		return ValueTask.FromResult<CallState>(
			dateTime.UtcDateTime.ToString(PennTimeFormat, CultureInfo.InvariantCulture));
	}

	[SharpFunction(Name = "CONVUTCTIME", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular,
		ParameterNames = ["time-string", "precision"])]
	public ValueTask<CallState> ConvUtcTime(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (!TryPrecision(parser.CurrentState.ArgumentList, "1", out var precision))
		{
			return new ValueTask<CallState>(ErrorMessages.Returns.InvalidPrecision);
		}

		var timeStr = parser.CurrentState.ArgumentList[0].Message.ToPlainText();

		// Try standard format first: Ddd Mmm DD HH:MM:SS YYYY
		if (DateTimeOffset.TryParseExact(timeStr, PennTimeFormat, CultureInfo.InvariantCulture,
			DateTimeStyles.AssumeUniversal, out var dateTime))
		{
			return ValueTask.FromResult<CallState>(
				TimePrecisions.Format(dateTime.ToUnixTimeMilliseconds(), precision));
		}

		// Fallback: try generic UTC parse
		if (DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture,
			DateTimeStyles.AssumeUniversal, out dateTime))
		{
			return ValueTask.FromResult<CallState>(
				TimePrecisions.Format(dateTime.ToUnixTimeMilliseconds(), precision));
		}

		return ValueTask.FromResult<CallState>(ErrorMessages.Returns.InvalidTime);
	}
}