using Mediator;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Library;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries;
using SharpMUSH.Library.Queries.Database;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using LockPredicate =
	System.Func<SharpMUSH.Library.DiscriminatedUnions.AnySharpObject,
		SharpMUSH.Library.DiscriminatedUnions.AnySharpObject, System.Threading.Tasks.ValueTask<bool>>;

namespace SharpMUSH.Implementation.Visitors;

/// <summary>
/// Visitor for compiling PennMUSH lock expressions into an executable async delegate.
/// Supports all 11 documented PennMUSH lock key types including name, owner, carry, attribute,
/// evaluation, indirect, DBRef list, IP/hostname, channel, and bit locks.
/// Uses mediator queries to access services without creating circular dependencies.
/// <para>
/// Leaves are ordinary async lambdas and the operators are ordinary C#, so every database read a
/// lock makes is awaited rather than blocked on, and nothing is emitted as IL at runtime. The
/// short-circuit of <c>&amp;</c> and <c>|</c> is the language's own, so the right operand of
/// <c>a&amp;b</c> is not evaluated — and its database reads not made — when <c>a</c> is false.
/// </para>
/// </summary>
/// <param name="services">The locate, attribute and lock services a compiled lock reaches at evaluation time</param>
/// <param name="med">Mediator for database queries</param>
public class SharpMUSHBooleanExpressionVisitor(
	ILockEvaluationServices services,
	IMediator med) : SharpMUSHBoolExpParserBaseVisitor<LockPredicate>
{
	private static readonly ValueTask<bool> FalseResult = ValueTask.FromResult(false);
	private static readonly ValueTask<bool> TrueResult = ValueTask.FromResult(true);

	private static readonly LockPredicate False = (_, _) => FalseResult;
	private static readonly LockPredicate True = (_, _) => TrueResult;

	protected override LockPredicate AggregateResult(LockPredicate aggregate, LockPredicate nextResult)
		=> aggregate ?? nextResult ?? False;

	// Legacy service slots have no token parameter. Bound their read-only waits without changing
	// the interface; eval locks can execute code and must remain directly awaited instead.
	private static ValueTask<T> Read<T>(Func<ValueTask<T>> readFactory)
	{
		ExecutionBudget.Current?.ThrowIfExceeded();
		var read = readFactory();
		return read.IsCompletedSuccessfully || !ExecutionBudget.CurrentToken.CanBeCanceled
			? read
			: new ValueTask<T>(read.AsTask().WaitAsync(ExecutionBudget.CurrentToken));
	}

	/// <summary>
	/// A lock's operands are fixed the moment it is compiled, so the work of reading them is too.
	/// <c>ParseDbRef</c> is a regex match, and running it per evaluation was the dominant cost of a
	/// lock check — measured at 129 ns and 592 B for every <c>#1</c> leaf, against a composition that
	/// costs single-digit nanoseconds. Doing it here puts it behind the compiled-expression cache,
	/// where it is paid once per lock string.
	/// </summary>
	/// <returns>The dbref the operand names, or <c>null</c> when it names something else.</returns>
	private static DBRef? ParsedAtCompileTime(string target)
	{
		return HelperFunctions.ParseDbRef(target) is DBRef parsed ? parsed : null;
	}

	// A lock is evaluated on every movement and every permission check, so the pattern is built once
	// and shared rather than rebuilt per evaluation, and it carries the wildcard match bound with it.
	private static bool MatchesName(AnySharpObject dbRef, string pattern)
	{
		var regex = SoftcodeRegex.Wildcard(pattern);
		return SoftcodeRegex.IsMatch(regex, dbRef.Object().Name)
			|| (dbRef.Aliases != null && dbRef.Aliases.Any(alias => SoftcodeRegex.IsMatch(regex, alias.Trim())));
	}

	/// <summary>
	/// A lock check runs on every movement and permission test, so a key that faults — a database
	/// read that fails, a bad pattern, an object gone mid-check — denies rather than crashing the
	/// command that asked. Only the execution budget's own cancellation is let through, so a runaway
	/// evaluation still stops.
	/// </summary>
	private static LockPredicate DeniedOnFault(LockPredicate predicate)
		=> (gatedObj, unlockerObj) => DenyOnFaultAsync(predicate, gatedObj, unlockerObj);

	private static async ValueTask<bool> DenyOnFaultAsync(LockPredicate predicate,
		AnySharpObject gatedObj, AnySharpObject unlockerObj)
	{
		try
		{
			return await predicate(gatedObj, unlockerObj);
		}
		catch (OperationCanceledException) when (ExecutionBudget.CurrentToken.IsCancellationRequested || ExecutionBudget.Current?.IsExceeded == true)
		{
			throw;
		}
		catch (Exception)
		{
			return false;
		}
	}

	public override LockPredicate VisitLock(SharpMUSHBoolExpParser.LockContext context)
		=> VisitChildren(context);

	public override LockPredicate VisitLockExprList(SharpMUSHBoolExpParser.LockExprListContext context)
		=> VisitChildren(context);

	public override LockPredicate VisitLockAndExpr(SharpMUSHBoolExpParser.LockAndExprContext context)
		=> Fold(context.lockExpr(), AndAlso);

	public override LockPredicate VisitLockOrExpr(SharpMUSHBoolExpParser.LockOrExprContext context)
		=> Fold(context.lockAndExpr(), OrElse);

	/// <summary>
	/// <c>a &amp; b</c>. The short-circuit is the language's own: <paramref name="right"/> is not
	/// invoked at all — and makes no database read — when <paramref name="left"/> is false.
	/// <para>
	/// Written as a synchronous combinator with an async slow path rather than one <c>async</c>
	/// lambda, because after the attribute and flag caches landed (#867/#869) the operand is
	/// usually already complete, and an <c>async</c> method pays for its state machine either way.
	/// Measured over an 8-term lock whose leaves all answer from cache: 79 ns for the plain
	/// <c>async</c> composition against 18 ns for this one, on a path where the surrounding
	/// FusionCache lookup costs ~89 ns.
	/// </para>
	/// </summary>
	private static LockPredicate AndAlso(LockPredicate left, LockPredicate right)
		=> (gatedObj, unlockerObj) =>
		{
			var first = left(gatedObj, unlockerObj);
			if (!first.IsCompletedSuccessfully)
			{
				return AndAlsoAwaited(first, right, gatedObj, unlockerObj);
			}

			return first.Result ? right(gatedObj, unlockerObj) : FalseResult;
		};

	private static async ValueTask<bool> AndAlsoAwaited(ValueTask<bool> first, LockPredicate right,
		AnySharpObject gatedObj, AnySharpObject unlockerObj)
		=> await first && await right(gatedObj, unlockerObj);

	/// <summary>
	/// <c>a | b</c>, on the same terms as <see cref="AndAlso"/>: <paramref name="right"/> is not
	/// evaluated when <paramref name="left"/> is true.
	/// </summary>
	private static LockPredicate OrElse(LockPredicate left, LockPredicate right)
		=> (gatedObj, unlockerObj) =>
		{
			var first = left(gatedObj, unlockerObj);
			if (!first.IsCompletedSuccessfully)
			{
				return OrElseAwaited(first, right, gatedObj, unlockerObj);
			}

			return first.Result ? TrueResult : right(gatedObj, unlockerObj);
		};

	private static async ValueTask<bool> OrElseAwaited(ValueTask<bool> first, LockPredicate right,
		AnySharpObject gatedObj, AnySharpObject unlockerObj)
		=> await first || await right(gatedObj, unlockerObj);

	/// <summary>
	/// Combines the operands of one precedence level left-to-right. A single operand passes
	/// through untouched, so the `a` in `a | b` and the bare `a` produce identical delegates.
	/// Folding left keeps short-circuit evaluation in source order.
	/// </summary>
	private LockPredicate Fold<T>(T[] operands, Func<LockPredicate, LockPredicate, LockPredicate> combine)
		where T : Antlr4.Runtime.ParserRuleContext
	{
		var result = Visit(operands[0]);
		for (var i = 1; i < operands.Length; i++)
		{
			result = combine(result, Visit(operands[i]));
		}

		return result;
	}

	public override LockPredicate VisitLockExpr(SharpMUSHBoolExpParser.LockExprContext context)
		=> VisitChildren(context);

	public override LockPredicate VisitNotExpr(SharpMUSHBoolExpParser.NotExprContext context)
	{
		var inner = Visit(context.lockExpr());
		return (gatedObj, unlockerObj) =>
		{
			var result = inner(gatedObj, unlockerObj);
			return result.IsCompletedSuccessfully
				? result.Result ? FalseResult : TrueResult
				: NotAwaited(result);
		};
	}

	private static async ValueTask<bool> NotAwaited(ValueTask<bool> result) => !await result;

	public override LockPredicate VisitFalseExpr(SharpMUSHBoolExpParser.FalseExprContext context)
		=> False;

	public override LockPredicate VisitTrueExpr(SharpMUSHBoolExpParser.TrueExprContext context)
		=> True;

	public override LockPredicate VisitEnclosedExpr(SharpMUSHBoolExpParser.EnclosedExprContext context)
		=> Visit(context.lockExprList());

	public override LockPredicate VisitOwnerExpr(SharpMUSHBoolExpParser.OwnerExprContext context)
	{
		var target = LockLiteralText.ReadOperand(context.objectOperand());
		var targetDbRef = ParsedAtCompileTime(target);

		// For owner locks, check if the unlocker is owned by the owner of the named object
		return DeniedOnFault(async (_, unlockerObj) =>
		{
			var unlockerOwner = await unlockerObj.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
			var unlockerOwnerDbRef = unlockerOwner.Object.DBRef;

			// If target is a DBRef or objid like "#123" or "#123:timestamp", compare owner DBRefs
			if (!targetDbRef.HasValue)
				return false;

			// Get the target object by DBRef (validates creation timestamp if objid format)
			if (await med.Send(new GetObjectNodeQuery(targetDbRef.Value), ExecutionBudget.CurrentToken)
					is not AnySharpObject targetObject)
				return false;

			var targetOwner = await targetObject.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);
			return unlockerOwnerDbRef == targetOwner.Object.DBRef;
		});
	}

	public override LockPredicate VisitCarryExpr(SharpMUSHBoolExpParser.CarryExprContext context)
	{
		var target = LockLiteralText.ReadOperand(context.objectOperand());
		var targetDbRef = ParsedAtCompileTime(target);

		// PennMUSH OP_TCARRY: passes ONLY if unlocker CARRIES the target (not if IS the target)
		// If target is a DBRef or objid like "#123" or "#123:timestamp", check if carrying that specific object
		if (!targetDbRef.HasValue)
			return False;

		return DeniedOnFault(async (_, unlockerObj)
			=> unlockerObj.IsContainer && await CarriesAsync(unlockerObj, targetDbRef.Value));
	}

	public override LockPredicate VisitBitFlagExpr(SharpMUSHBoolExpParser.BitFlagExprContext context)
	{
		// sees_flag (src/boolexp.c:502-510) resolves the operand as written: name and alias match without
		// regard to case, but a single letter is compared exactly, so it must not be upper-cased here.
		var flag = LockLiteralText.Read(context.literal()).Trim();
		return (_, unlockerObj) => unlockerObj.Object().HasFlagOrLetter(flag);
	}

	public override LockPredicate VisitBitPowerExpr(SharpMUSHBoolExpParser.BitPowerExprContext context)
	{
		var power = LockLiteralText.Read(context.literal()).Trim();
		return (_, unlockerObj) => unlockerObj.HasPower(power);
	}

	public override LockPredicate VisitBitRoleExpr(SharpMUSHBoolExpParser.BitRoleExprContext context)
	{
		var role = LockLiteralText.Read(context.literal()).Trim();
		return async (_, unlockerObj) => await LockQuestion.MayReadGrantsAsync(unlockerObj)
			&& (await unlockerObj.GrantsAsync(ExecutionBudget.CurrentToken)).HoldsRole(role);
	}

	public override LockPredicate VisitBitPermExpr(SharpMUSHBoolExpParser.BitPermExprContext context)
	{
		var scope = LockLiteralText.Read(context.literal()).Trim().ToLowerInvariant();
		return async (_, unlockerObj) => await LockQuestion.MayReadGrantsAsync(unlockerObj)
			&& (await unlockerObj.GrantsAsync(ExecutionBudget.CurrentToken)).Has(scope);
	}

	public override LockPredicate VisitBitTypeExpr(SharpMUSHBoolExpParser.BitTypeExprContext context)
	{
		var typeText = context.objectType().GetText().ToUpper().Trim();

		if (typeText != "PLAYER" && typeText != "THING" && typeText != "EXIT" && typeText != "ROOM")
		{
			return False;
		}

		return (_, unlockerObj) => ValueTask.FromResult(unlockerObj.Object().Type == typeText);
	}

	public override LockPredicate VisitChannelExpr(SharpMUSHBoolExpParser.ChannelExprContext context)
	{
		var channel = LockLiteralText.Read(context.literal());

		// Channel locks check if the unlocker is a member of the specified channel
		// This checks if the unlocker (or their owner if they're an object) is on the channel;
		// if the channel doesn't exist or any error occurs, the lock fails
		return DeniedOnFault(async (_, unlockerObj)
			=> await med.Send(new IsOnChannelQuery(unlockerObj, channel), ExecutionBudget.CurrentToken));
	}

	public override LockPredicate VisitDbRefListExpr(SharpMUSHBoolExpParser.DbRefListExprContext context)
	{
		var attrName = LockLiteralText.Read(context.literal());

		// DBRef list locks check if the unlocker's dbref is in a space-separated list stored in an attribute
		return async (gatedObj, unlockerObj) =>
		{
			var attrResult = await Read(() => services.GetAttributeAsync(gatedObj, gatedObj, attrName,
				IAttributeService.AttributeMode.Execute, true));

			if (attrResult is not SharpAttribute[] { Length: > 0 } attributes)
				return false;

			var listValue = attributes.Last().Value.ToPlainText();
			var dbrefs = listValue.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			var unlockerDbRef = unlockerObj.Object().DBRef;

			foreach (var dbrefStr in dbrefs)
			{
				if (HelperFunctions.ParseDbRef(dbrefStr) is DBRef lockDbRef && ListedEntryNames(lockDbRef, unlockerDbRef))
					return true;
			}

			return false;
		};
	}

	private static bool ListedEntryNames(DBRef listed, DBRef unlocker)
		=> listed.CreationMilliseconds.HasValue
			// If lock specifies creation time (objid format), both number and timestamp must match
			// This prevents locks from matching recycled dbrefs after objects are destroyed
			? listed.Number == unlocker.Number && listed.CreationMilliseconds == unlocker.CreationMilliseconds
			// If lock doesn't specify creation time (bare dbref), only match number for backward compatibility
			: listed.Number == unlocker.Number;

	public override LockPredicate VisitIpExpr(SharpMUSHBoolExpParser.IpExprContext context)
		=> ConnectionAttributeMatch("LASTIP", LockLiteralText.Read(context.literal()));

	public override LockPredicate VisitHostNameExpr(SharpMUSHBoolExpParser.HostNameExprContext context)
		=> ConnectionAttributeMatch("LASTSITE", LockLiteralText.Read(context.literal()));

	/// <summary>
	/// IP and hostname locks are the same key with a different attribute: read
	/// <paramref name="attributeName"/> off the unlocker's owner and wildcard-match it.
	/// </summary>
	private LockPredicate ConnectionAttributeMatch(string attributeName, string pattern)
		=> DeniedOnFault(async (_, unlockerObj) =>
		{
			var owner = await unlockerObj.Object().Owner.WithCancellation(ExecutionBudget.CurrentToken);

			var attrResult = await Read(() => services.GetAttributeAsync(owner, owner, attributeName,
				IAttributeService.AttributeMode.Execute, true));

			if (attrResult is not SharpAttribute[] { Length: > 0 } attributes)
				return false;

			var actual = attributes.Last().Value.ToPlainText();

			return SoftcodeRegex.IsMatch(SoftcodeRegex.Wildcard(pattern), actual);
		});

	public override LockPredicate VisitNameExpr(SharpMUSHBoolExpParser.NameExprContext context)
	{
		var pattern = LockLiteralText.Read(context.literal());
		return (_, unlockerObj) => ValueTask.FromResult(MatchesName(unlockerObj, pattern));
	}

	public override LockPredicate VisitExactObjectExpr(SharpMUSHBoolExpParser.ExactObjectExprContext context)
		=> BuildObjectPredicate(LockLiteralText.ReadOperand(context.objectOperand()), allowCarry: false);

	public override LockPredicate VisitDefaultExpr(SharpMUSHBoolExpParser.DefaultExprContext context)
		=> BuildObjectPredicate(context.@string().GetText(), allowCarry: true);

	/// <summary>
	/// PennMUSH <c>member(thing, Contents(container))</c>, asked of the one object rather than by reading
	/// the container's whole inventory. A container's contents are exactly the objects whose location
	/// edge names it, rooms excepted (a room's location edge is its drop-to): <c>GetContentRefsAsync</c>
	/// reads <c>Location.Reverse</c> and drops rooms. So the key is carried exactly when it exists, is the
	/// object the reference names (an objid's stamp must agree, as <see cref="DBRef.Matches"/> asks), is
	/// not a room, and its location is the container — an exit's location being its source room, which is
	/// where a room's contents list it too.
	/// </summary>
	private async ValueTask<bool> CarriesAsync(AnySharpObject container, DBRef key)
	{
		if (await med.Send(new GetObjectNodeQuery(key), ExecutionBudget.CurrentToken) is not AnySharpObject found
				|| !found.Object().DBRef.Matches(key)
				|| found.AsOptionalContent is not AnySharpContent content)
		{
			return false;
		}

		var location = await content.Location();
		return location.Object().Key == container.Object().Key;
	}

	private LockPredicate BuildObjectPredicate(string target, bool allowCarry)
	{
		// Read as a DBRef (both #123 and #123:timestamp formats) when the lock was compiled.
		// Name-based targets should have been resolved to dbrefs at @lock time
		// by the normalization visitor. If we reach here with a non-dbref value,
		// the lock was set without name resolution (e.g. programmatically) —
		// treat as no match, matching PennMUSH behavior.
		if (ParsedAtCompileTime(target) is not { } lockDbRef)
			return False;

		// Check if unlocker CARRIES the target (PennMUSH: member(arg, Contents(player)))
		var carries = DeniedOnFault(async (_, unlockerObj)
			=> unlockerObj.IsContainer && await CarriesAsync(unlockerObj, lockDbRef));

		// Ordinary keys allow identity or direct carry; explicit exact keys allow identity only.
		return (gatedObj, unlockerObj) =>
		{
			if (unlockerObj.Object().DBRef.Matches(lockDbRef))
				return TrueResult;

			return allowCarry ? carries(gatedObj, unlockerObj) : FalseResult;
		};
	}

	public override LockPredicate VisitAttributeExpr(SharpMUSHBoolExpParser.AttributeExprContext context)
	{
		var attrName = LockLiteralText.ReadAttributeName(context.@string());
		var expectedValue = LockLiteralText.Read(context.literal());

		// PennMUSH's OP_TATR: Can_Read_Attr(target, player, a). The locked object reads the attribute, so a lock tells its
		// author nothing they could not read.
		return async (gatedObj, unlockerObj) =>
		{
			var attrResult = await Read(() => services.GetAttributeAsync(gatedObj, unlockerObj, attrName,
				IAttributeService.AttributeMode.Read, true));

			if (attrResult is not SharpAttribute[] { Length: > 0 } attributes)
				return false;

			var actualValue = attributes.Last().Value.ToPlainText();

			if (expectedValue.StartsWith('>'))
			{
				return string.Compare(actualValue, expectedValue[1..], StringComparison.OrdinalIgnoreCase) > 0;
			}

			if (expectedValue.StartsWith('<'))
			{
				return string.Compare(actualValue, expectedValue[1..], StringComparison.OrdinalIgnoreCase) < 0;
			}

			if (expectedValue.Contains('*') || expectedValue.Contains('?') || expectedValue.Contains('\\'))
			{
				return SoftcodeRegex.IsMatch(SoftcodeRegex.Wildcard(expectedValue), actualValue);
			}

			return actualValue.Equals(expectedValue, StringComparison.OrdinalIgnoreCase);
		};
	}

	public override LockPredicate VisitEvaluationExpr(SharpMUSHBoolExpParser.EvaluationExprContext context)
	{
		var attrName = LockLiteralText.ReadAttributeName(context.@string());
		var expected = LockLiteralText.Read(context.literal());

		// PennMUSH eval lock (ATTR/pattern): evaluate the attribute on the gated object
		// as MUSHcode with the unlocker as enactor (%#), then compare result to pattern.
		return async (gatedObj, unlockerObj) =>
		{
			var evalResult = await services.EvaluateAttributeAsync(gatedObj, unlockerObj, attrName);

			return evalResult switch
			{
				// Compare with expected value (case-insensitive, per PennMUSH strcasecmp)
				string value => value.Equals(expected, StringComparison.OrdinalIgnoreCase),
				// An evaluation that could not run denies, deliberately and in one place. PennMUSH's
				// check_attrib_lock() (src/boolexp.c) returns 0 for every way the evaluation can fail —
				// no attribute name, no comparison string, no such attribute — and pennlock.hlp says of a
				// permission failure inside the eval that "the person will automatically fail to pass the
				// lock". A lock that cannot be evaluated is a lock that has not been passed.
				LockEvaluationFailure => false
			};
		};
	}

	public override LockPredicate VisitIndirectExpr(SharpMUSHBoolExpParser.IndirectExprContext context)
	{
		var target = LockLiteralText.ReadOperand(context.objectOperand());
		var lockType = context.@string()?.GetText() ?? "Basic"; // Default to Basic lock if not specified
		var targetDbRef = ParsedAtCompileTime(target);

		// Indirect locks check another object's lock
		// @object means check the Basic lock on object
		// @object/lockname means check the specific lock on object
		// If target is a DBRef or objid like "#123" or "#123:timestamp", resolve it
		if (!targetDbRef.HasValue)
			return False;

		return DeniedOnFault(async (_, unlockerObj) =>
		{
			// Validates creation timestamp if objid format
			if (await med.Send(new GetObjectNodeQuery(targetDbRef.Value), ExecutionBudget.CurrentToken)
					is not AnySharpObject targetObject)
				return false;

			return await services.EvaluateLockType(lockType, targetObject, unlockerObj);
		});
	}

	public override LockPredicate VisitString(SharpMUSHBoolExpParser.StringContext context) =>
		throw new ArgumentException("Parser should never reach here.");
}
