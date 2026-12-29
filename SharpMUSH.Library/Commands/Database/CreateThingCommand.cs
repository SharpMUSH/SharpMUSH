using Mediator;
using SharpMUSH.Library.Attributes;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;

namespace SharpMUSH.Library.Commands.Database;

/// <summary>Creates a thing and stamps the configured default thing flags on it.</summary>
/// <param name="ApplyDefaultFlags">
/// Whether the configured default flags for this type are stamped on the new object. True for
/// anything a player creates. False for an import, whose objects are the source database's rather
/// than new ones here, and for a package install, where the manifest is the whole truth about the
/// object's flags: <c>thing_flags</c> defaults to <c>no_command</c> (PennMUSH's own
/// default), which would silently disable every <c>$</c>-command a package ships.
/// </param>
/// <param name="CreationTime">
/// Creation time in Unix milliseconds, or <c>null</c> for now. An import passes the source's, since the
/// objid is <c>#N:&lt;creation time&gt;</c> and softcode in the imported database holds those.
/// </param>
/// <param name="ModifiedTime">Modification time in Unix milliseconds, or <c>null</c> to match the creation time.</param>
/// <param name="RequestedDbref">
/// Import only: the dbref the new object must have, so the source database's ids — which its softcode
/// holds — survive. <c>null</c> takes the next one.
/// </param>
public record CreateThingCommand(string Name, AnySharpContainer Where, SharpPlayer Owner, AnySharpContainer Home, bool ApplyDefaultFlags = true,
	long? CreationTime = null, long? ModifiedTime = null, int? RequestedDbref = null) : ICommand<DBRef>, IPartialObjectWrite, ICacheInvalidatingByResult<DBRef>
{
	public string[] CacheKeys => [Definitions.CacheKeys.Contents(Where.Object().DBRef), Definitions.CacheKeys.Object(Owner.Object.DBRef), Definitions.CacheKeys.Object(Home.Object().DBRef)];

	/// <summary>The owner and the home are named only because the new object refers to them.</summary>
	public bool ChangesObject(int number) => false;

	public string[] CacheTags => [
		Definitions.CacheTags.ObjectList,
		Definitions.CacheTags.ThingList,
		Definitions.CacheTags.ObjectOwnership,
		Definitions.CacheKeys.ContentsTag(Where.Object().DBRef.Number)
	];

	/// <summary>The dbref the write allocated may have been resolved, and cached as missing, before it existed.</summary>
	public string[] CacheKeysFor(DBRef created) => [Definitions.CacheKeys.Object(created)];
}