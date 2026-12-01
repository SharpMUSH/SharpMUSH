namespace SharpMUSH.Library.Models;

/// <summary>
/// One message of a mailbox listing without its body: what a mail list shows, read without decoding the
/// message text or hydrating the sender.
/// </summary>
/// <param name="Id">The message id, as <see cref="SharpMail.Id"/> carries it.</param>
/// <param name="SenderName">The sender's name; null when the sender no longer exists or the message is anonymous.</param>
public sealed record MailSummary(
	string Id,
	DateTimeOffset DateSent,
	bool Read,
	bool Urgent,
	string Folder,
	MString Subject,
	string? SenderName)
{
	/// <summary>Sent anonymously (<see cref="SharpMail.Anonymous"/>).</summary>
	public bool Anonymous { get; init; }

	/// <summary>The send this copy belongs to (<see cref="SharpMail.Message"/>), which stays with the message when its number changes.</summary>
	public Guid? Message { get; init; }
}
