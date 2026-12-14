using SharpMUSH.Library.DiscriminatedUnions;

namespace SharpMUSH.Database.Lightning.Store;

/// <summary>
/// Map, filter and chain a <see cref="Found{T}"/> without unpacking it: a <see cref="NotFound"/> passes through each
/// step untouched. The names are LINQ's, so query syntax works too:
/// <c>from record in tx.FindRecord&lt;FeedRecord&gt;(Tables.Feed, key) where record.Open select ToFeed(record)</c>.
/// </summary>
internal static class FoundQuery
{
	public static Found<TResult> Select<T, TResult>(this Found<T> found, Func<T, TResult> map)
		=> found switch
		{
			T value => map(value),
			_ => new NotFound()
		};

	/// <summary>The value when <paramref name="keep"/> holds for it, otherwise <see cref="NotFound"/>.</summary>
	public static Found<T> Where<T>(this Found<T> found, Func<T, bool> keep)
		=> found switch
		{
			T value when keep(value) => value,
			_ => new NotFound()
		};

	public static Found<TResult> SelectMany<T, TResult>(this Found<T> found, Func<T, Found<TResult>> next)
		=> found switch
		{
			T value => next(value),
			_ => new NotFound()
		};

	public static Found<TResult> SelectMany<T, TNext, TResult>(this Found<T> found, Func<T, Found<TNext>> next,
		Func<T, TNext, TResult> combine)
		=> found.SelectMany(value => next(value).Select(other => combine(value, other)));

	/// <summary>The value, or <see langword="null"/> for <see cref="NotFound"/>.</summary>
	public static T? OrNull<T>(this Found<T> found) where T : class
		=> found switch
		{
			T value => value,
			_ => null
		};
}
