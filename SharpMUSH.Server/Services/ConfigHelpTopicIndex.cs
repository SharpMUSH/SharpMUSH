using SharpMUSH.Implementation.Services;
using SharpMUSH.Library.Services.Interfaces;

namespace SharpMUSH.Server.Services;

/// <summary>
/// The help topic for each <c>@config</c> option, so the portal can link every option to it. It is read
/// from the help as it stands at each request (see <see cref="ConfigOptionHelp"/>).
/// </summary>
public sealed class ConfigHelpTopicIndex(IHelpTopicResolver resolver)
{
	/// <summary>Option name (as <c>@config</c> spells it) to help topic.</summary>
	public Task<IReadOnlyDictionary<string, string>> TopicsAsync() => ConfigOptionHelp.TopicsAsync(resolver);
}
