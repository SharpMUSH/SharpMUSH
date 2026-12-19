using SharpMUSH.Library.Models.Packages;
using SharpMUSH.Library.Services;

namespace SharpMUSH.Tests.Packages;

/// <summary>
/// Unit tests for the application package kind (decision 20.22): a
/// <c>kind: application</c> manifest registers a portal application, owns no
/// objects, and may carry <c>{{?configure}}</c> refs in its application fields.
/// </summary>
public class ApplicationPackageManifestTests
{
	private readonly PackageManifestService _service = new();

	private const string ValidApplication =
		"""
		format: 1.1
		package: chargen-app
		version: 1.0.0
		kind: application
		description: "Registers the chargen form as a portal page."
		depends:
		  - chargen: ">=1.0 <2.0"
		configure:
		  access:
		    label: "Minimum role"
		    type: string
		    default: player
		application:
		  slug: chargen
		  display_name: Character Application
		  icon: assignment_ind
		  type: page
		  schema_url: http/chargen/schema
		  submit_route: http/chargen
		  minimum_role: "{{?access}}"
		  nav_placement: main
		  order: 50
		""";

	[Test]
	public async Task ValidApplicationPackage_Parses()
	{
		var result = _service.ParseManifest(ValidApplication);

		var parsed = result.Expect<ParsedPackageManifest>();
		var (manifest, warnings) = parsed;

		await Assert.That(manifest.Kind).IsEqualTo(PackageKind.Application);
		await Assert.That(manifest.Objects.Count).IsEqualTo(0);
		await Assert.That(warnings.Count).IsEqualTo(0);

		var app = manifest.Application!;
		await Assert.That(app.Slug).IsEqualTo("chargen");
		await Assert.That(app.DisplayName).IsEqualTo("Character Application");
		await Assert.That(app.Kind).IsEqualTo(PackageApplicationDisplay.Page);
		await Assert.That(app.SchemaUrl).IsEqualTo("http/chargen/schema");
		await Assert.That(app.SubmitRoute).IsEqualTo("http/chargen");
		await Assert.That(app.MinimumRole).IsEqualTo("{{?access}}");
		await Assert.That(app.NavPlacement).IsEqualTo("main");
		await Assert.That(app.Order).IsEqualTo(50);
	}

	[Test]
	public async Task ApplicationWithoutScopeOrOobPackage_LeavesThemUnset()
	{
		var app = _service.ParseManifest(ValidApplication).Expect<ParsedPackageManifest>().Manifest.Application!;

		await Assert.That(app.Scope).IsNull();
		await Assert.That(app.OobPackage).IsNull();
		await Assert.That(app.Permission).IsNull();
	}

	[Test]
	public async Task ApplicationNavUrl_Parses()
	{
		var parsed = _service.ParseManifest(
			"""
			format: 1.1
			package: jobs-app
			version: 1.0.0
			kind: application
			application:
			  slug: jobs
			  display_name: Jobs
			  schema_url: http/jobs/schema
			  minimum_role: player
			  nav_placement: Support
			  nav_url: http/jobs/nav
			""").Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Count).IsEqualTo(0).Because("nav_url is a known application key");
		await Assert.That(parsed.Manifest.Application!.NavUrl).IsEqualTo("http/jobs/nav");
	}

	private const string BoardsWithUnread =
		"""
		format: "{0}"
		package: boards-app
		title: "Boards in the portal"
		version: 1.0.0
		kind: application
		application:
		  slug: boards
		  display_name: Boards
		  schema_url: http/boards/schema
		  minimum_role: player
		  nav_placement: Community
		  type: {1}
		  unread_url: http/boards/unread
		""";

	[Test]
	public async Task ApplicationUnreadUrl_ParsesFromFormat131()
	{
		var parsed = _service.ParseManifest(string.Format(BoardsWithUnread, "1.31", "page")).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Count).IsEqualTo(0).Because("unread_url is a known application key");
		await Assert.That(parsed.Manifest.Application!.UnreadUrl).IsEqualTo("http/boards/unread");
	}

	[Test]
	public async Task ApplicationUnreadUrl_BeforeFormat131_IsIgnoredWithAWarning()
	{
		var parsed = _service.ParseManifest(string.Format(BoardsWithUnread, "1.30", "page")).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Any(w => w.Path == "application.unread_url")).IsTrue();
		await Assert.That(parsed.Manifest.Application!.UnreadUrl).IsNull();
	}

	[Test]
	public async Task ApplicationUnreadUrl_BeforeFormat131_IsIgnoredWithAWarning_WhateverItHolds()
	{
		var yaml = string.Format(BoardsWithUnread, "1.30", "page").Replace("unread_url: http/boards/unread", "unread_url: [http/boards/unread]");

		var parsed = _service.ParseManifest(yaml).Expect<ParsedPackageManifest>();

		await Assert.That(parsed.Warnings.Any(w => w.Path == "application.unread_url")).IsTrue();
		await Assert.That(parsed.Manifest.Application!.UnreadUrl).IsNull();
	}

	[Test]
	public async Task ApplicationUnreadUrl_OnAWidget_IsRefused()
	{
		var failure = _service.ParseManifest(string.Format(BoardsWithUnread, "1.31", "widget")).Expect<PackageManifestFailure>();

		await Assert.That(failure.Errors.Any(e => e.Path == "application.unread_url")).IsTrue();
	}

	[Test]
	public async Task ApplicationPermission_ParsesLiteralAndConfigureRef()
	{
		var literal = _service.ParseManifest(
			"""
			format: 1.1
			package: jobs-app
			version: 1.0.0
			kind: application
			application:
			  slug: jobs-staff
			  display_name: Job Queue
			  schema_url: http/jobs/schema
			  minimum_role: player
			  permission: jobs.staff
			""").Expect<ParsedPackageManifest>();

		await Assert.That(literal.Warnings.Count).IsEqualTo(0);
		await Assert.That(literal.Manifest.Application!.Permission).IsEqualTo("jobs.staff");

		var configured = _service.ParseManifest(
			"""
			format: 1.1
			package: jobs-app
			version: 1.0.0
			kind: application
			configure:
			  staff_scope:
			    label: "Permission that opens the queue"
			    type: string
			    default: jobs.staff
			application:
			  slug: jobs-staff
			  display_name: Job Queue
			  schema_url: http/jobs/schema
			  permission: "{{?staff_scope}}"
			""").Expect<ParsedPackageManifest>();

		await Assert.That(configured.Warnings.Count).IsEqualTo(0);
		await Assert.That(configured.Manifest.Application!.Permission).IsEqualTo("{{?staff_scope}}");
	}

	[Test]
	public async Task ApplicationScopeAndOobPackage_Parse()
	{
		var result = _service.ParseManifest(
			"""
			format: 1.1
			package: weather-app
			version: 1.0.0
			kind: application
			depends:
			  - weather: ">=1.0"
			application:
			  slug: weather
			  display_name: Weather
			  type: widget
			  scope: play
			  zones: [RightSidebar]
			  schema_url: http/weather/schema
			  oob_package: weather.now
			  minimum_role: player
			  order: 30
			""");

		var (manifest, warnings) = result.Expect<ParsedPackageManifest>();

		await Assert.That(warnings.Count).IsEqualTo(0);
		await Assert.That(manifest.Application!.Scope).IsEqualTo("play");
		await Assert.That(manifest.Application!.OobPackage).IsEqualTo("weather.now");
	}

	[Test]
	public async Task SoftcodeIsTheDefaultKind()
	{
		var result = _service.ParseManifest(
			"""
			package: plain
			version: 1.0.0
			objects:
			  - ref: room
			    type: room
			    name: A Room
			""");

		var parsed = result.Expect<ParsedPackageManifest>();
		await Assert.That(parsed.Manifest.Kind).IsEqualTo(PackageKind.Softcode);
		await Assert.That(parsed.Manifest.Application).IsNull();
	}

	[Test]
	public async Task ApplicationPackage_WithObjects_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: bad-app
			version: 1.0.0
			kind: application
			application:
			  slug: bad-app
			  display_name: Bad
			  schema_url: http/bad/schema
			objects:
			  - ref: room
			    type: room
			    name: A Room
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Path == "objects")).IsTrue();
	}

	[Test]
	public async Task ApplicationPackage_MissingApplicationBlock_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: no-block
			version: 1.0.0
			kind: application
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Path == "application")).IsTrue();
	}

	[Test]
	public async Task SoftcodePackage_WithApplicationBlock_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: misplaced
			version: 1.0.0
			application:
			  slug: misplaced
			  display_name: Nope
			  schema_url: http/x/schema
			objects:
			  - ref: room
			    type: room
			    name: A Room
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e =>
			e.Path == "application" && e.Message.Contains("kind: application"))).IsTrue();
	}

	[Test]
	public async Task ApplicationPackage_UndeclaredConfigureRef_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: undeclared
			version: 1.0.0
			kind: application
			application:
			  slug: undeclared
			  display_name: Undeclared
			  schema_url: http/x/schema
			  minimum_role: "{{?mystery}}"
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Message.Contains("{{?mystery}}"))).IsTrue();
	}

	[Test]
	public async Task ApplicationPackage_InvalidLiteralRole_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: badrole
			version: 1.0.0
			kind: application
			application:
			  slug: badrole
			  display_name: Bad Role
			  schema_url: http/x/schema
			  minimum_role: superuser
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Path == "application.minimum_role")).IsTrue();
	}

	[Test]
	public async Task ApplicationPackage_InvalidType_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: badtype
			version: 1.0.0
			kind: application
			application:
			  slug: badtype
			  display_name: Bad Type
			  type: dashboard
			  schema_url: http/x/schema
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Path == "application.type")).IsTrue();
	}

	[Test]
	public async Task ApplicationSlug_DefaultsToPackageId()
	{
		var result = _service.ParseManifest(
			"""
			package: my-widget
			version: 1.0.0
			kind: application
			application:
			  display_name: My Widget
			  type: widget
			  schema_url: http/widget/schema
			  zones: [MainContent, RightSidebar]
			""");

		var parsed = result.Expect<ParsedPackageManifest>();
		var app = parsed.Manifest.Application!;
		await Assert.That(app.Slug).IsEqualTo("my-widget");
		await Assert.That(app.Kind).IsEqualTo(PackageApplicationDisplay.Widget);
		await Assert.That(app.Zones.Count).IsEqualTo(2);
	}

	[Test]
	public async Task InvalidKind_IsRejected()
	{
		var result = _service.ParseManifest(
			"""
			package: weird
			version: 1.0.0
			kind: managed
			objects:
			  - ref: room
			    type: room
			    name: A Room
			""");

		var failure = result.Expect<PackageManifestFailure>();
		await Assert.That(failure.Errors.Any(e => e.Path == "kind")).IsTrue();
	}
}
