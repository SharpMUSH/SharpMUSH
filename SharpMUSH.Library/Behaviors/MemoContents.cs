using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.Definitions;
using SharpMUSH.Library.ParserInterfaces;
using SharpMUSH.Library.Queries.Database;

namespace SharpMUSH.Library.Behaviors;

/// <summary>Tells the <c>memo()</c> being evaluated, if any, what a cached query looks at besides attributes.</summary>
internal static class MemoContents
{
	/// <summary>Records what <paramref name="message"/> is about, before it is answered.</summary>
	public static void Record(ICacheable message, ObjectVersions versions)
	{
		if (!AttributeReadLog.Recording) return;
		if (message is GetObjectNodeByNumberQuery { Number: var number })
		{
			AttributeReadLog.Add(ContentVersion.OfObject(number, versions));
			return;
		}

		foreach (var tag in message.CacheTags) Record(tag, versions);
	}

	/// <summary>
	/// Records what a stored answer names, such as the objects in it. Called before the answer is checked to be
	/// current, so a change made before this is refused there and one made after it has a later version.
	/// </summary>
	public static void Record(ImmutableArray<string> tags, ObjectVersions versions)
	{
		if (!AttributeReadLog.Recording) return;
		foreach (var tag in tags) Record(tag, versions);
	}

	private static void Record(string tag, ObjectVersions versions)
	{
		if (!ContentVersion.IsOfAttributes(tag)) AttributeReadLog.Add(ContentVersion.OfTag(tag, versions));
	}
}

/// <summary>
/// The queries whose answer nothing says when to drop, such as a search of the whole game. A <c>memo()</c> that asks one
/// does not keep its answer.
/// </summary>
internal static class UnkeptQuery<TRequest>
{
	private static readonly bool Unkept = !typeof(ICacheable).IsAssignableFrom(typeof(TRequest))
		// Resolves through GetObjectNodeByNumberQuery, which is recorded.
		&& typeof(TRequest) != typeof(GetObjectNodeQuery)
		// Asked by the attribute service, which records what it read, and by functions that say when they read around it.
		&& typeof(TRequest) != typeof(GetAttributesQuery)
		&& typeof(TRequest) != typeof(GetLazyAttributesQuery)
		// How stored values are compressed, not what they are.
		&& typeof(TRequest) != typeof(GetDictionariesQuery);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static void Record()
	{
		if (Unkept) AttributeReadLog.Untracked();
	}
}

/// <summary>Keeps <c>memo()</c> from keeping an answer built from an <see cref="UnkeptQuery{TRequest}"/>.</summary>
public sealed class UnkeptQueryBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : IQuery<TResponse>
{
	public ValueTask<TResponse> Handle(TRequest message, MessageHandlerDelegate<TRequest, TResponse> next,
		CancellationToken cancellationToken)
	{
		UnkeptQuery<TRequest>.Record();
		return next(message, cancellationToken);
	}
}

/// <inheritdoc cref="UnkeptQueryBehavior{TRequest,TResponse}"/>
public sealed class UnkeptStreamQueryBehavior<TRequest, TResponse> : IStreamPipelineBehavior<TRequest, TResponse>
	where TRequest : IStreamQuery<TResponse>
{
	public IAsyncEnumerable<TResponse> Handle(TRequest message, StreamHandlerDelegate<TRequest, TResponse> next,
		CancellationToken cancellationToken)
	{
		UnkeptQuery<TRequest>.Record();
		return next(message, cancellationToken);
	}
}
