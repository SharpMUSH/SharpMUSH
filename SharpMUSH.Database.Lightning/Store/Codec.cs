using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SharpMUSH.Database.Lightning.Records;

namespace SharpMUSH.Database.Lightning.Store;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.Unspecified,
	DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = false)]
[JsonSerializable(typeof(ObjectRecord))]
[JsonSerializable(typeof(RecoverRecord))]
[JsonSerializable(typeof(FormRecord))]
[JsonSerializable(typeof(TileSetRecord))]
[JsonSerializable(typeof(ObjectHeaderRecord))]
[JsonSerializable(typeof(LockRecord))]
[JsonSerializable(typeof(AttrMetaRecord))]
[JsonSerializable(typeof(FlagRecord))]
[JsonSerializable(typeof(PowerRecord))]
[JsonSerializable(typeof(AttributeFlagRecord))]
[JsonSerializable(typeof(AttributeEntryRecord))]
[JsonSerializable(typeof(ChannelRecord))]
[JsonSerializable(typeof(ChannelMemberRecord))]
[JsonSerializable(typeof(MailRecord))]
[JsonSerializable(typeof(MailSummaryRecord))]
[JsonSerializable(typeof(MailAliasRecord))]
[JsonSerializable(typeof(AccountRecord))]
[JsonSerializable(typeof(ExternalIdentityRecord))]
[JsonSerializable(typeof(AccountBanRecord))]
[JsonSerializable(typeof(AccountPasskeyRecord))]
[JsonSerializable(typeof(PushSubscriptionRecord))]
[JsonSerializable(typeof(SessionRecord))]
[JsonSerializable(typeof(OAuthClientRecord))]
[JsonSerializable(typeof(OAuthGrantRecord))]
[JsonSerializable(typeof(OAuthTokenRecord))]
[JsonSerializable(typeof(ReadMarkerRecord))]
[JsonSerializable(typeof(SharpMUSH.Library.Models.Portal.Onboarding.OnboardingProgress))]
[JsonSerializable(typeof(SharpMUSH.Library.Models.Portal.Navigation.NavLayout))]
[JsonSerializable(typeof(PageLogRecord))]
[JsonSerializable(typeof(PageConversationRecord))]
[JsonSerializable(typeof(FeedKindRecord))]
[JsonSerializable(typeof(FeedRecord))]
[JsonSerializable(typeof(FeedMemberRecord))]
[JsonSerializable(typeof(FeedMessageRecord))]
[JsonSerializable(typeof(FeedIdentityRecord))]
[JsonSerializable(typeof(DictionaryStateRecord))]
[JsonSerializable(typeof(DictionaryRunRecord))]
[JsonSerializable(typeof(AuditRecord))]
[JsonSerializable(typeof(RollRecord))]
[JsonSerializable(typeof(ActivityPlayerRecord))]
[JsonSerializable(typeof(ActivityRoomRecord))]
[JsonSerializable(typeof(ServerStateRecord))]
[JsonSerializable(typeof(WikiPageRecord))]
[JsonSerializable(typeof(WikiPageFactRecord))]
[JsonSerializable(typeof(WikiPropertyRecord))]
[JsonSerializable(typeof(WikiRequirementRecord))]
[JsonSerializable(typeof(WikiRevisionRecord))]
[JsonSerializable(typeof(WikiTranslationRecord))]
[JsonSerializable(typeof(ApplicationRecord))]
[JsonSerializable(typeof(RoleRecord))]
[JsonSerializable(typeof(CustomPermissionRecord))]
[JsonSerializable(typeof(RoleCategoryRecord))]
[JsonSerializable(typeof(InstalledPackageRecord))]
[JsonSerializable(typeof(PackageObjectRecord))]
[JsonSerializable(typeof(ManagedAttributeRecord))]
[JsonSerializable(typeof(ManagedStructureRecord))]
[JsonSerializable(typeof(PackageWikiPageRecord))]
[JsonSerializable(typeof(PackageDependencyRecord))]
[JsonSerializable(typeof(PackageRemoteRecord))]
[JsonSerializable(typeof(PackageRevisionRecord))]
[JsonSerializable(typeof(MigrationRecord))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal partial class LightningJsonContext : JsonSerializerContext;

public static class Codec
{
	/// <summary>
	/// <see cref="LightningJsonContext"/>'s options, writing text as literal UTF-8: the default encoder escapes
	/// <c>"</c>, <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>, <c>'</c>, <c>+</c> and every non-ASCII character as six-byte
	/// <c>\uXXXX</c> sequences, for embedding in HTML. These bytes go to the store, never into a page.
	/// </summary>
	private static readonly LightningJsonContext Context = new(new JsonSerializerOptions
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		WriteIndented = false,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	});

	/// <summary>Every record type's source-generated metadata, for declaring a <see cref="RecordTable{T}"/>.</summary>
	internal static LightningJsonContext Types => Context;

	public static byte[] Serialize<T>(T value)
		=> JsonSerializer.SerializeToUtf8Bytes(value, TypeInfoOf<T>.Info);

	public static T Deserialize<T>(ReadOnlySpan<byte> bytes)
		=> JsonSerializer.Deserialize(bytes, TypeInfoOf<T>.Info)!;

	public static byte[] Serialize<T>(T value, JsonTypeInfo<T> info) => JsonSerializer.SerializeToUtf8Bytes(value, info);

	public static T Deserialize<T>(ReadOnlySpan<byte> bytes, JsonTypeInfo<T> info) => JsonSerializer.Deserialize(bytes, info)!;

	/// <summary>Each record type's metadata, looked up in <see cref="Context"/> once rather than on every call.</summary>
	private static class TypeInfoOf<T>
	{
		public static readonly JsonTypeInfo<T> Info = (JsonTypeInfo<T>)Context.GetTypeInfo(typeof(T))!;
	}
}
