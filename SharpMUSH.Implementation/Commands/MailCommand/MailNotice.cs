using SharpMUSH.Library.Markup;

namespace SharpMUSH.Implementation.Commands.MailCommand;

/// <summary>
/// A mail notice, as <c>notice(MAIL, ...)</c> writes it: <c>[MAIL]</c> and the word for the kind before the text, in
/// the reader's theme colour for it, where PennMUSH writes a plain <c>MAIL:</c>.
/// </summary>
internal static class MailNotice
{
	public static MString Of(string text, NoticeKind kind = NoticeKind.Info) => NoticeMarkup.Message("MAIL", text, kind);
}
