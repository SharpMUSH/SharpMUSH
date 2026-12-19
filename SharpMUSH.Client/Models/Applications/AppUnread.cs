using System.Text.Json.Serialization;

namespace SharpMUSH.Client.Models.Applications;

/// <summary>A page application's <c>unread_url</c> answer: how many things in it the viewer has not read.</summary>
public sealed record AppUnread([property: JsonPropertyName("count")] int Count);
