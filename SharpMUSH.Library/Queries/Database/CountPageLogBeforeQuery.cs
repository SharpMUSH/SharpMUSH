using Mediator;

namespace SharpMUSH.Library.Queries.Database;

/// <summary>
/// <see cref="IPageLogAgeStore.CountPageLogBeforeAsync"/>: how many logged copies were sent before
/// <paramref name="Before"/>. Read fresh: every page and every purge moves it.
/// </summary>
public record CountPageLogBeforeQuery(DateTimeOffset Before) : IQuery<int>;
