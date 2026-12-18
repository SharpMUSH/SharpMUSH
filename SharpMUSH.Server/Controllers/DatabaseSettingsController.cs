using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SharpMUSH.Configuration.Options;
using SharpMUSH.Library;
using SharpMUSH.Library.API;
using SharpMUSH.Library.Authorization;
using SharpMUSH.Library.DiscriminatedUnions;
using SharpMUSH.Library.Models;
using SharpMUSH.Library.Services;
using SharpMUSH.Library.Services.Interfaces;
using SharpMUSH.Server.Authentication;

namespace SharpMUSH.Server.Controllers;

/// <summary>
/// The settings that rename stored data: the portal's side of <c>@dbconfig</c>.
///
/// Routes:
///   GET  api/admin/database-settings                         — the separators in force and the last change
///   POST api/admin/database-settings/tree-separators/preview — what a change would rename { separators }
///   POST api/admin/database-settings/tree-separators         — put them in force and start renaming { separators }
/// </summary>
[ApiController]
[Route("api/admin/database-settings")]
[Authorize(Policy = PortalPermission.ConfigAdmin)]
public class DatabaseSettingsController(
	IAttributeTreeSeparatorConversion conversion,
	IOptionsWrapper<SharpMUSHOptions> options,
	IAuditLog audit) : ControllerBase
{
	[HttpGet]
	public async Task<ActionResult<DatabaseSettingsDto>> Get(CancellationToken ct)
	{
		Response.Headers.CacheControl = "no-store";
		var change = await conversion.StatusAsync(ct);
		return Ok(new DatabaseSettingsDto(options.CurrentValue.Attribute.TreeSeparators ?? string.Empty,
			AttributeTreeSeparators.Allowed, change is null ? null : Dto(change)));
	}

	[HttpPost("tree-separators/preview")]
	public async Task<ActionResult<TreeSeparatorPreviewDto>> Preview([FromBody] TreeSeparatorsRequest request,
		CancellationToken ct)
		=> await conversion.PreviewAsync(request.Separators ?? string.Empty, ct) switch
		{
			AttributeTreeSeparatorPreview preview => Ok(new TreeSeparatorPreviewDto(preview.Separators, preview.Adding,
				preview.Objects, preview.Renames, preview.SkippedCount, [.. preview.Skipped.Select(Dto)], preview.Removing,
				preview.Uses.Count, preview.Uses.Objects,
				[.. preview.Uses.Listed.Select(use => new TreeSeparatorUseDto(use.Object, use.Attribute, use.Names))])),
			Error<string> refused => BadRequest(new ApiErrorDto(refused.Value))
		};

	[HttpPost("tree-separators")]
	public async Task<ActionResult<TreeSeparatorChangeDto>> Start([FromBody] TreeSeparatorsRequest request,
		CancellationToken ct)
	{
		var by = User.Identity?.Name is { Length: > 0 } name ? $"{name} (portal)" : "the portal";
		switch (await conversion.StartAsync(request.Separators ?? string.Empty, by, ct))
		{
			case AttributeTreeSeparatorJob job:
				await audit.RecordPortalAsync(User, AuditActions.ConfigSet,
					AuditTargets.Of(AuditTargetKinds.Setting, "attribute_tree_separators"), job.Separators);
				return Ok(Dto(job));
			case Error<string> refused:
				return Conflict(new ApiErrorDto(refused.Value));
			default:
				return StatusCode(500);
		}
	}

	private static TreeSeparatorChangeDto Dto(AttributeTreeSeparatorJob job)
		=> new(job.Separators, job.Adding, job.Running, job.Scanned, job.Total, job.Renamed, job.SkippedCount,
			[.. job.Skipped.Select(Dto)], job.StartedBy, job.StartedAt, job.FinishedAt);

	private static TreeSeparatorSkipDto Dto(AttributeTreeRenameSkip skip) => new(skip.Object, skip.Attribute, skip.Reason);
}
