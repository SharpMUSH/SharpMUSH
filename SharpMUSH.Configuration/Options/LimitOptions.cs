namespace SharpMUSH.Configuration.Options;

public record LimitOptions(
	[property: SharpConfig(
		Name = "max_aliases",
		Category = "Limit",
		Description = "Maximum number of aliases a player can have",
		ValidationPattern = @"^\d+$",
		Group = "Players",
		Order = 1,
		Min = 1,
		Max = 1000)]
	uint MaxAliases,

	[property: SharpConfig(
		Name = "max_dbref",
		Dbref = true,
		Category = "Limit",
		Description = "Maximum database reference number (highest object number)",
		ValidationPattern = @"^\d*$",
		Group = "Database",
		Order = 1,
		Min = 0,
		Max = 2147483647)]
	uint? MaxDbReference,

	[property: SharpConfig(
		Name = "max_attrs_per_obj",
		Category = "Limit",
		Description = "Maximum number of attributes per object, branches included",
		ValidationPattern = @"^\d+$",
		Group = "Database",
		Order = 2,
		Min = 10,
		Max = 1000000)]
	uint MaxAttributesPerObj,

	[property: SharpConfig(
		Name = "max_logins",
		Category = "Limit",
		Description = "Most connections with a player logged in at once; past it only wizards and Login power holders may log in (0 for no limit)",
		ValidationPattern = @"^\d+$",
		Group = "Connections",
		Order = 1,
		Min = 0,
		Max = 10000)]
	uint MaxLogins,

	[property: SharpConfig(
		Name = "max_guests",
		Category = "Limit",
		Description = "Maximum number of guest characters (-1 for unlimited)",
		ValidationPattern = @"^(-1|\d+)$",
		Group = "Connections",
		Order = 2,
		Min = -1,
		Max = 1000)]
	int MaxGuests,

	[property: SharpConfig(
		Name = "max_named_qregs",
		Category = "Limit",
		Description = "Maximum number of named Q-registers per player",
		ValidationPattern = @"^\d+$",
		Group = "Players",
		Order = 3,
		Min = 0,
		Max = 1000,
		Unused = "Named registers are not counted: the bundled packages set hundreds in one queue entry.")]
	uint MaxNamedQRegisters,

	[property: SharpConfig(
		Name = "connect_fail_limit",
		Category = "Limit",
		Description = "Number of failed connects before IP is temporarily banned",
		ValidationPattern = @"^\d+$",
		Group = "Connections",
		Order = 3,
		Min = 1,
		Max = 100)]
	uint ConnectFailLimit,

	[property: SharpConfig(
		Name = "idle_timeout",
		Category = "Limit",
		Description = "Seconds before connected players are considered idle",
		ValidationPattern = @"^\d+$",
		Group = "Connections",
		Order = 4,
		Min = 0,
		Max = 86400)]
	uint IdleTimeout,

	[property: SharpConfig(
		Name = "unconnected_idle_timeout",
		Category = "Limit",
		Description = "Seconds before unconnected sessions are dropped (0 for no limit)",
		ValidationPattern = @"^\d+$",
		Group = "Connections",
		Order = 5,
		Min = 0,
		Max = 3600)]
	uint UnconnectedIdleTimeout,

	[property: SharpConfig(
		Name = "keepalive_timeout",
		Category = "Limit",
		Description = "Seconds a KEEPALIVE player's telnet connection may go without output before it is sent a NOP",
		ValidationPattern = @"^\d+$",
		Group = "Connections",
		Order = 6,
		Min = 30,
		Max = 7200)]
	uint KeepaliveTimeout,

	[property: SharpConfig(
		Name = "whisper_loudness",
		Category = "Limit",
		Description = "Distance whispers can be heard",
		ValidationPattern = @"^\d+$",
		Group = "Communication",
		Order = 1,
		Min = 0,
		Max = 100)]
	uint WhisperLoudness,

	[property: SharpConfig(
		Name = "starting_quota",
		Category = "Limit",
		Description = "Initial quota given to new players",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 2,
		Min = 0,
		Max = 100000)]
	uint StartingQuota,

	[property: SharpConfig(
		Name = "starting_money",
		Category = "Limit",
		Description = "Initial money given to new players",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 3,
		Min = 0,
		Max = 1000000,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint StartingMoney,

	[property: SharpConfig(
		Name = "paycheck",
		Category = "Limit",
		Description = "Money given to players when they connect",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 4,
		Min = 0,
		Max = 100000,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint Paycheck,

	[property: SharpConfig(
		Name = "guest_paycheck",
		Category = "Limit",
		Description = "Money given to guest players when they connect",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 5,
		Min = 0,
		Max = 100000,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint GuestPaycheck,

	[property: SharpConfig(
		Name = "max_pennies",
		Category = "Limit",
		Description = "Maximum money a player can have",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 6,
		Min = 0,
		Max = 2147483647,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint MaxPennies,

	[property: SharpConfig(
		Name = "max_guest_pennies",
		Category = "Limit",
		Description = "Maximum money a guest can have",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 7,
		Min = 0,
		Max = 2147483647,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint MaxGuestPennies,

	[property: SharpConfig(
		Name = "max_parents",
		Category = "Limit",
		Description = "Maximum inheritance chain depth for objects",
		ValidationPattern = @"^\d+$",
		Group = "Database",
		Order = 4,
		Min = 1,
		Max = 100)]
	uint MaxParents,

	[property: SharpConfig(
		Name = "mail_limit",
		Category = "Limit",
		Description = "Maximum number of mail messages the folder new mail arrives in may hold (per folder, not a ceiling on all of a player's mail)",
		ValidationPattern = @"^\d+$",
		Group = "Players",
		Order = 4,
		Min = 0,
		Max = 100000)]
	uint MailLimit,

	[property: SharpConfig(
		Name = "max_depth",
		Category = "Limit",
		Description = "Maximum nesting depth for function calls",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 1,
		Min = 10,
		Max = 1000)]
	uint MaxDepth,

	[property: SharpConfig(
		Name = "player_queue_limit",
		Category = "Limit",
		Description = "Maximum commands a player can queue",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 5,
		Min = 1,
		Max = 10000)]
	uint PlayerQueueLimit,

	[property: SharpConfig(
		Name = "queue_loss",
		Category = "Limit",
		Description = "Chance, one in this many, that a queued command costs a penny",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 6,
		Min = 0,
		Max = 100,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint QueueLoss,

	[property: SharpConfig(
		Name = "queue_chunk",
		Category = "Limit",
		Description = "Number of queued commands processed at once",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 7,
		Min = 1,
		Max = 1000,
		Unused = "The scheduler does not run queued commands in batches, so there is no batch size to set.")]
	uint QueueChunk,

	[property: SharpConfig(
		Name = "function_recursion_limit",
		Category = "Limit",
		Description = "Maximum recursion depth for functions",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 2,
		Min = 10,
		Max = 10000)]
	uint FunctionRecursionLimit,

	[property: SharpConfig(
		Name = "function_invocation_limit",
		Category = "Limit",
		Description = "Maximum number of function calls per command",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 3,
		Min = 100,
		Max = 1000000)]
	uint FunctionInvocationLimit,

	[property: SharpConfig(
		Name = "call_limit",
		Category = "Limit",
		Description = "Maximum nested function calls per evaluation",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 4,
		Min = 10,
		Max = 10000)]
	uint CallLimit,

	[property: SharpConfig(
		Name = "player_name_len",
		Category = "Limit",
		Description = "Maximum length of player names",
		ValidationPattern = @"^\d+$",
		Group = "Players",
		Order = 2,
		Min = 3,
		Max = 100)]
	uint PlayerNameLen,

	[property: SharpConfig(
		Name = "queue_entry_cpu_time",
		Category = "Limit",
		Description = "Elapsed execution limit per queued command (milliseconds including I/O; 0 means unlimited)",
		ValidationPattern = @"^\d+$",
		Group = "Performance",
		Order = 8,
		Min = 0,
		Max = 3600000)]
	uint QueueEntryCpuTime,

	[property: SharpConfig(
		Name = "use_quota",
		Category = "Limit",
		Description = "Enable quota system for object creation",
		Group = "Economy",
		Order = 1)]
	bool UseQuota,

	[property: SharpConfig(
		Name = "chunk_migrate",
		Category = "Limit",
		Description = "Number of objects to migrate per database optimization cycle",
		ValidationPattern = @"^\d+$",
		Group = "Database",
		Order = 5,
		Min = 1,
		Max = 10000,
		Unused = "There is no PennMUSH chunk cache: every attribute is in the database file.")]
	uint ChunkMigrate,

	[property: SharpConfig(
		Name = "max_attribute_value_length",
		Category = "Limit",
		Description = "Maximum byte length for attribute values",
		ValidationPattern = @"^\d+$",
		Group = "Database",
		Order = 3,
		Min = 100,
		Max = 1000000)]
	uint MaxAttributeValueLength)
{
	/// <summary>Default elapsed execution limit, in milliseconds, including asynchronous I/O.</summary>
	public const uint DefaultQueueEntryCpuTime = 2000;

	/// <summary>Default longest attribute value on an object a wizard owns, in bytes (2 MiB).</summary>
	public const uint DefaultMaxWizardAttributeValueLength = 2097152;

	[SharpConfig(Name = "max_wizard_attribute_value_length", Category = "Limit", Description = "Maximum byte length for attribute values on objects owned by a wizard. If max_attribute_value_length is larger, that is used instead", Group = "Database", Order = 4, Min = 100, Max = 5242880)]
	public uint MaxWizardAttributeValueLength { get; init; } = DefaultMaxWizardAttributeValueLength;

	[SharpConfig(Name = "global_queue_limit", Category = "Limit", Description = "Maximum admitted jobs across all queues, including running jobs", Group = "Performance", Order = 9, Min = 1, Max = 1000000)]
	public uint GlobalQueueLimit { get; init; } = 10000u;

	/// <summary>Default output ceiling for guests, in UTF-16 code units.</summary>
	public const uint DefaultGuestOutputLimit = 65536;

	[SharpConfig(Name = "guest_output_limit", Category = "Limit", Description = "Maximum characters one function may produce for a guest", Group = "Input and output", Order = 6, Min = 1024, Max = 5242880)]
	public uint GuestOutputLimit { get; init; } = DefaultGuestOutputLimit;

	/// <summary>The most characters one line or one function result may have for anyone.</summary>
	public const uint MaximumTextLength = 5242880;

	/// <summary>Default longest line a guest, or a connection not logged in, may send.</summary>
	public const uint DefaultGuestInputLimit = 8192;

	/// <summary>Default lines a guest, or a connection not logged in, may send in a minute.</summary>
	public const uint DefaultGuestInputRate = 120;

	/// <summary>Default characters a guest may send other people in a minute.</summary>
	public const uint DefaultGuestOutputRate = 50000;

	[SharpConfig(Name = "input_limit", Category = "Limit", Description = "Maximum characters in one line a player sends; a longer one is refused. A role or @throttle may set another", Group = "Input and output", Order = 1, Min = 128, Max = 5242880)]
	public uint InputLimit { get; init; } = MaximumTextLength;

	[SharpConfig(Name = "guest_input_limit", Category = "Limit", Description = "Maximum characters in one line a guest, or a connection not logged in, sends", Group = "Input and output", Order = 2, Min = 128, Max = 5242880)]
	public uint GuestInputLimit { get; init; } = DefaultGuestInputLimit;

	[SharpConfig(Name = "input_rate", Category = "Limit", Description = "Maximum lines a player may send in a minute (0 for no limit). A role or @throttle may set another", Group = "Input and output", Order = 3, Min = 0, Max = 1000000000)]
	public uint InputRate { get; init; }

	[SharpConfig(Name = "guest_input_rate", Category = "Limit", Description = "Maximum lines a guest, or a connection not logged in, may send in a minute (0 for no limit)", Group = "Input and output", Order = 4, Min = 0, Max = 1000000000)]
	public uint GuestInputRate { get; init; } = DefaultGuestInputRate;

	[SharpConfig(Name = "output_limit", Category = "Limit", Description = "Maximum characters one function may produce for a player; past it the function returns #-1 OUTPUT EXCEEDED MAXIMUM SIZE. A role or @throttle may set another", Group = "Input and output", Order = 5, Min = 1024, Max = 5242880)]
	public uint OutputLimit { get; init; } = MaximumTextLength;

	[SharpConfig(Name = "output_rate", Category = "Limit", Description = "Maximum characters a player's commands and code may send other people in a minute (0 for no limit); a line to a whole room counts once. A role or @throttle may set another", Group = "Input and output", Order = 7, Min = 0, Max = 1000000000)]
	public uint OutputRate { get; init; }

	[SharpConfig(Name = "guest_output_rate", Category = "Limit", Description = "Maximum characters a guest's commands and code may send other people in a minute (0 for no limit)", Group = "Input and output", Order = 8, Min = 0, Max = 1000000000)]
	public uint GuestOutputRate { get; init; } = DefaultGuestOutputRate;

	/// <summary>
	/// Default burst of typed lines one connection may hold, matching PennMUSH's
	/// <c>COMMAND_BURST_SIZE</c> (<c>hdrs/conf.h:99</c>).
	/// </summary>
	public const uint DefaultCommandBurstSize = 100;

	[SharpConfig(Name = "command_burst_size", Category = "Limit", Description = "Maximum typed lines one connection may have admitted and unfinished; typed input is never charged to the owner queue", Group = "Performance", Order = 10, Min = 1, Max = 1000000)]
	public uint CommandBurstSize { get; init; } = DefaultCommandBurstSize;

	/// <summary>Default number of images one character's profile gallery may hold.</summary>
	public const uint DefaultMaxGalleryImages = 50;

	[SharpConfig(Name = "max_gallery_images", Category = "Limit", Description = "Maximum number of images one character's profile gallery may hold; an upload past it is refused", Group = "Players", Order = 5, Min = 1, Max = 1000)]
	public uint MaxGalleryImages { get; init; } = DefaultMaxGalleryImages;

	/// <summary>Default seconds since a player's last input after which @push treats them as away.</summary>
	public const uint DefaultPushIdleSeconds = 300;

	[SharpConfig(Name = "push_idle_seconds", Category = "Limit", Description = "Seconds without input after which @push treats a player with no portal tab in view as away and notifies their devices", Group = "Players", Order = 6, Min = 0, Max = 86400)]
	public uint PushIdleSeconds { get; init; } = DefaultPushIdleSeconds;

	/// <summary>Default number of push notifications one player may be sent in a minute.</summary>
	public const uint DefaultPushLimit = 10;

	[SharpConfig(Name = "push_limit", Category = "Limit", Description = "Maximum push notifications @push sends one player in a minute; past it @push outputs limited", Group = "Players", Order = 7, Min = 1, Max = 1000)]
	public uint PushLimit { get; init; } = DefaultPushLimit;

	/// <summary>Default number of browsers one account may turn push notifications on in.</summary>
	public const uint DefaultPushDevices = 10;

	[SharpConfig(Name = "push_devices", Category = "Limit", Description = "Maximum browsers one account may turn push notifications on in; each @push sends one request per browser", Group = "Players", Order = 8, Min = 1, Max = 1000)]
	public uint PushDevices { get; init; } = DefaultPushDevices;

	/// <summary>Default memory memo() answers may take, in bytes (16 MiB).</summary>
	public const uint DefaultMemoMaxBytes = 16 * 1024 * 1024;

	[SharpConfig(Name = "memo_max_bytes", Category = "Limit", Description = "Memory memo() may keep answers in, in bytes; past it the least recently used answers are dropped (0 keeps none)", Group = "Performance", Order = 11, Min = 0, Max = 1073741824)]
	public uint MemoMaxBytes { get; init; } = DefaultMemoMaxBytes;

	/// <summary>Default number of answers memo() keeps.</summary>
	public const uint DefaultMemoMaxEntries = 10000;

	[SharpConfig(Name = "memo_max_entries", Category = "Limit", Description = "Answers memo() may keep; past it the least recently used answers are dropped (0 keeps none)", Group = "Performance", Order = 12, Min = 0, Max = 10000000)]
	public uint MemoMaxEntries { get; init; } = DefaultMemoMaxEntries;

	/// <summary>Default seconds a memo() answer is kept (an hour).</summary>
	public const uint DefaultMemoWindow = 3600;

	[SharpConfig(Name = "memo_window", Category = "Limit", Description = "Seconds a memo() answer is kept at most; an attribute it read changing drops it sooner (0 for no time limit)", Group = "Performance", Order = 13, Min = 0, Max = 2592000)]
	public uint MemoWindow { get; init; } = DefaultMemoWindow;
}
