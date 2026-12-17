using Mediator;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Library;

/// <summary>
/// The characters that separate the levels of an attribute tree. <c>`</c> is the only one stored: the
/// <c>attribute_tree_separators</c> option lists extra characters a typed name or pattern may use in its place,
/// and each is read as <c>`</c> before the name reaches storage, a lookup or a permission check. So
/// <c>DATA.NAME</c> and <c>DATA`NAME</c> are one attribute, and every rule that holds for a tree holds for both.
/// </summary>
public static class AttributeTreeSeparators
{
	/// <summary>The separator an attribute tree is stored with.</summary>
	public const char Stored = '`';

	/// <summary>
	/// The characters that may separate a tree as well: the punctuation an attribute name may hold that neither
	/// the softcode parser, the lock parser nor a wildcard reads. The rest are read by one of them: <c>;</c> ends a
	/// command, <c>,</c> an argument, <c>=</c> the left side, <c>#</c> starts a dbref, <c>$</c> a regexp or
	/// owner key, <c>&gt;</c> closes a register, <c>! &amp; | + @ </c> are lock operators, <c>* ?</c> wildcards,
	/// <c>"</c> quotes a name in <c>@search</c>, page and mail, and <c>&lt;</c> compares in an attribute lock.
	/// Letters, digits and spaces are never separators.
	/// </summary>
	public const string Allowed = ".-_~'";

	/// <summary>
	/// <paramref name="separators"/> as a set, each character once and in the order given; null when one of them
	/// is not in <see cref="Allowed"/>. Blank means none.
	/// </summary>
	public static string? Normalized(string? separators)
	{
		var text = (separators ?? string.Empty).Replace(" ", string.Empty);
		return text.All(Allowed.Contains) ? new string(text.Distinct().ToArray()) : null;
	}

	/// <summary>The characters in <paramref name="next"/> that <paramref name="current"/> does not hold.</summary>
	public static string Added(string? current, string next)
		=> new(next.Where(character => !(current ?? string.Empty).Contains(character)).ToArray());

	/// <summary>Whether <paramref name="name"/> is a well-formed tree name: no empty level.</summary>
	public static bool WellFormed(string name)
		=> name.Length > 0 && name[0] != Stored && name[^1] != Stored && !name.Contains("``");

	/// <summary>
	/// <paramref name="name"/> with each of <paramref name="extra"/>'s characters read as <see cref="Stored"/>:
	/// the name itself when it holds none of them, or no extra characters are set.
	/// </summary>
	public static string Typed(string name, string? extra)
	{
		if (string.IsNullOrEmpty(extra) || name.AsSpan().IndexOfAny(extra) < 0)
		{
			return name;
		}

		return string.Create(name.Length, (name, extra), static (span, state) =>
		{
			for (var i = 0; i < span.Length; i++)
			{
				var character = state.name[i];
				span[i] = state.extra.Contains(character) ? Stored : character;
			}
		});
	}

	/// <summary>
	/// <paramref name="name"/> as the game in <paramref name="options"/> reads a typed attribute name or wildcard
	/// pattern (<see cref="Typed(string, string?)"/>). A regular expression is not typed this way: its <c>.</c> and
	/// the rest keep their regex meaning. Options not yet loaded (<see langword="null"/>) add no separator.
	/// </summary>
	public static string Typed(string name, SharpMUSHOptions? options)
		=> Typed(name, options?.Attribute?.TreeSeparators);

	/// <summary>
	/// <paramref name="name"/> as a listing shows it: each <see cref="Stored"/> written as <paramref name="display"/>
	/// when that is one of <paramref name="extra"/>, which a typed name reads back as <see cref="Stored"/>; else the
	/// name as stored.
	/// </summary>
	public static string Shown(string name, string? display, string? extra)
		=> display is [var shown] && shown != Stored && (extra ?? string.Empty).Contains(shown)
			? name.Replace(Stored, shown)
			: name;

	/// <summary>
	/// <paramref name="name"/> as the game in <paramref name="options"/> lists it (<c>attribute_tree_display</c>):
	/// <see cref="Shown(string, string?, string?)"/>.
	/// </summary>
	public static string Shown(string name, SharpMUSHOptions? options)
		=> Shown(name, options?.Attribute?.TreeDisplay, options?.Attribute?.TreeSeparators);

	/// <summary>The levels of a typed attribute name: <see cref="Typed(string, SharpMUSHOptions)"/>, split.</summary>
	public static string[] TypedPath(string name, SharpMUSHOptions? options)
		=> Typed(name, options).Split(Stored);

	/// <summary>
	/// <paramref name="name"/> as typed on <paramref name="dbref"/>: the name itself when the object holds an
	/// attribute literally named so (one a separator change kept), else <see cref="Typed(string, SharpMUSHOptions)"/>.
	/// </summary>
	public static async ValueTask<string> TypedOnAsync(IMediator mediator, DBRef dbref, string name,
		SharpMUSHOptions? options, CancellationToken cancellationToken = default)
	{
		var typed = Typed(name, options);
		return !ReferenceEquals(typed, name)
			&& await mediator.CreateStream(new GetLazyAttributeQuery(dbref, name.Split(Stored)), cancellationToken)
				.LastOrDefaultAsync(cancellationToken) is { } literal
			&& literal.LongName.Equals(name, StringComparison.OrdinalIgnoreCase)
				? name
				: typed;
	}

	/// <summary>The levels of <see cref="TypedOnAsync"/>.</summary>
	public static async ValueTask<string[]> TypedPathOnAsync(IMediator mediator, DBRef dbref, string name,
		SharpMUSHOptions? options, CancellationToken cancellationToken = default)
		=> (await TypedOnAsync(mediator, dbref, name, options, cancellationToken)).Split(Stored);
}
