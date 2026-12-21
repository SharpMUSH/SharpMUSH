namespace SharpMUSH.Database.Lightning.Records;

/// <summary>One kept form, keyed by its id (see <c>LightningDatabase.Forms.cs</c>).</summary>
public sealed record FormRecord
{
	public string Button { get; init; } = "";
	public List<FormFieldRecord> Fields { get; init; } = [];
	/// <summary>The command a <c>form()</c> runs; null for a <c>formtrigger()</c>.</summary>
	public string? Command { get; init; }
	/// <summary>The object a <c>formtrigger()</c> queues, as an objid; null for a <c>form()</c>.</summary>
	public string? Target { get; init; }
	public string? Attribute { get; init; }
	public string Author { get; init; } = "";
	/// <summary>The lock key the sender must pass, bound to objids; null for anyone.</summary>
	public string? Lock { get; init; }
}

/// <summary>One field of a <see cref="FormRecord"/>.</summary>
public sealed record FormFieldRecord
{
	public string Kind { get; init; } = "text";
	public string Label { get; init; } = "";
	public List<string>? Choices { get; init; }
	public bool? Required { get; init; }
	public int? Min { get; init; }
	public int? Max { get; init; }
	public string? Placeholder { get; init; }
	public string? Value { get; init; }
	public string? Hint { get; init; }
	public int? Width { get; init; }
	/// <summary>What each choice sends, in order; null when each sends its own words.</summary>
	public List<string>? Values { get; init; }
	/// <summary>The object of the attribute that checks the answer, as an objid; null for none.</summary>
	public string? CheckObject { get; init; }
	public string? CheckAttribute { get; init; }
}
