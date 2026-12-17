using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;

namespace SharpMUSH.Library.API;

public static class OptionHelper
{
	/// <summary>
	/// Options that rename stored data when they change. <c>@dbconfig/set</c> and the portal's Database settings page
	/// change them, as a job with a preview and progress; the configuration editor leaves them out and no generic
	/// writer changes them.
	/// </summary>
	public static readonly IReadOnlySet<string> DatabaseSettings = new HashSet<string>(StringComparer.Ordinal)
	{
		nameof(AttributeOptions.TreeSeparators)
	};

	public static ConfigurationResponse OptionsToConfigurationResponse(SharpMUSHOptions options)
		=> new()
		{
			Configuration = options,
			Metadata = ConfigMetadata.PropertyMetadata.ToDictionary(),
			Schema = WithoutDatabaseSettings(SchemaBuilder.BuildSchema())
		};

	private static ConfigurationSchema WithoutDatabaseSettings(ConfigurationSchema schema)
	{
		foreach (var key in schema.Properties.Where(entry => DatabaseSettings.Contains(entry.Value.Name)
			|| DatabaseSettings.Contains(entry.Key)).Select(entry => entry.Key).ToArray())
		{
			schema.Properties.Remove(key);
		}

		return schema;
	}
}
