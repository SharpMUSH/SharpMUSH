using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Library.Utilities;
using MoreLinq;
using SharpMUSH.Implementation.Common;
using SharpMUSH.Implementation.Dice;
using SharpMUSH.Implementation.Definitions;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.ParserInterfaces;
using System.Collections.Frozen;
using System.Reflection;
using SharpMUSH.Library.Services;
using System.Globalization;
using static SharpMUSH.Library.Services.Interfaces.LocateFlags;
using SharpMUSH.Library.Markup;
using DotNext.Collections.Generic;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Implementation.Functions;

public partial class Functions
{
	// add() and mul() take one argument as TinyMUX's do (add(5) is 5); PennMUSH refuses it, so this
	// replaces only an error; add() itself stays PennMUSH's error. sub() stays at two, as in both.
	[SharpFunction(Name = "add", MinArgs = 1, EmptyCallMinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number..."])]
	public ValueTask<CallState> Add(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.AggregateDecimals(parser, (acc, sub) => acc + sub);

	[SharpFunction(Name = "sub", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number..."])]
	public ValueTask<CallState> Sub(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.AggregateDecimals(parser, (acc, sub) => acc - sub);

	[SharpFunction(Name = "mul", MinArgs = 1, EmptyCallMinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number..."])]
	public ValueTask<CallState> Mul(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.AggregateDecimals(parser, (acc, sub) => acc * sub);

	[SharpFunction(Name = "div", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.IntegersOnly, ParameterNames = ["dividend", "divisor..."])]
	public ValueTask<CallState> Div(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ValueTask.FromResult(AggregateIntegerDivision(parser,
			Operands(parser.CurrentState.ArgumentsOrdered), (acc, sub) => acc / sub, DivisionOverflows));

	[SharpFunction(Name = "fdiv", MinArgs = 2, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["dividend", "divisor..."])]
	public ValueTask<CallState> FDiv(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		parser.CurrentState.ArgumentsOrdered.Skip(1).Any(x
				=> NumericEvaluation.For(parser).TryDecimal(x.Value.Message.ToPlainText(), out var num) && num == 0)
			? ValueTask.FromResult(new CallState(ErrorMessages.Returns.DivisionByZero))
			: ArgHelpers.AggregateDecimals(parser, (acc, sub) => acc / sub);

	[SharpFunction(Name = "floordiv", MinArgs = 2, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.IntegersOnly, ParameterNames = ["dividend", "divisor..."])]
	public ValueTask<CallState> FloorDiv(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ValueTask.FromResult(AggregateIntegerDivision(parser,
			Operands(parser.CurrentState.ArgumentsOrdered), FloorDivide, DivisionOverflows));

	/// <summary>
	/// long.MinValue / -1 has no representable result. PennMUSH's div() reports this as a domain
	/// error; its floordiv() tests against INT_MIN rather than INT64_MIN and dies on SIGFPE instead,
	/// so both report the domain error here.
	/// </summary>
	private bool DivisionOverflows(long dividend, long divisor)
		=> dividend == long.MinValue && divisor == -1;

	/// <summary>
	/// Division rounded towards negative infinity, which is what floordiv() means and what pairs
	/// with modulo(). C# rounds towards zero, so a negative quotient with a remainder loses one.
	/// </summary>
	private long FloorDivide(long dividend, long divisor)
	{
		var quotient = dividend / divisor;
		return dividend % divisor != 0 && (dividend < 0) != (divisor < 0)
			? quotient - 1
			: quotient;
	}

	/// <summary>
	/// The argument values as plain text, in argument order, ready for one of the integer folds.
	/// </summary>
	private IEnumerable<string> Operands(OrderedArguments args)
		=> args.Select(arg => arg.Value.Message.ToPlainText());

	/// <summary>
	/// Folds the operands as 64-bit signed integers, matching PennMUSH's IVAL. A zero divisor
	/// yields #-1 DIVISION BY ZERO, and any pair accepted by <paramref name="overflows"/> yields
	/// #-1 DOMAIN ERROR. The checks are pairwise, so an intermediate result that is representable
	/// keeps folding even when the first operand alone would overflow the final divisor.
	/// </summary>
	private CallState AggregateIntegerDivision(IMUSHCodeParser parser,
		IEnumerable<string> operands,
		Func<long, long, long> operation,
		Func<long, long, bool>? overflows = null)
	{
		var numbers = NumericEvaluation.For(parser);
		var values = new List<long>();

		foreach (var operand in operands)
		{
			if (!numbers.TryInt64(operand, out var value))
			{
				return ErrorMessages.Returns.Integers;
			}
			values.Add(value);
		}

		if (values.Count == 0)
		{
			return new CallState("0");
		}

		var result = values[0];
		foreach (var divisor in values.Skip(1))
		{
			if (divisor == 0)
			{
				return ErrorMessages.Returns.DivisionByZero;
			}

			if (overflows is not null && overflows(result, divisor))
			{
				return ErrorMessages.Returns.DomainError;
			}

			result = operation(result, divisor);
		}

		return result.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// PennMUSH's floor-mod. It is written as a sign normalisation rather than the usual
	/// ((a % b) + b) % b because that form overflows whenever the remainder and the divisor share
	/// a sign -- modulo(5,9223372036854775807) would answer -9223372036854775804 instead of 5.
	/// Adding the divisor only when the signs differ cannot overflow.
	/// PennMUSH negates the dividend instead, which overflows at long.MinValue: it answers 2 for
	/// modulo(-9223372036854775808,3) where the floor-mod is 1.
	/// </summary>
	private long FloorMod(long dividend, long divisor)
	{
		// long.MinValue % -1 traps, and every dividend leaves 0 under a divisor of -1.
		if (divisor == -1)
		{
			return 0;
		}

		var remainder = dividend % divisor;
		return remainder != 0 && (remainder < 0) != (divisor < 0)
			? remainder + divisor
			: remainder;
	}

	/// <inheritdoc cref="FloorMod"/>
	private long TruncatedRemainder(long dividend, long divisor)
		=> divisor == -1 ? 0 : dividend % divisor;

	/// <summary>
	/// decimal-to-integer conversions are always checked, so a bare cast throws OverflowException
	/// for anything outside the long range. PennMUSH saturates instead -- its 32-bit trunc() answers
	/// 2147483647 for trunc(100000000000000000000) -- so this saturates at the 64-bit bounds.
	/// </summary>
	[SharpFunction(Name = "max", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number..."])]
	public ValueTask<CallState> Max(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.AggregateDecimals(parser, Math.Max);

	[SharpFunction(Name = "min", MinArgs = 1, MaxArgs = int.MaxValue, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number..."])]
	public ValueTask<CallState> Min(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.AggregateDecimals(parser, Math.Min);

	[SharpFunction(Name = "abs", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Abs(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ArgHelpers.EvaluateDecimal(parser, Math.Abs);

	[SharpFunction(Name = "bound", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["value", "min", "max"])]
	public ValueTask<CallState> Bound(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDecimal(args["0"].Message.ToPlainText(), out var value) ||
				!numbers.TryDecimal(args["1"].Message.ToPlainText(), out var min))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		if (args.Count == 2)
		{
			return ValueTask.FromResult<CallState>(Math.Max(value, min));
		}

		if (!numbers.TryDecimal(args["2"].Message.ToPlainText(), out var max))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		return ValueTask.FromResult<CallState>(Math.Clamp(value, min, max));
	}

	[SharpFunction(Name = "dec", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number"])]
	public ValueTask<CallState> Dec(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> AdjustCounter(parser, -1);

	[SharpFunction(Name = "decode64", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["encoded-string"])]
	public ValueTask<CallState> Decode64(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var input = parser.CurrentState.ArgumentList[0].Message;
		var inputText = (input ?? MarkupText.Empty).ToPlainText();

		try
		{
			var bytes = Convert.FromBase64String(inputText);
			var decoded = System.Text.Encoding.UTF8.GetString(bytes);
			return ValueTask.FromResult<CallState>(decoded);
		}
		catch (FormatException)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.InvalidBase64String);
		}
	}

	[SharpFunction(Name = "decrypt", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["string", "password", "encoded"])]
	public ValueTask<CallState> Decrypt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var encrypted = args["0"].Message.ToPlainText();
		var password = args["1"].Message.ToPlainText();
		var isEncoded = args.Count == 3 && args["2"].Message.ToPlainText() != "0";

		if (string.IsNullOrEmpty(password))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.PasswordRequired);
		}

		try
		{
			var encryptedBytes = isEncoded
				? Convert.FromBase64String(encrypted)
				: System.Text.Encoding.GetEncoding("ISO-8859-1").GetBytes(encrypted);

			var passwordBytes = System.Text.Encoding.UTF8.GetBytes(password);
			var decrypted = new byte[encryptedBytes.Length];

			for (int i = 0; i < encryptedBytes.Length; i++)
			{
				decrypted[i] = (byte)(encryptedBytes[i] ^ passwordBytes[i % passwordBytes.Length]);
			}

			return ValueTask.FromResult<CallState>(System.Text.Encoding.UTF8.GetString(decrypted));
		}
		catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.DecryptionError);
		}
	}

	[SharpFunction(Name = "dist2d", MinArgs = 4, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["x1", "y1", "x2", "y2"])]
	public ValueTask<CallState> Distance2d(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var x1) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var y1) ||
				!numbers.TryDouble(args["2"].Message.ToPlainText(), out var x2) ||
				!numbers.TryDouble(args["3"].Message.ToPlainText(), out var y2))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		var distance = Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2));
		return ValueTask.FromResult<CallState>(distance);
	}

	[SharpFunction(Name = "dist3d", MinArgs = 6, MaxArgs = 6, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["x1", "y1", "z1", "x2", "y2", "z2"])]
	public ValueTask<CallState> Distance3d(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var x1) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var y1) ||
				!numbers.TryDouble(args["2"].Message.ToPlainText(), out var z1) ||
				!numbers.TryDouble(args["3"].Message.ToPlainText(), out var x2) ||
				!numbers.TryDouble(args["4"].Message.ToPlainText(), out var y2) ||
				!numbers.TryDouble(args["5"].Message.ToPlainText(), out var z2))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		var distance = Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2) + Math.Pow(z2 - z1, 2));
		return ValueTask.FromResult<CallState>(distance);
	}

	[SharpFunction(Name = "encode64", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular, ParameterNames = ["string"])]
	public ValueTask<CallState> Encode64(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var input = parser.CurrentState.ArgumentList[0].Message;
		var inputText = (input ?? MarkupText.Empty).ToPlainText();
		var bytes = System.Text.Encoding.UTF8.GetBytes(inputText);
		var encoded = Convert.ToBase64String(bytes);
		return ValueTask.FromResult<CallState>(encoded);
	}

	[SharpFunction(Name = "encrypt", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular, ParameterNames = ["string", "password", "encode"])]
	public ValueTask<CallState> Encrypt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;
		var plaintext = args["0"].Message.ToPlainText();
		var password = args["1"].Message.ToPlainText();
		var shouldEncode = args.Count == 3 && args["2"].Message.ToPlainText() != "0";

		if (string.IsNullOrEmpty(password))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.PasswordRequired);
		}

		var plaintextBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
		var passwordBytes = System.Text.Encoding.UTF8.GetBytes(password);
		var encrypted = new byte[plaintextBytes.Length];

		for (int i = 0; i < plaintextBytes.Length; i++)
		{
			encrypted[i] = (byte)(plaintextBytes[i] ^ passwordBytes[i % passwordBytes.Length]);
		}

		var result = shouldEncode
			? Convert.ToBase64String(encrypted)
			: System.Text.Encoding.GetEncoding("ISO-8859-1").GetString(encrypted);

		return ValueTask.FromResult<CallState>(result);
	}

	/// <summary>
	/// The exact rational of <c>&lt;number&gt;</c>, reduced; with <c>&lt;whole&gt;</c> set, the whole
	/// part and then the rational of what is left.
	/// </summary>
	/// <remarks>
	/// <para>Every number this can be handed is a decimal literal, so it <em>has</em> an exact
	/// rational — <c>p / 10^scale</c>, straight off <see cref="decimal.GetBits(decimal, Span{int})"/>
	/// — and reducing it is the most accurate answer there is. PennMUSH instead walks the convergents
	/// of a continued fraction and stops at the first within a fixed 1e-10 relative error
	/// (<c>frac</c>, <c>src/funmath.c:1350-1359</c>), which its help states outright: "dividing the
	/// numerator by the denominator of the results will not always return the original
	/// &lt;number&gt;, but something close to it". Where PennMUSH's answer is exact this agrees with
	/// it; where PennMUSH settles for close enough it does not, and
	/// <c>pennmush-compatibility.md</c> records the difference.</para>
	///
	/// <para>The arithmetic is <see cref="Int128"/> because a <see cref="decimal"/>'s mantissa is 96
	/// bits and its denominator can be 10^28; both fit, so no input needs approximating and nothing
	/// saturates. The previous implementation searched convergents under a denominator cap of
	/// 1000000 and was wrong three separate ways: it returned the convergent <em>before</em> the one
	/// that overran the cap, so <c>fraction(0.3333334)</c> answered <c>1/3</c>; it discarded
	/// anything below 1e-6 as no fraction at all; and it folded a positive fractional part into a
	/// negative whole part, so <c>fraction(-2.75)</c> answered <c>-5/4</c> — not a different
	/// spelling of -2.75 but a different number.</para>
	/// </remarks>
	[SharpFunction(Name = "fraction", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "whole"])]
	public ValueTask<CallState> Fraction(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDecimal(args["0"].Message.ToPlainText(), out var value))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		var showWhole = false;
		if (args.Count == 2)
		{
			if (!numbers.TryInt32(args["1"].Message.ToPlainText(), out var wholeFlag))
			{
				return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
			}
			showWhole = wholeFlag != 0;
		}

		if (value == 0m)
		{
			return ValueTask.FromResult<CallState>("0");
		}

		// The sign is carried separately and the rest of the work is done on the magnitude, the way
		// fun_fraction does it (src/funmath.c:1377-1383). Reuniting them at the end is what keeps
		// the whole part and the fractional part pointing the same way.
		var sign = value < 0m ? "-" : string.Empty;
		var magnitude = Math.Abs(value);
		var whole = showWhole ? decimal.Truncate(magnitude) : 0m;
		var (numerator, denominator) = ExactRational(magnitude - whole);

		// A denominator of 1 leaves nothing to write as a fraction; PennMUSH prints the whole part
		// alone when it has one, and the numerator otherwise (:1392-1396).
		var body = (Whole: whole != 0m, Integral: denominator == Int128.One) switch
		{
			(true, true) => whole.ToString(CultureInfo.InvariantCulture),
			(true, false) => $"{whole.ToString(CultureInfo.InvariantCulture)} {numerator.ToString(CultureInfo.InvariantCulture)}/{denominator.ToString(CultureInfo.InvariantCulture)}",
			(false, true) => numerator.ToString(CultureInfo.InvariantCulture),
			(false, false) => $"{numerator.ToString(CultureInfo.InvariantCulture)}/{denominator.ToString(CultureInfo.InvariantCulture)}"
		};

		return ValueTask.FromResult<CallState>(sign + body);
	}

	/// <summary>
	/// The exact reduced rational of a non-negative <see cref="decimal"/>, which is by construction
	/// its 96-bit mantissa over ten raised to its scale.
	/// </summary>
	private static (Int128 Numerator, Int128 Denominator) ExactRational(decimal value)
	{
		Span<int> bits = stackalloc int[4];
		decimal.GetBits(value, bits);

		var mantissa = ((Int128)(uint)bits[2] << 64) | ((Int128)(uint)bits[1] << 32) | (Int128)(uint)bits[0];
		var scale = (bits[3] >> 16) & 0xFF;

		var denominator = Int128.One;
		for (var power = 0; power < scale; power++)
		{
			denominator *= 10;
		}

		var divisor = GreatestCommonDivisor(mantissa, denominator);

		return (mantissa / divisor, denominator / divisor);
	}

	/// <summary>Euclid, with <c>gcd(0, d) == d</c> so a zero numerator reduces to <c>0/1</c>.</summary>
	private static Int128 GreatestCommonDivisor(Int128 left, Int128 right)
	{
		while (right != Int128.Zero)
		{
			(left, right) = (right, left % right);
		}

		return left;
	}

	[SharpFunction(Name = "inc", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["integer"])]
	public ValueTask<CallState> Inc(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> AdjustCounter(parser, 1);

	private static ValueTask<CallState> AdjustCounter(IMUSHCodeParser parser, int delta)
	{
		var numbers = NumericEvaluation.For(parser);
		var text = parser.CurrentState.ArgumentsOrdered["0"].Message.ToPlainText();
		const NumberStyles integer = NumberStyles.AllowLeadingWhite | NumberStyles.AllowLeadingSign;
		if (!long.TryParse(text, integer, CultureInfo.InvariantCulture, out var value))
		{
			if (text.Length == 0 || !char.IsAsciiDigit(text[^1]))
				return ValueTask.FromResult<CallState>(numbers.NullEqualsZero
					? text + delta.ToString(CultureInfo.InvariantCulture) : ErrorMessages.Returns.ArgMustEndInInteger);
			var start = text.Length - 1;
			while (start > 0 && char.IsAsciiDigit(text[start - 1])) start--;
			if (start > 0 && text[start - 1] == '-') start--;
			if (!long.TryParse(text.AsSpan(start), integer, CultureInfo.InvariantCulture, out value))
				return ValueTask.FromResult<CallState>(ErrorMessages.Returns.OutOfRange);
			text = text[..start];
		}
		else text = "";
		try { return ValueTask.FromResult<CallState>(text + checked(value + delta).ToString(CultureInfo.InvariantCulture)); }
		catch (OverflowException) { return ValueTask.FromResult<CallState>(ErrorMessages.Returns.OutOfRange); }
	}

	/// <summary>
	/// PennMUSH's lmath() operators, each the routine its scalar function runs: fun_add is
	/// math_add, and lmath looks the same math_add up by name (src/funmath.c fun_lmath,
	/// src/lmathtab.gperf). So lmath(op, list) is op() over the list's items, and the two cannot
	/// drift. Names match case-insensitively, as the gperf table's %ignore-case does.
	/// </summary>
	private static readonly FrozenDictionary<string, LMathOperation> LMathOperations =
		new Dictionary<string, LMathOperation>(StringComparer.OrdinalIgnoreCase)
		{
			["add"] = LMathOperation.Of(nameof(Add)),
			["sub"] = LMathOperation.Of(nameof(Sub)),
			["mul"] = LMathOperation.Of(nameof(Mul)),
			["div"] = LMathOperation.Of(nameof(Div)),
			["floordiv"] = LMathOperation.Of(nameof(FloorDiv)),
			["mod"] = LMathOperation.Of(nameof(Modulo)),
			["modulo"] = LMathOperation.Of(nameof(Modulo)),
			["modulus"] = LMathOperation.Of(nameof(Modulo)),
			["remainder"] = LMathOperation.Of(nameof(Remainder)),
			["min"] = LMathOperation.Of(nameof(Min)),
			["max"] = LMathOperation.Of(nameof(Max)),
			["and"] = LMathOperation.Of(nameof(And)),
			["nand"] = LMathOperation.Of(nameof(NegativeAnd)),
			["or"] = LMathOperation.Of(nameof(Or)),
			["nor"] = LMathOperation.Of(nameof(Nor)),
			["xor"] = LMathOperation.Of(nameof(Xor)),
			["band"] = LMathOperation.Of(nameof(BAnd)),
			["bor"] = LMathOperation.Of(nameof(Bor)),
			["bxor"] = LMathOperation.Of(nameof(BXor)),
			["fdiv"] = LMathOperation.Of(nameof(FDiv)),
			["mean"] = LMathOperation.Of(nameof(Mean)),
			["median"] = LMathOperation.Of(nameof(Median)),
			["stddev"] = LMathOperation.Of(nameof(StdDev)),
			["dist2d"] = LMathOperation.Of(nameof(Distance2d)),
			["dist3d"] = LMathOperation.Of(nameof(Distance3d)),
			["lt"] = LMathOperation.Comparison(nameof(LessThan)),
			["lte"] = LMathOperation.Comparison(nameof(LessThanOrEquals)),
			["gt"] = LMathOperation.Comparison(nameof(GreaterThan)),
			["gte"] = LMathOperation.Comparison(nameof(GreaterThanOrEquals)),
			["eq"] = LMathOperation.Comparison(nameof(ExactEquals)),
			["neq"] = LMathOperation.Comparison(nameof(Neq)),
		}.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

	/// <summary>A scalar math function, reached from lmath() without going through the parser.</summary>
	/// <remarks>
	/// <see cref="IsComparison"/> marks the operators PennMUSH runs through lmathcomp, which
	/// refuses a list of fewer than two numbers.
	/// </remarks>
	private sealed record LMathOperation(
		SharpFunctionAttribute Attribute,
		Func<Functions, IMUSHCodeParser, SharpFunctionAttribute, ValueTask<CallState>> Invoke,
		bool IsComparison)
	{
		public static LMathOperation Of(string method) => Create(method, false);

		public static LMathOperation Comparison(string method) => Create(method, true);

		private static LMathOperation Create(string method, bool isComparison)
		{
			var info = typeof(Functions).GetMethod(method)!;
			return new LMathOperation(info.GetCustomAttribute<SharpFunctionAttribute>()!,
				info.CreateDelegate<Func<Functions, IMUSHCodeParser, SharpFunctionAttribute, ValueTask<CallState>>>(),
				isComparison);
		}
	}

	[SharpFunction(Name = "lmath", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["op", "list", "delim"])]
	public async ValueTask<CallState> LMath(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentsOrdered;

		var delimiter = args.Count == 3 ? args["2"].Message : MarkupText.Space;
		var list = MushText.SplitList(delimiter, args["1"].Message);

		if (!LMathOperations.TryGetValue(args["0"].Message.ToPlainText(), out var operation))
		{
			return ErrorMessages.Returns.UnknownOperation;
		}

		return await ApplyLMathAsync(parser, operation, list);
	}

	/// <summary>One lmath() operation applied to a list of numbers already split out.</summary>
	private async ValueTask<CallState> ApplyLMathAsync(IMUSHCodeParser parser, LMathOperation operation, MString[] list)
	{
		// lmath() skips the function table's arity check, so each PennMUSH routine answers a list
		// of the wrong length itself; the scalar functions here leave that to the dispatcher.
		var attribute = operation.Attribute;
		if (operation.IsComparison && list.Length < 2)
		{
			return ErrorMessages.Returns.ComparisonRequiresTwoNumbers;
		}

		if (attribute.MinArgs == attribute.MaxArgs && list.Length != attribute.MinArgs)
		{
			return string.Format(ErrorMessages.Returns.ExpectsExactArguments,
				attribute.Name.ToUpperInvariant(), attribute.MinArgs);
		}

		var operands = parser.Push(parser.CurrentState with
		{
			ArgumentList = ArgumentList.Of(list.Select(item => new CallState(item)).ToArray())
		});

		return FunctionDispatcher.ValidateNumericArguments(attribute, operands.CurrentState.ArgumentsOrdered.Values, operands)
			is { } error
			? error
			: await operation.Invoke(this, operands, attribute);
	}

	[SharpFunction(Name = "lnum", MinArgs = 0, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["start", "end", "separator", "step"])]
	public async ValueTask<CallState> LNum(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await Task.CompletedTask;
		var args = parser.CurrentState.ArgumentsOrdered;

		var arg0Text = args.Count == 0 ? string.Empty : args["0"].Message.ToPlainText();

		// lnum() is an empty list in TinyMUX; PennMUSH refuses it, so this replaces only an error.
		if (args.Count <= 1 && arg0Text.Length == 0)
		{
			return new CallState(MarkupText.Empty);
		}

		// Single arg: lnum(count) -> 0..count-1, count must be integer-like
		if (args.Count == 1)
		{
			if (!numbers.TryDouble(arg0Text, out var count) || double.IsNaN(count) || double.IsInfinity(count))
			{
				return new CallState(ErrorMessages.Returns.Integer);
			}
			var intCount = (int)count;
			if (intCount < 0) return new CallState(ErrorMessages.Returns.Integer);
			return JoinNumbers(parser, MarkupText.Space, Enumerable.Range(0, intCount).Select(number => number.ToString(CultureInfo.InvariantCulture)));
		}

		// Multi-arg: lnum(start, end[, sep[, step]])
		if (!numbers.TryDouble(arg0Text, out var start) || double.IsNaN(start) || double.IsInfinity(start))
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		var arg1Text = args["1"].Message.ToPlainText();
		if (!numbers.TryDouble(arg1Text, out var end) || double.IsNaN(end) || double.IsInfinity(end))
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		var delim = ArgHelpers.NoParseDefaultNoParseArgument(args, 2, MarkupText.Space);

		var stepText = ArgHelpers.NoParseDefaultNoParseArgument(args, 3, "1").ToPlainText();
		if (!numbers.TryDouble(stepText, out var step) || double.IsNaN(step) || double.IsInfinity(step) || Math.Abs(step) < 1e-12)
		{
			return new CallState(ErrorMessages.Returns.Integer);
		}

		// The endpoints determine direction; the supplied step is a magnitude (PennMUSH).
		step = start > end ? -Math.Abs(step) : Math.Abs(step);

		var useIntegers = Math.Abs(start - Math.Floor(start)) < 1e-10
			&& Math.Abs(end - Math.Floor(end)) < 1e-10
			&& Math.Abs(step - Math.Floor(step)) < 1e-10;

		return JoinNumbers(parser, delim, Range(start, end, step)
			.Select(i => useIntegers ? ((long)Math.Round(i)).ToString(CultureInfo.InvariantCulture) : MushNumber.Unparse(i)));

		static IEnumerable<double> Range(double start, double end, double step)
		{
			if (step > 0)
			{
				for (var i = start; i <= end + step * 0.0001; i += step)
				{
					if (i > end + step * 0.5) yield break;
					yield return i;
				}
			}
			else
			{
				for (var i = start; i >= end + step * 0.0001; i += step)
				{
					if (i < end + step * 0.5) yield break;
					yield return i;
				}
			}
		}
	}

	/// <summary>
	/// lnum()'s numbers joined by <paramref name="delimiter"/>, refused as soon as they would pass the output
	/// limit, so a huge range is never built in memory.
	/// </summary>
	private static CallState JoinNumbers(IMUSHCodeParser parser, MString delimiter, IEnumerable<string> numbers)
	{
		var results = new List<string>();
		var length = 0L;
		foreach (var number in numbers)
		{
			length += number.Length + (results.Count > 0 ? delimiter.Length : 0);
			if (FunctionLimits.ExceedsOutput(parser.CurrentState, length)) return FunctionLimits.RejectOutput(parser.CurrentState);
			results.Add(number);
		}

		return new CallState(MarkupText.Join(delimiter, results.Select(MarkupText.Plain)));
	}


	/// <summary>
	/// The arguments of <c>mean()</c>, <c>median()</c> and <c>stddev()</c> as numbers, or null if any
	/// is not one (PennMUSH's <c>math_mean</c>/<c>math_median</c>/<c>math_stddev</c> all start with
	/// the same <c>is_number</c> check and answer <c>#-1 ARGUMENTS MUST BE NUMBERS</c>).
	/// </summary>
	private static List<double>? NumberArguments(IMUSHCodeParser parser)
	{
		var numbers = NumericEvaluation.For(parser);
		var values = new List<double>();

		foreach (var arg in parser.CurrentState.ArgumentsOrdered)
		{
			if (!numbers.TryDouble(arg.Value.Message.ToPlainText(), out var value))
			{
				return null;
			}
			values.Add(value);
		}

		return values;
	}

	[SharpFunction(Name = "mean", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number..."])]
	public ValueTask<CallState> Mean(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (NumberArguments(parser) is not { } values)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		// Only lmath() can pass an empty list; PennMUSH's math_mean answers 0 for it.
		return ValueTask.FromResult<CallState>(values.Count == 0 ? 0 : values.Average());
	}

	[SharpFunction(Name = "median", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number..."])]
	public ValueTask<CallState> Median(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		if (NumberArguments(parser) is not { } values)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		if (values.Count == 0)
		{
			return ValueTask.FromResult<CallState>(0);
		}

		var sorted = values.OrderBy(x => x).ToList();
		var count = sorted.Count;

		if (count % 2 == 1)
		{
			return ValueTask.FromResult<CallState>(sorted[count / 2]);
		}
		else
		{
			var median = (sorted[count / 2 - 1] + sorted[count / 2]) / 2.0;
			return ValueTask.FromResult<CallState>(median);
		}
	}

	[SharpFunction(Name = "modulo", MinArgs = 2, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.IntegersOnly, ParameterNames = ["dividend", "divisor..."])]
	public ValueTask<CallState> Modulo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult(AggregateIntegerDivision(parser,
			Operands(parser.CurrentState.ArgumentsOrdered), FloorMod));

	[SharpFunction(Name = "remainder", MinArgs = 2, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.IntegersOnly, ParameterNames = ["dividend", "divisor..."])]
	public ValueTask<CallState> Remainder(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult(AggregateIntegerDivision(parser,
			Operands(parser.CurrentState.ArgumentsOrdered), TruncatedRemainder));

	[SharpFunction(Name = "root", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "n"])]
	public ValueTask<CallState> Root(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var value) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var root))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		// Handle negative base: odd integer roots of negatives are valid (e.g. root(-27,3) = -3)
		if (value < 0)
		{
			if (root == Math.Floor(root) && (int)root % 2 != 0)
			{
				var result = -Math.Pow(-value, 1.0 / root);
				return ValueTask.FromResult<CallState>(result);
			}

			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ImaginaryNumber));
		}

		var computed = Math.Pow(value, 1.0 / root);
		if (double.IsNaN(computed))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ImaginaryNumber));
		}

		return ValueTask.FromResult<CallState>(computed);
	}

	[SharpFunction(Name = "sign", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.DecimalsOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Sign(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ArgHelpers.EvaluateDecimalToInteger(parser, x => Math.Sign(x));

	/// <summary>
	/// PennMUSH's <c>fun_trunc</c> (<c>src/funmath.c</c>): <c>strtol</c> with no number check, so the
	/// leading integer of any text ("101dalmatians" is 101, text with none is 0). Out of range saturates.
	/// </summary>
	[SharpFunction(Name = "trunc", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number"])]
	public ValueTask<CallState> Truncate(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult<CallState>(LeadingInteger(parser.CurrentState.ArgumentList[0].Message.ToPlainText()));

	private static long LeadingInteger(string text)
	{
		var span = text.AsSpan().TrimStart(" \t\r\n\v\f");
		var negative = span is ['-', ..];
		if (span is ['-' or '+', ..]) span = span[1..];

		var digits = span.Length - span.TrimStart("0123456789").Length;
		if (digits == 0) return 0;

		return long.TryParse(span[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
			? negative ? -value : value
			: negative ? long.MinValue : long.MaxValue;
	}

	[SharpFunction(Name = "acos", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["cosine", "angle-type"])]
	public async ValueTask<CallState> ACos(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return InverseAngleTypeMath(angleType, angle, Math.Acos);
	}

	[SharpFunction(Name = "asin", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["sine", "angle-type"])]
	public async ValueTask<CallState> ASin(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return InverseAngleTypeMath(angleType, angle, Math.Asin);
	}

	[SharpFunction(Name = "atan", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["tangent", "angle-type"])]
	public async ValueTask<CallState> ATan(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return InverseAngleTypeMath(angleType, angle, Math.Atan);
	}

	[SharpFunction(Name = "atan2", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number1", "number2", "angle-type"])]
	public async ValueTask<CallState> ATan2(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var y) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var x))
		{
			return ErrorMessages.Returns.Numbers;
		}

		var angleType = args.Count == 3 ? args["2"].Message.ToPlainText() : null;

		return AngleTypeMath(angleType, Math.Atan2(y, x), angle => angle);
	}

	[SharpFunction(Name = "ceil", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.NumbersOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Ceil(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ArgHelpers.EvaluateDouble(parser, Math.Ceiling);

	[SharpFunction(Name = "cos", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["angle", "angle-type"])]
	public async ValueTask<CallState> Cos(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return AngleTypeMath(angleType, angle, Math.Cos);
	}

	[SharpFunction(Name = "ctu", MinArgs = 3, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["angle", "from", "to"])]
	public ValueTask<CallState> CTU(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var angle))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Number);
		}

		var from = args["1"].Message.ToPlainText().ToLower();
		var to = args["2"].Message.ToPlainText().ToLower();

		double radians = from switch
		{
			"r" => angle,
			"d" => angle * (Math.PI / 180.0),
			"g" => angle * (Math.PI / 200.0),
			_ => angle
		};

		double result = to switch
		{
			"r" => radians,
			"d" => radians * (180.0 / Math.PI),
			"g" => radians * (200.0 / Math.PI),
			_ => radians
		};

		return ValueTask.FromResult<CallState>(result);
	}

	[SharpFunction(Name = "e", MinArgs = 0, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number"])]
	public ValueTask<CallState> E(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var arguments = parser.CurrentState.ArgumentList;
		var arg1 = arguments.TryGetValue("0", out var value) ? value.Message.ToPlainText() : null;

		return ValueTask.FromResult<CallState>(new(numbers.TryDouble(string.IsNullOrEmpty(arg1) ? "1" : arg1, out var dec)
			? MushNumber.Unparse(Math.Exp(dec))
			: ErrorMessages.Returns.Number));
	}

	[SharpFunction(Name = "fmod", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "divisor"])]
	public ValueTask<CallState> FMod(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var arg0) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var arg1))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		if (arg1 == 0)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.DivisionByZero));
		}

		return ValueTask.FromResult<CallState>(arg0 % arg1);
	}

	[SharpFunction(Name = "floor", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.NumbersOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Floor(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ArgHelpers.EvaluateDouble(parser, Math.Floor);

	[SharpFunction(Name = "log", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "base"])]
	public ValueTask<CallState> Log(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var value))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		if (value < 0)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.OutOfRange);
		}

		if (args.Count == 1)
		{
			var result = Math.Log10(value);
			if (double.IsNegativeInfinity(result))
				return ValueTask.FromResult(new CallState("-inf"));
			return ValueTask.FromResult<CallState>(result);
		}

		var baseStr = args["1"].Message.ToPlainText().Trim();
		double baseNum;
		if (baseStr.Equals("e", StringComparison.OrdinalIgnoreCase))
		{
			baseNum = Math.E;
		}
		else if (!numbers.TryDouble(baseStr, out baseNum))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		var logResult = Math.Log(value, baseNum);
		if (double.IsNegativeInfinity(logResult))
			return ValueTask.FromResult(new CallState("-inf"));
		return ValueTask.FromResult<CallState>(logResult);
	}

	[SharpFunction(Name = "ln", MinArgs = 1, MaxArgs = 1,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.NumbersOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Ln(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;
		var text = args["0"].Message.ToPlainText();
		if (!numbers.TryDouble(text, out var value))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Number);
		}
		if (value < 0)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.OutOfRange);
		}
		var result = Math.Log(value);
		if (double.IsNegativeInfinity(result))
			return ValueTask.FromResult(new CallState("-inf"));
		return ValueTask.FromResult<CallState>(result);
	}

	[SharpFunction(Name = "pi", MinArgs = 0, MaxArgs = 0, Flags = FunctionFlags.Regular, ParameterNames = [])]
	public ValueTask<CallState> PI(IMUSHCodeParser parser, SharpFunctionAttribute _2) =>
		ValueTask.FromResult<CallState>(Math.PI);

	[SharpFunction(Name = "power", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "exponent"])]
	public ValueTask<CallState> Power(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var baseNum) ||
				!numbers.TryDouble(args["1"].Message.ToPlainText(), out var exponent))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		// fun_power answers OUT OF RANGE when pow() raises a floating-point exception: a pole (0 to a
		// negative power), an invalid result, overflow or underflow.
		var power = Math.Pow(baseNum, exponent);
		return ValueTask.FromResult<CallState>(!double.IsFinite(power) || double.IsSubnormal(power) || power == 0 && baseNum != 0
			? ErrorMessages.Returns.OutOfRange
			: power);
	}

	[SharpFunction(Name = "round", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number", "places", "pad"])]
	public ValueTask<CallState> Round(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;

		if (!numbers.TryDouble(args["0"].Message.ToPlainText(), out var value) ||
				!numbers.TryInt32(args["1"].Message.ToPlainText(), out var places))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		// fun_round takes an unsigned place count and caps it at FLOAT_PRECISION (src/funmath.c:898, 909).
		if (places < 0)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Integer);
		}

		var decimals = Math.Min(places, Configurable.FloatPrecision);
		var rounded = Math.Round(value, decimals);

		if (args.Count == 3)
		{
			if (!numbers.TryInt32(args["2"].Message.ToPlainText(), out var padZeros))
			{
				return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
			}

			if (padZeros != 0)
			{
				return ValueTask.FromResult<CallState>(rounded.ToString($"F{decimals}", CultureInfo.InvariantCulture));
			}
		}

		return ValueTask.FromResult<CallState>(rounded);
	}

	[SharpFunction(Name = "sin", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["angle", "angle-type"])]
	public async ValueTask<CallState> Sin(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return AngleTypeMath(angleType, angle, Math.Sin);
	}

	[SharpFunction(Name = "sqrt", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi | FunctionFlags.NumbersOnly, ParameterNames = ["number"])]
	public ValueTask<CallState> Sqrt(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var text = parser.CurrentState.ArgumentsOrdered["0"].Message.ToPlainText();
		if (!numbers.TryDouble(text, out var value))
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Number);
		}

		if (value < 0)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.ImaginaryNumber));
		}

		return ValueTask.FromResult<CallState>(Math.Sqrt(value));
	}

	[SharpFunction(Name = "stddev", MinArgs = 1, MaxArgs = int.MaxValue,
		Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["number..."])]
	public ValueTask<CallState> StdDev(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// math_stddev answers 0 for fewer than two values before it checks any is a number.
		if (parser.CurrentState.ArgumentsOrdered.Count <= 1)
		{
			return ValueTask.FromResult<CallState>(0);
		}

		if (NumberArguments(parser) is not { } values)
		{
			return ValueTask.FromResult<CallState>(ErrorMessages.Returns.Numbers);
		}

		var mean = values.Average();
		var sumOfSquaredDifferences = values.Select(val => Math.Pow(val - mean, 2)).Sum();
		// PennMUSH uses sample stddev (÷(n-1)), not population stddev (÷n)
		var variance = sumOfSquaredDifferences / (values.Count - 1);
		var stdDev = Math.Sqrt(variance);

		return ValueTask.FromResult<CallState>(stdDev);
	}

	[SharpFunction(Name = "tan", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["angle", "angle-type"])]
	public async ValueTask<CallState> Tan(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		await ValueTask.CompletedTask;
		var angleArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var angleType = parser.CurrentState.ArgumentList.TryGet(1, out var value)
			? value.Message.ToPlainText()
			: null;

		if (!numbers.TryDouble(angleArg, out var angle))
		{
			return ErrorMessages.Returns.Number;
		}

		return AngleTypeMath(angleType, angle, Math.Tan);
	}

	/// <summary>The two vectors a call was made with, and the separator its answer is joined by.</summary>
	private readonly record struct VectorPair(decimal[] Left, decimal[] Right, MString Separator);

	/// <summary>
	/// Reads slots 0 and 1 as vectors split on slot 2's delimiter, with slot 3 as the separator the
	/// answer is joined by — the same shape <see cref="vcross"/> reads by hand.
	/// </summary>
	private static Result<VectorPair> ReadVectorPair(IMUSHCodeParser parser)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;
		// PennMUSH's delim_check (function.c:254) reads a delimiter argument that is present but
		// empty as the default space, so vadd(1 2 3,4 5 6,,|) splits on spaces rather than splitting
		// between every character and then failing to parse the pieces as numbers.
		var delimiter = args.TryGetValue("2", out var delimiterArg) && delimiterArg.Message is { Length: > 0 } given
			? given
			: MarkupText.Space;
		var separator = args.TryGetValue("3", out var separatorArg)
			? separatorArg.Message
			: delimiter;

		decimal[]? Read(string key)
		{
			var elements = MushText.SplitList(delimiter, args[key].Message)
				.Select(element => (Parsed: numbers.TryDecimal(element.ToPlainText(), out var value), Value: value))
				.ToArray();

			return elements.Any(element => !element.Parsed) ? null : elements.Select(element => element.Value).ToArray();
		}

		if (Read("0") is not { } left || Read("1") is not { } right)
		{
			return new Error<string>(ErrorMessages.Returns.Numbers);
		}

		return new VectorPair(left, right, separator);
	}

	/// <summary>
	/// PennMUSH pairs the two vectors element by element and refuses when they are not the same
	/// length (<c>funmath.c:522</c>). It is emphatically not a SIMD operation: the width is the
	/// list's, which <c>System.Numerics.Vector&lt;T&gt;</c> cannot express — and it does not support
	/// <c>decimal</c> at all, so every one of these answered the empty string.
	/// </summary>
	private static ValueTask<CallState> VectorOperation(IMUSHCodeParser parser, Func<decimal, decimal, decimal> elementwise)
		=> ValueTask.FromResult(ReadVectorPair(parser) switch
		{
			Error<string> error => new CallState(error.Value),
			VectorPair { Left.Length: 0 } or VectorPair { Right.Length: 0 }
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair pair when pair.Left.Length != pair.Right.Length
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair pair => new CallState(MarkupText.Join(pair.Separator,
				pair.Left.Zip(pair.Right, elementwise).Select(Number)))
		});

	/// <summary>
	/// <c>vmul()</c> alone accepts a single number on either side and scales the other vector by it
	/// (<c>funmath.c:512-529</c>); every other pairing is element-wise.
	/// </summary>
	private static ValueTask<CallState> VectorMultiplication(IMUSHCodeParser parser)
		=> ValueTask.FromResult(ReadVectorPair(parser) switch
		{
			Error<string> error => new CallState(error.Value),
			VectorPair { Left.Length: 0 } or VectorPair { Right.Length: 0 }
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair { Left: [var scalar] } pair => new CallState(MarkupText.Join(pair.Separator,
				pair.Right.Select(element => Number(scalar * element)))),
			VectorPair { Right: [var scalar] } pair => new CallState(MarkupText.Join(pair.Separator,
				pair.Left.Select(element => Number(element * scalar)))),
			VectorPair pair when pair.Left.Length != pair.Right.Length
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair pair => new CallState(MarkupText.Join(pair.Separator,
				pair.Left.Zip(pair.Right, (a, b) => a * b).Select(Number)))
		});

	/// <summary>The dot product: the same pairing, summed rather than listed.</summary>
	private static ValueTask<CallState> VectorOperationToScalar(IMUSHCodeParser parser,
		Func<decimal[], decimal[], decimal> fold)
		=> ValueTask.FromResult(ReadVectorPair(parser) switch
		{
			Error<string> error => new CallState(error.Value),
			VectorPair { Left.Length: 0 } or VectorPair { Right.Length: 0 }
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair pair when pair.Left.Length != pair.Right.Length
				=> new CallState(ErrorMessages.Returns.VectorsMustMatchDimensions),
			VectorPair pair => new CallState(Number(fold(pair.Left, pair.Right)))
		});

	private static MString Number(decimal value) => MarkupText.Plain(MushNumber.Unparse(value));

	[SharpFunction(Name = "vadd", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> VAdd(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorOperation(parser, (a, b) => a + b);

	[SharpFunction(Name = "vcross", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vcross(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;
		var delimiter = args.TryGetValue("2", out var tmpDelimiter) && tmpDelimiter.Message is { Length: > 0 } givenDelimiter
			? givenDelimiter
			: MarkupText.Space;
		var sep = args.TryGetValue("3", out var tmpSep) ? tmpSep.Message : delimiter;

		var list1 = MushText.SplitList(delimiter, args["0"].Message)
			.Select(x => (numbers.TryDecimal(x.ToPlainText(), out var result), result)).ToArray();
		var list2 = MushText.SplitList(delimiter, args["1"].Message)
			.Select(x => (numbers.TryDecimal(x.ToPlainText(), out var result), result)).ToArray();

		if (list1.Any(x => !x.Item1) || list2.Any(x => !x.Item1))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		}

		if (list1.Length != 3 || list2.Length != 3)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.VectorsMustBe3D));
		}

		var x = list1[1].result * list2[2].result - list2[1].result * list1[2].result;
		var y = list1[2].result * list2[0].result - list2[2].result * list1[0].result;
		var z = list1[0].result * list2[1].result - list2[0].result * list1[1].result;

		var output = new[] { x, y, z }.Select(v => MarkupText.Plain(MushNumber.Unparse(v)));
		return ValueTask.FromResult(new CallState(MarkupText.Join(sep, output)));
	}

	[SharpFunction(Name = "vsub", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vsub(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorOperation(parser, (a, b) => a - b);

	[SharpFunction(Name = "vmax", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vmax(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorOperation(parser, Math.Max);

	[SharpFunction(Name = "vmin", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vmin(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorOperation(parser, Math.Min);

	[SharpFunction(Name = "vmul", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vmul(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorMultiplication(parser);

	[SharpFunction(Name = "vdot", MinArgs = 2, MaxArgs = 4, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector1", "vector2", "delimiter", "sep"])]
	public ValueTask<CallState> vdot(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> VectorOperationToScalar(parser, (left, right) => left.Zip(right, (a, b) => a * b).Sum());

	[SharpFunction(Name = "vmag", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector", "delimiter"])]
	public ValueTask<CallState> vmag(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;
		var delimiter = args.TryGetValue("1", out var tmpDelimiter)
			? tmpDelimiter.Message
			: MarkupText.Space;

		var list = MushText.SplitList(delimiter, args["0"].Message)
			.Select(x => (numbers.TryDecimal(x.ToPlainText(), out var result), result)).ToArray();

		if (list.Any(x => !x.Item1))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		}

		var sumOfSquares = list.Sum(x => (double)(x.result * x.result));
		var magnitude = Math.Sqrt(sumOfSquares);

		return ValueTask.FromResult<CallState>(magnitude);
	}

	[SharpFunction(Name = "vunit", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector", "delimiter"])]
	public ValueTask<CallState> vunit(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var numbers = NumericEvaluation.For(parser);
		var args = parser.CurrentState.ArgumentsOrdered;
		var delimiter = args.TryGetValue("1", out var tmpDelimiter)
			? tmpDelimiter.Message
			: MarkupText.Space;

		var list = MushText.SplitList(delimiter, args["0"].Message)
			.Select(x => (numbers.TryDecimal(x.ToPlainText(), out var result), result)).ToArray();

		if (list.Any(x => !x.Item1))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Numbers));
		}

		// Math.Sqrt requires double; the cast from decimal to double introduces minimal precision
		// loss acceptable for vector normalization, consistent with PennMUSH float behavior.
		var magnitude = (decimal)Math.Sqrt((double)list.Sum(x => x.result * x.result));
		if (magnitude == 0)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.DivisionByZero));
		}

		var output = list.Select(x => MarkupText.Plain(MushNumber.Unparse(x.result / magnitude)));
		return ValueTask.FromResult(new CallState(MarkupText.Join(delimiter, output)));
	}

	[SharpFunction(Name = "vdim", MinArgs = 1, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi, ParameterNames = ["vector", "delimiter"])]
	public ValueTask<CallState> vdim(IMUSHCodeParser parser, SharpFunctionAttribute _2)
		=> ValueTask.FromResult(new CallState(
			MushText.SplitList(ArgHelpers.NoParseDefaultNoParseArgument(parser.CurrentState.ArgumentsOrdered, 1, MarkupText.Space), parser.CurrentState.ArgumentList[0].Message).Length.ToString()
			));

	private CallState AngleTypeMath(string? angleType, double angle, Func<double, double> func)
	{
		var radianAngle = angleType switch
		{
			null => angle,
			"g" => angle * (double.Pi / 200),
			"d" => angle * (double.Pi / 180),
			_ => angle
		};

		var result = func(radianAngle);

		// Check for infinity or NaN (e.g. tan(90 degrees))
		// Also check for extremely large values from floating point near-singularities
		if (double.IsInfinity(result) || double.IsNaN(result) || Math.Abs(result) > 1e15)
		{
			return new CallState(ErrorMessages.Returns.OutOfRange);
		}

		return new CallState(result);
	}

	/// <summary>
	/// For inverse trig functions (acos, asin, atan), the input is a ratio (not an angle),
	/// and the output is an angle in radians that should be converted to the requested angle type.
	/// </summary>
	private CallState InverseAngleTypeMath(string? angleType, double ratio, Func<double, double> func)
	{
		// Apply the inverse trig function (always operates on the ratio directly)
		var resultRadians = func(ratio);

		// Convert the output from radians to the requested angle type
		var result = angleType switch
		{
			"d" => resultRadians * (180.0 / double.Pi),
			"g" => resultRadians * (200.0 / double.Pi),
			_ => resultRadians // null or "r" = radians (default)
		};

		return new CallState(result);
	}

	[SharpFunction(Name = "RNUM", MinArgs = 2, MaxArgs = 2, Flags = FunctionFlags.Regular,
		ParameterNames = ["container", "object"])]
	public async ValueTask<CallState> RNum(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		// RNUM is deprecated - use locate() instead
		// This implements basic functionality for backwards compatibility
		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		var containerArg = parser.CurrentState.ArgumentList[0].Message.ToPlainText();
		var objectArg = parser.CurrentState.ArgumentList[1].Message.ToPlainText();

		return await LocateService.LocateAndNotifyIfInvalidWithCallStateFunction(parser,
			executor, executor, containerArg, All,
			async container =>
			{
				// fun_rnum (fundb.c:638): the executor's own location and the enactor are searchable without examining them.
				var enactor = await parser.CurrentState.KnownEnactorObject(Mediator);
				if (!await PermissionService.CanExamine(executor, container)
						&& (await executor.Where()).Object().DBRef.Number != container.Object().DBRef.Number
						&& enactor.Object().DBRef.Number != container.Object().DBRef.Number)
				{
					return PermissionRefusal.Examine(container).Return;
				}

				if (container.AsOptionalContainer is not AnySharpContainer searched)
				{
					return new CallState(ErrorMessages.Returns.InvalidObjectType);
				}

				var perceive = await ObserveProjectionRealityAsync(parser, executor.Object().DBRef);
				var matches = await searched.Content(Mediator)
					.Where((item, _) => perceive(item.Object().DBRef, ExecutionBudget.CurrentToken))
					.Where(item => item.Object().Name.Equals(objectArg, StringComparison.OrdinalIgnoreCase) ||
						item.Object().Name.StartsWith(objectArg, StringComparison.OrdinalIgnoreCase))
					.ToListAsync();

				if (matches.Count == 0)
				{
					return new CallState(ErrorMessages.Returns.NoMatch);
				}
				else if (matches.Count == 1)
				{
					return new CallState($"#{matches[0].Object().DBRef.Number}");
				}
				else
				{
					return new CallState(ErrorMessages.Returns.AmbiguousMatch);
				}
			});
	}

	[SharpFunction(Name = "die", MinArgs = 2, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi)]
	public ValueTask<CallState> Die(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		// fun_die (src/funmisc.c:834-866): both numbers as is_uinteger reads them, or e_uints; 1 to 700
		// dice, or NUMBER OUT OF RANGE; and the third argument is a boolean asking for every roll
		// rather than their total.
		if (!ArgHelpers.TryUnsignedInteger(parser, args["0"].Message.ToPlainText(), out var count)
			|| !ArgHelpers.TryUnsignedInteger(parser, args["1"].Message.ToPlainText(), out var sides))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.UIntegers));
		}

		if (count is 0 or > 700)
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.NumberOutOfRange));
		}

		// get_random_u32(1, 0) answers 0 (src/utils.c:585-586), so zero-sided dice roll zeroes.
		var rolls = Enumerable.Range(0, count)
			.Select(_ => sides == 0 ? 0L : Random.Shared.NextInt64(1, (long)sides + 1))
			.ToArray();

		var showAll = args.TryGetValue("2", out var showArg) && showArg.Message.Truthy(parser);
		return ValueTask.FromResult(new CallState(showAll
			? string.Join(" ", rolls)
			: rolls.Sum().ToString(CultureInfo.InvariantCulture)));
	}

	/// <summary>
	/// Rolls a dice formula (<c>4d6kh3+2</c>, <c>1dF+DEXTERITY</c>), with
	/// values from a JSON object or from an object's attributes, and answers the total, a one-line
	/// account, every die as JSON, or the lowest or highest the formula can come to.
	/// </summary>
	/// <remarks>
	/// A SharpMUSH addition; PennMUSH has only <c>die()</c>. See <see cref="DiceRoll"/>. Attribute
	/// values are read as get() reads them and never evaluated: a value is a number or a formula.
	/// </remarks>
	[SharpFunction(Name = "roll", MinArgs = 1, MaxArgs = 3, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi,
		ParameterNames = ["formula", "data", "options"])]
	public async ValueTask<CallState> Roll(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;
		var formula = args["0"].Message.ToPlainText();
		var data = args.TryGetValue("1", out var dataArg) ? dataArg.Message.ToPlainText().Trim() : string.Empty;
		var options = args.TryGetValue("2", out var optionsArg) ? optionsArg.Message.ToPlainText().Trim() : string.Empty;

		return RollOptions.Read(options) switch
		{
			RollOptions read => await RollWithDataAsync(parser, formula, data, read),
			Error<string> error => new CallState(error.Value)
		};
	}

	private async ValueTask<CallState> RollWithDataAsync(IMUSHCodeParser parser, string formula, string data, RollOptions options)
	{
		// Recording a roll writes it to the world, a side effect HasSideFX does not cover, since only this option makes one.
		if (options.Output is RollOutput.Record && SideEffectFreeEvaluation.Refuse())
			return new CallState(ErrorMessages.Returns.FunctionDisabled);

		var executor = await parser.CurrentState.KnownExecutorObject(Mediator);
		return await RollData.RollAsync(parser, executor, LocateService, AttributeService, formula, data, options.Mode) switch
		{
			DiceRollResult result when options.Output is RollOutput.Record => await RecordedRollAnswerAsync(parser, executor, result),
			DiceRollResult result => options.Output switch
			{
				RollOutput.Text => new CallState(result.Text),
				RollOutput.Json => new CallState(result.ToJson()),
				_ => new CallState(result.Total)
			},
			Error<string> error => new CallState(error.Value)
		};
	}

	private async ValueTask<CallState> RecordedRollAnswerAsync(IMUSHCodeParser parser, AnySharpObject executor, DiceRollResult result)
	{
		var enactor = await parser.CurrentState.KnownEnactorObject(Mediator);
		return new CallState(RollData.ToJson(await RollData.RecordAsync(Mediator, enactor, executor, result)));
	}

	/// <summary>
	/// A recorded roll, by the id <c>@roll</c> or roll()'s <c>record</c> option gave it, as JSON: who rolled
	/// it, when, and every die. Anyone may read any roll; that is what makes a claimed roll checkable.
	/// </summary>
	[SharpFunction(Name = "rollinfo", MinArgs = 1, MaxArgs = 1, Flags = FunctionFlags.Regular | FunctionFlags.StripAnsi,
		ParameterNames = ["id"])]
	public async ValueTask<CallState> RollInfo(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var text = parser.CurrentState.ArgumentList[0].Message.ToPlainText().Trim().TrimStart('#');
		if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
		{
			return new CallState(ErrorMessages.Returns.NoSuchRoll);
		}

		return await Mediator.Send(new GetRollQuery(id)) switch
		{
			RecordedRoll recorded => new CallState(RollData.ToJson(recorded)),
			_ => new CallState(ErrorMessages.Returns.NoSuchRoll)
		};
	}

	/// <summary>
	/// A random number: a real in [0,1) with no argument, otherwise an integer in the given range.
	/// </summary>
	/// <remarks>
	/// <c>fun_rand</c> (<c>src/funmisc.c:777-830</c>). The no-argument form is
	/// <c>safe_number(get_random_d())</c> — a <em>real</em>, written at the configured float
	/// precision, which is what makes <c>lt(rand(),0.5)</c> a coin flip. A single negative argument
	/// counts down from zero rather than being refused, and a reversed two-argument pair is swapped
	/// (<c>:814-818</c>) rather than being refused.
	///
	/// <para>The arithmetic is in <see cref="long"/> because PennMUSH's is not: its bounds are
	/// <c>uint32_t</c> with an <c>int</c> offset, and <c>rand(-2147483648,-2147483648)</c> only
	/// answers correctly there because two overflows cancel. Widening reaches the same answers for
	/// every reachable input without relying on that.</para>
	/// </remarks>
	[SharpFunction(Name = "rand", MinArgs = 0, MaxArgs = 2, Flags = FunctionFlags.Regular | FunctionFlags.NonDeterministic | FunctionFlags.StripAnsi, ParameterNames = ["low", "high"])]
	public ValueTask<CallState> Rand(IMUSHCodeParser parser, SharpFunctionAttribute _2)
	{
		var args = parser.CurrentState.ArgumentList;

		if (!args.TryGetValue("0", out var arg0) || string.IsNullOrWhiteSpace(arg0.Message.ToPlainText()))
		{
			return ValueTask.FromResult(new CallState(Random.Shared.NextDouble()));
		}

		// fun_rand: strict integers, e_int for the first and e_ints for the second (src/funmisc.c:790, :808).
		if (!ArgHelpers.TryStrictInteger(arg0.Message.ToPlainText(), out int first))
		{
			return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integer));
		}

		long low;
		long high;
		long offset = 0;

		if (!args.TryGetValue("1", out var arg1) || string.IsNullOrWhiteSpace(arg1.Message.ToPlainText()))
		{
			if (first == 0)
			{
				return ValueTask.FromResult(new CallState(ErrorMessages.Returns.OutOfRange));
			}

			low = 0;
			high = Math.Abs((long)first);
			if (first < 0) offset = high - 1;
			high -= 1;
		}
		else
		{
			if (!ArgHelpers.TryStrictInteger(arg1.Message.ToPlainText(), out int second))
			{
				return ValueTask.FromResult(new CallState(ErrorMessages.Returns.Integers));
			}

			var (lower, upper) = first > second ? ((long)second, (long)first) : ((long)first, (long)second);

			if (lower < 0)
			{
				offset = -lower;
				low = 0;
				high = upper + offset;
			}
			else
			{
				low = lower;
				high = upper;
			}
		}

		return ValueTask.FromResult(new CallState(Random.Shared.NextInt64(low, high + 1) - offset));
	}
}
