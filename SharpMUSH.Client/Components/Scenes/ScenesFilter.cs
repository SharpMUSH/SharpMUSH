using SharpMUSH.Client.Models;

namespace SharpMUSH.Client.Components.Scenes;

/// <summary>
/// Which list the scene archive shows, as its address carries it: <c>/scenes</c> is every scene, newest
/// activity first; <c>?mine=1</c> the acting character's; <c>?scheduled=1</c> and <c>?finished=1</c>
/// the two other lists <c>/api/scenes</c> serves. The sidebar links to these and the page reads them.
/// </summary>
public static class ScenesFilter
{
	public const string All = "";
	public const string Mine = "mine";
	public const string Scheduled = "scheduled";
	public const string Finished = "finished";

	/// <summary>The list the schedule asks the API for: the scheduled scenes without the ones long past due.</summary>
	public const string Upcoming = "upcoming";

	/// <summary>How many scenes a list asks for; the API's own default.</summary>
	public const int PageSize = 50;

	/// <summary>How many scenes the calendar asks for: the most the API gives.</summary>
	public const int CalendarSize = 200;

	/// <summary>The part of the schedule's address that shows it as a calendar.</summary>
	private const string CalendarQuery = "view=calendar";

	/// <summary>The schedule as a calendar: <c>/scenes?scheduled=1&amp;view=calendar</c>.</summary>
	public static string CalendarHref(SceneDetailMatch? match) => ScheduleHref(match) + "&" + CalendarQuery;

	/// <summary>The schedule as a list, still narrowed to <paramref name="match"/>.</summary>
	public static string ScheduleHref(SceneDetailMatch? match) =>
		Href(Scheduled) + (match is null ? "" : "&" + match.Query);

	/// <summary>Whether <paramref name="uri"/> asks for the schedule as a calendar.</summary>
	public static bool IsCalendar(string uri) =>
		FromUri(uri) == Scheduled
		&& new Uri(uri).Query.TrimStart('?').Split('&').Contains(CalendarQuery, StringComparer.Ordinal);

	public static string Href(string filter) => filter == All ? "/scenes" : $"/scenes?{filter}=1";

	/// <summary>Every scene giving a detail one value: what a detail's value on a card links to.</summary>
	public static string Href(SceneDetailMatch match) => $"/scenes?{match.Query}";

	/// <summary>The detail and value an address narrows the list to, or null when it names neither.</summary>
	/// <summary>The query that opens the start form set to run the scene in a copy of the character's room: <c>?start=copy</c>.</summary>
	public const string StartCopyQuery = "start=copy";

	/// <summary>Whether <paramref name="uri"/> asks for the start form set to a copy of the room (<see cref="StartCopyQuery"/>).</summary>
	public static bool StartsInCopy(string uri) =>
		new Uri(uri).Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Contains(StartCopyQuery, StringComparer.Ordinal);

	public static SceneDetailMatch? MatchFromUri(string uri)
	{
		var query = new Uri(uri).Query.TrimStart('?')
			.Split('&', StringSplitOptions.RemoveEmptyEntries)
			.Select(pair => pair.Split('=', 2))
			.Where(pair => pair.Length == 2)
			.GroupBy(pair => pair[0], StringComparer.Ordinal)
			.ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')).Trim(), StringComparer.Ordinal);
		return query.GetValueOrDefault("detail") is { Length: > 0 } key && query.GetValueOrDefault("value") is { Length: > 0 } value
			? new SceneDetailMatch(key.ToLowerInvariant(), value)
			: null;
	}

	/// <summary>The filter an address names; the first of <c>mine</c>, <c>scheduled</c>, <c>finished</c> set to 1.</summary>
	public static string FromUri(string uri)
	{
		var query = new Uri(uri).Query.TrimStart('?');
		foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var eq = pair.IndexOf('=');
			if (eq < 0 || pair[(eq + 1)..] != "1") continue;
			switch (pair[..eq])
			{
				case Mine: return Mine;
				case Scheduled: return Scheduled;
				case Finished: return Finished;
			}
		}
		return All;
	}
}
