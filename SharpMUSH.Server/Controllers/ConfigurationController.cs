using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpMUSH.Configuration;
using SharpMUSH.Configuration.Generated;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;
using SharpMUSH.Server.Services;

namespace SharpMUSH.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = PortalPermission.ConfigAdmin)]
public class ConfigurationController(
	IOptionsWrapper<SharpMUSHOptions> options,
	IConfigOptionWriter config,
	IConfigConflictService conflicts,
	MushCnfImportService mushCnf,
	IAuditLog audit,
	ConfigHelpTopicIndex helpTopics,
	ILogger<ConfigurationController> logger)
	: ControllerBase
{
	[HttpGet]
	public async Task<ActionResult<ConfigurationResponse>> GetConfiguration()
	{
		try
		{
			var configuration = options.CurrentValue;
			var converted = OptionHelper.OptionsToConfigurationResponse(configuration);
			var topics = await helpTopics.TopicsAsync();
			foreach (var property in converted.Schema.Properties.Values)
			{
				property.HelpTopic = topics.GetValueOrDefault(ConfigMetadata.PropertyMetadata[property.Name].Name);
			}

			return Ok(converted);
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error retrieving configuration");
			return StatusCode(500, "Error retrieving configuration");
		}
	}

	[HttpGet("export")]
	public ActionResult ExportConfiguration()
	{
		try
		{
			var configuration = options.CurrentValue;
			var json = JsonSerializer.Serialize(configuration, new JsonSerializerOptions { WriteIndented = true });
			return Content(json, "application/json");
		}
		catch (JsonException ex)
		{
			logger.LogError(ex, "Error exporting configuration");
			return StatusCode(500, "Error exporting configuration");
		}
	}

	[HttpPatch]
	public async Task<ActionResult<ConfigurationResponse>> UpdateConfiguration(
		[FromBody] Dictionary<string, JsonElement> updates)
	{
		try
		{
			if (updates.Count == 0)
			{
				return BadRequest(new { errors = "No updates provided" });
			}

			var corrections = new List<ConfigBoundCorrection>();
			var errors = new Dictionary<string, string>();
			string? refused = null;
			var updated = await config.UpdateAsync(current =>
			{
				var changed = ApplyUpdates(current, updates, corrections, out errors);
				if (errors.Count > 0)
				{
					return current;
				}

				var validationResult = new ValidateSharpOptions().Validate(null, changed);
				refused = validationResult.Failed ? validationResult.FailureMessage : null;
				return refused is null ? changed : current;
			});

			if (errors.Count > 0)
			{
				return BadRequest(new { errors = errors });
			}

			if (refused is not null)
			{
				return BadRequest(new { errors = new Dictionary<string, string> { ["_global"] = refused } });
			}

			// Logged once stored: a correction in a refused update never took effect.
			foreach (var correction in corrections)
			{
				logger.LogWarning("Configuration value clamped to its declared range: {Correction}", correction.ToString());
			}

			logger.LogInformation("Configuration updated: {Properties}", string.Join(", ", updates.Keys));
			foreach (var (key, value) in updates)
			{
				await audit.RecordPortalAsync(User, AuditActions.ConfigSet, AuditTargets.Of(AuditTargetKinds.Setting, key),
					value.GetRawText());
			}

			return Ok(OptionHelper.OptionsToConfigurationResponse(updated));
		}
		catch (JsonException ex)
		{
			logger.LogError(ex, "Error updating configuration");
			return BadRequest(new { errors = new Dictionary<string, string> { ["_global"] = ex.Message } });
		}
		catch (InvalidOperationException ex)
		{
			logger.LogError(ex, "Error updating configuration");
			return BadRequest(new { errors = new Dictionary<string, string> { ["_global"] = ex.Message } });
		}
	}

	/// <summary>
	/// What already in the world the unsaved <paramref name="updates"/> (the body <c>PATCH</c> takes) would
	/// conflict with: one report for each option they make tighter that finds something. Stores nothing.
	/// </summary>
	[HttpPost("conflicts")]
	public async Task<ActionResult<IReadOnlyList<ConfigConflictReport>>> FindConflicts(
		[FromBody] Dictionary<string, JsonElement> updates, CancellationToken cancellationToken)
	{
		var current = await config.CurrentAsync();
		var proposed = ApplyUpdates(current, updates, [], out var errors);
		if (errors.Count > 0)
		{
			return BadRequest(new { errors });
		}

		return Ok(await conflicts.FindAsync(current, proposed, cancellationToken));
	}

	/// <summary>
	/// Applies partial updates to the immutable record hierarchy. Updates are keyed by property path,
	/// e.g. "Net.Port" or "Limit.MaxLogins"; both halves match case-insensitively. A number outside the
	/// option's declared range is clamped to the bound and added to <paramref name="corrections"/>, for the caller to log once stored (#1335).
	/// </summary>
	private static SharpMUSHOptions ApplyUpdates(
		SharpMUSHOptions current,
		Dictionary<string, JsonElement> updates,
		List<ConfigBoundCorrection> corrections,
		out Dictionary<string, string> errors)
	{
		errors = new Dictionary<string, string>();
		var result = current;

		foreach (var (path, value) in updates)
		{
			switch (ApplyUpdate(result, path, value, corrections))
			{
				case SharpMUSHOptions applied:
					result = applied;
					break;
				case Error<string> error:
					errors[path] = error.Value;
					break;
			}
		}

		return result;
	}

	private static Result<SharpMUSHOptions> ApplyUpdate(
		SharpMUSHOptions current,
		string path,
		JsonElement value,
		List<ConfigBoundCorrection> corrections) =>
		ResolvePropertyPath(path) switch
		{
			// It renames stored attributes: the Database settings page changes it, as a job with a preview.
			string property when ConfigOptionWriter.DatabaseSettings.Contains(property)
				=> new Error<string>($"{ConfigMetadata.PropertyMetadata[property].Name} renames stored attributes; change it on the Database settings page."),
			// Set outside the game: the reason names where.
			string property when ConfigMetadata.PropertyMetadata[property].ReadOnly is { } setBy
				=> new Error<string>($"{ConfigMetadata.PropertyMetadata[property].Name} is read-only. {setBy}"),
			string property => ApplyValue(current, property, value, corrections),
			Error<string> error => error
		};

	private static Result<string> ResolvePropertyPath(string path)
	{
		var parts = path.Split('.', 2);
		if (parts.Length != 2)
		{
			return new Error<string>($"Invalid property path: '{path}'. Expected format: 'Category.Property'");
		}

		var category = ConfigAccessor.ResolveCategoryName(parts[0]);
		if (category is null)
		{
			return new Error<string>($"Unknown category: '{parts[0]}'");
		}

		// A property name alone identifies the property — they are unique across categories — so the
		// category half is checked rather than used, and a path naming a property that lives in another
		// category is rejected instead of being dropped on the floor.
		var property = ConfigAccessor.ResolvePropertyName(parts[1]);
		return property is null || ConfigAccessor.GetCategoryForProperty(property) != category
			? new Error<string>($"Unknown property: '{parts[1]}' in category '{category}'")
			: property;
	}

	private static Result<SharpMUSHOptions> ApplyValue(
		SharpMUSHOptions current,
		string property,
		JsonElement value,
		List<ConfigBoundCorrection> corrections)
	{
		try
		{
			return ConvertJsonElement(value, ConfigAccessor.GetPropertyType(property)!) switch
			{
				Error<string> error => new Error<string>($"Invalid value: {error.Value}"),
				None => ConfigAccessor.WithValue(current, property, null, corrections.Add),
				Converted converted => ConfigAccessor.WithValue(current, property, converted.Value, corrections.Add)
			};
		}
		// Only what reading a JsonElement and assigning it can raise. Anything else — a null
		// dereference, a missing switch arm in the generated setter — is a defect in this code, and
		// reporting it to the caller as "Invalid value" would bury it in a 400.
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException
			or OverflowException or InvalidCastException or ArgumentException or NotSupportedException)
		{
			return new Error<string>($"Invalid value: {ex.Message}");
		}
	}

	private readonly record struct Converted(object Value);

	/// <summary>The value an option is set to, null (<see cref="None"/>), or why the JSON cannot be one.</summary>
	/// <remarks>The value is wrapped: an <c>object</c> case would also match the union itself in a switch.</remarks>
	private union ConvertedValue(Converted, None, Error<string>);

	private static ConvertedValue ConvertJsonElement(JsonElement element, Type targetType)
	{
		var actualType = Nullable.GetUnderlyingType(targetType) ?? targetType;
		return actualType switch
		{
			_ when element.ValueKind == JsonValueKind.Null => NullFor(targetType),
			_ when actualType == typeof(uint) => ReadUInt32(element),
			_ when actualType == typeof(char) => ReadChar(element),
			_ => ReadValue(element, actualType, targetType) is { } value ? new Converted(value) : new None()
		};
	}

	private static ConvertedValue NullFor(Type targetType) =>
		Nullable.GetUnderlyingType(targetType) is not null || !targetType.IsValueType
			? new None()
			: new Error<string>($"Cannot set non-nullable type {targetType.Name} to null");

	// Handle negative values sent as int
	private static ConvertedValue ReadUInt32(JsonElement element) => element.ValueKind switch
	{
		JsonValueKind.Number when element.TryGetUInt32(out var uval) => new Converted(uval),
		JsonValueKind.Number when element.TryGetInt32(out var ival) && ival >= 0 => new Converted((uint)ival),
		JsonValueKind.Number => new Error<string>($"Value {element} is out of range for uint"),
		_ => new Error<string>($"Expected number, got {element.ValueKind}")
	};

	private static ConvertedValue ReadChar(JsonElement element) =>
		element.GetString() is { Length: > 0 } str
			? new Converted(str[0])
			: new Error<string>("Empty string for char");

	private static object? ReadValue(JsonElement element, Type actualType, Type targetType) => actualType switch
	{
		_ when actualType == typeof(bool) => element.GetBoolean(),
		_ when actualType == typeof(int) => element.GetInt32(),
		_ when actualType == typeof(long) => element.GetInt64(),
		_ when actualType == typeof(double) => element.GetDouble(),
		_ when actualType == typeof(float) => element.GetSingle(),
		_ when actualType == typeof(string) => element.GetString(),
		_ when actualType == typeof(string[]) => ReadStrings(element),
		_ when actualType == typeof(Dictionary<string, string[]>) => ReadStringArrays(element),
		_ => JsonSerializer.Deserialize(element.GetRawText(), targetType)
	};

	private static string[] ReadStrings(JsonElement element) =>
		element.EnumerateArray().Select(e => e.GetString()!).ToArray();

	// The indexer rather than ToDictionary: a key repeated in the JSON keeps its last value instead of
	// failing the update.
	private static Dictionary<string, string[]> ReadStringArrays(JsonElement element)
	{
		var dict = new Dictionary<string, string[]>();
		foreach (var prop in element.EnumerateObject())
		{
			dict[prop.Name] = ReadStrings(prop.Value);
		}

		return dict;
	}

	/// <summary>The most a configuration and the files it includes may hold together, in characters.</summary>
	private const int MaxImportLength = 1024 * 1024;

	[HttpPost("import")]
	public Task<ActionResult<ConfigurationResponse>> ImportConfiguration([FromBody] string configContent)
		=> ImportConfiguration(new ConfigurationImportRequest(configContent));

	/// <summary>Applies a configuration file with the files its <c>include</c> lines name, uploaded beside it.</summary>
	[HttpPost("import/files")]
	public async Task<ActionResult<ConfigurationResponse>> ImportConfiguration([FromBody] ConfigurationImportRequest request)
	{
		var includes = request.Includes ?? new Dictionary<string, string>();
		if (request.Content is null || includes.Values.Any(text => text is null))
			return BadRequest("The configuration and each included file need text.");

		if (request.Content.Length + includes.Values.Sum(text => text.Length) > MaxImportLength)
			return BadRequest("The configuration files are larger than 1 MB together.");

		try
		{
			var import = await mushCnf.ReadAsync(request.Content, includes);
			var applied = await mushCnf.ApplyAsync(import, PortalSecretAuthor.Of(User));
			await audit.RecordPortalAsync(User, AuditActions.ConfigImport, null, "mush.cnf");
			foreach (var secret in applied.StoredSecrets)
			{
				await audit.RecordPortalAsync(User, AuditActions.SecretSet, AuditTargets.Of(AuditTargetKinds.Secret, secret), "mush.cnf");
			}

			return Ok(OptionHelper.OptionsToConfigurationResponse(applied.Options));
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Error importing configuration");
			return BadRequest($"Error importing configuration: {ex.Message}");
		}
	}
}