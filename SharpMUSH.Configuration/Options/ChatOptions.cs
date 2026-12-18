namespace SharpMUSH.Configuration.Options;

public record ChatOptions(
	[property: SharpConfig(
		Name = "chat_token_alias",
		Category = "Chat",
		Description = "A character that talks on a channel as well as +",
		ValidationPattern = @"^.$",
		Group = "General",
		Order = 1)]
	char ChatTokenAlias,

	[property: SharpConfig(
		Name = "use_muxcomm",
		Category = "Chat",
		Description = "Use MUX-style communication system",
		Group = "General",
		Order = 2)]
	bool UseMuxComm,

	[property: SharpConfig(
		Name = "max_channels",
		Category = "Chat",
		Description = "Maximum number of channels allowed on the MUSH",
		ValidationPattern = @"^\d+$",
		Group = "Limits",
		Order = 1,
		Min = 1,
		Max = 10000)]
	uint MaxChannels,

	[property: SharpConfig(
		Name = "max_player_chans",
		Category = "Chat",
		Description = "Maximum channels a non-staff player may own",
		ValidationPattern = @"^\d+$",
		Group = "Limits",
		Order = 2,
		Min = 0,
		Max = 100)]
	uint MaxPlayerChannels,

	[property: SharpConfig(
		Name = "chan_cost",
		Category = "Chat",
		Description = "Cost in pennies to create a new channel",
		ValidationPattern = @"^\d+$",
		Group = "Economy",
		Order = 1,
		Min = 0,
		Max = 100000,
		Unused = "SharpMUSH has no money: pennies are never counted or charged.")]
	uint ChannelCost,

	[property: SharpConfig(
		Name = "noisy_cemit",
		Category = "Chat",
		Description = "Show channel name in @cemit messages",
		Group = "Behavior",
		Order = 1)]
	bool NoisyCEmit,

	[property: SharpConfig(
		Name = "chan_title_len",
		Category = "Chat",
		Description = "Maximum length of channel titles",
		ValidationPattern = @"^\d+$",
		Group = "Limits",
		Order = 3,
		Min = 10,
		Max = 500)]
	uint ChannelTitleLength,

	// SharpMUSH extension: PennMUSH keeps no page history. On by default, so a game can turn it off; see help page log.
	[property: SharpConfig(
		Name = "page_log",
		Category = "Chat",
		Description = "Keep each player's pages so they can read their page history, in game (page/recall) and in the web portal (SharpMUSH extension)",
		Group = "Page log",
		Order = 1,
		Tooltip = "Each player can read only their own copy, in game or through the portal. Staff cannot read anyone else's.")]
	bool PageLog,

	[property: SharpConfig(
		Name = "page_log_retention_days",
		Category = "Chat",
		Description = "Days a logged page is kept before it is deleted (-1 never deletes)",
		ValidationPattern = @"^(-1|\d+)$",
		Group = "Page log",
		Order = 2,
		Min = -1,
		Max = 36500)]
	int PageLogRetentionDays
);
