using System.Text.Json;
using GeminiUsageMeter.Models;
using GeminiUsageMeter.Services;
using MacroDeck.Plugin.Protocol.Capabilities.Actions;
using MacroDeck.Plugin.Protocol.Capabilities.Issues;
using MacroDeck.Plugin.Protocol.Capabilities.Variables;
using MacroDeck.Plugin.Testing;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Model.Surfaces;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace GeminiUsageMeter.Tests;

[TestFixture]
public sealed class AgyQuotaParserTests
{
	private const string SampleAgyJson = """
	{
	  "conversation_id": "",
	  "status": "SUCCESS",
	  "command": {
	    "name": "usage",
	    "data": {
	      "groups": [
	        {
	          "name": "Gemini Models",
	          "buckets": [
	            {
	              "id": "gemini-weekly",
	              "name": "Weekly Limit Remaining",
	              "window": "weekly",
	              "remaining_fraction": 0.76,
	              "reset_time": "2026-12-28T22:53:14Z"
	            },
	            {
	              "id": "gemini-5h",
	              "name": "Five Hour Limit Remaining",
	              "window": "5h",
	              "remaining_fraction": 0.91,
	              "reset_time": "2026-12-27T01:11:15Z"
	            }
	          ]
	        },
	        {
	          "name": "Claude and GPT models",
	          "buckets": [
	            {
	              "id": "3p-weekly",
	              "name": "Weekly Limit Remaining",
	              "window": "weekly",
	              "remaining_fraction": 0.38,
	              "reset_time": "2026-12-28T23:33:13Z"
	            },
	            {
	              "id": "3p-5h",
	              "name": "Five Hour Limit Remaining",
	              "window": "5h",
	              "remaining_fraction": 1.0
	            }
	          ]
	        }
	      ]
	    }
	  }
	}
	""";

	[Test]
	public void Parses_five_hour_weekly_and_third_party_percentages()
	{
		var now = new DateTimeOffset(2026, 12, 26, 21, 0, 0, TimeSpan.Zero);
		var snapshot = AgyQuotaParser.Parse(SampleAgyJson, now, localConversationsCount: 7);

		Assert.That(snapshot.State, Is.EqualTo(QuotaConnectionState.Connected));
		Assert.That(snapshot.LocalConversationsCount, Is.EqualTo(7));
		Assert.That(snapshot.GeminiFiveHour, Is.Not.Null);
		Assert.That(snapshot.GeminiFiveHour!.UsedPercent, Is.EqualTo(9.0).Within(0.01));
		Assert.That(snapshot.GeminiFiveHour.RemainingPercent, Is.EqualTo(91.0).Within(0.01));
		Assert.That(snapshot.GeminiWeekly, Is.Not.Null);
		Assert.That(snapshot.GeminiWeekly!.UsedPercent, Is.EqualTo(24.0).Within(0.01));
		Assert.That(snapshot.GeminiWeekly.RemainingPercent, Is.EqualTo(76.0).Within(0.01));
		Assert.That(snapshot.ThirdPartyWeekly!.UsedPercent, Is.EqualTo(62.0).Within(0.01));
		Assert.That(snapshot.ThirdPartyFiveHour!.UsedPercent, Is.EqualTo(0.0).Within(0.01));
	}

	[Test]
	public void Formats_reset_countdowns_cleanly()
	{
		Assert.That(AgyQuotaParser.FormatResetCountdown(null), Is.EqualTo("--"));
		Assert.That(AgyQuotaParser.FormatResetCountdown(TimeSpan.Zero), Is.EqualTo("0m"));
		Assert.That(AgyQuotaParser.FormatResetCountdown(TimeSpan.FromMinutes(42)), Is.EqualTo("42m"));
		Assert.That(AgyQuotaParser.FormatResetCountdown(TimeSpan.FromHours(3) + TimeSpan.FromMinutes(15)), Is.EqualTo("3h 15m"));
		Assert.That(AgyQuotaParser.FormatResetCountdown(TimeSpan.FromDays(2) + TimeSpan.FromHours(4)), Is.EqualTo("2d 4h"));
	}
}

[TestFixture]
public sealed class PluginIntegrationTests
{
	private sealed class FakeAgyCliReader : IAgyCliReader
	{
		public GeminiUsageSnapshot NextSnapshot { get; set; } = CreateConnectedSnapshot(0.75, 0.90);

		public Task<GeminiUsageSnapshot> ReadQuotaAsync(string? customExecutablePath, CancellationToken cancellationToken)
			=> Task.FromResult(NextSnapshot);

		public static GeminiUsageSnapshot CreateConnectedSnapshot(double fiveHourRemaining, double weeklyRemaining)
		{
			var now = new DateTimeOffset(2026, 12, 26, 21, 0, 0, TimeSpan.Zero);
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Connected,
				now,
				new QuotaBucketSnapshot("gemini-5h", "Gemini Models", "5h", "5h", fiveHourRemaining, now.AddHours(4)),
				new QuotaBucketSnapshot("gemini-weekly", "Gemini Models", "Weekly", "weekly", weeklyRemaining, now.AddDays(2)),
				new QuotaBucketSnapshot("3p-5h", "Claude and GPT", "5h", "5h", 1.0, null),
				new QuotaBucketSnapshot("3p-weekly", "Claude and GPT", "Weekly", "weekly", 0.5, now.AddDays(2)),
				new QuotaPaceEstimate(null, null, null, null),
				5);
		}
	}

	private static (PluginTestHarness Harness, FakeAgyCliReader Reader) CreateHarness()
	{
		var reader = new FakeAgyCliReader();
		var harness = PluginTestHarness.Create(builder =>
		{
			builder.UseLocalization(Strings.LocalizationCatalog);
			builder.Services.AddSingleton(TimeProvider.System);
			builder.Services.AddSingleton<IAgyCliReader>(reader);
			builder.Services.AddSingleton<QuotaMonitorService>();
			builder.RegisterIntegration<PluginIntegration>();
		});
		return (harness, reader);
	}

	[Test]
	public async Task Variables_report_used_and_remaining_percentages()
	{
		var (harness, _) = CreateHarness();
		await using var _ = harness;
		await harness.InitializeIntegrationsAsync();

		var fiveHourUsed = (await harness.Variables.GetAsync("five-hour-used-percent")).DataAs<VariableReadingDto>();
		var fiveHourLeft = (await harness.Variables.GetAsync("five-hour-remaining-percent")).DataAs<VariableReadingDto>();
		var weeklyUsed = (await harness.Variables.GetAsync("weekly-used-percent")).DataAs<VariableReadingDto>();
		var connected = (await harness.Variables.GetAsync("quota-connected")).DataAs<VariableReadingDto>();

		Assert.That(fiveHourUsed!.Value.Number, Is.EqualTo(25.0).Within(0.01));
		Assert.That(fiveHourLeft!.Value.Number, Is.EqualTo(75.0).Within(0.01));
		Assert.That(weeklyUsed!.Value.Number, Is.EqualTo(10.0).Within(0.01));
		Assert.That(connected!.Value.Boolean, Is.True);
	}

	[Test]
	public async Task Refresh_action_returns_success_when_connected_and_failed_when_cli_missing()
	{
		var (harness, reader) = CreateHarness();
		await using var _ = harness;
		await harness.InitializeIntegrationsAsync();

		var okOutcome = await harness.Actions.ExecuteAsync("refresh-quota", new Dictionary<string, object?>());
		Assert.That(okOutcome.Succeeded, Is.True);

		reader.NextSnapshot = new GeminiUsageSnapshot(
			QuotaConnectionState.CliNotFound,
			DateTimeOffset.UtcNow,
			null,
			null,
			null,
			null,
			new QuotaPaceEstimate(null, null, null, null),
			0,
			"Not found");

		// Wait past manual refresh cooldown is not needed if we test via integration directly or wait?
		// Actually QuotaMonitorService has a 5s manual cooldown ONLY when previously Connected;
		// Wait: since it was Connected, let's verify Issue reporting works after StartOrUpdateAsync.
		var monitor = harness.Services.GetRequiredService<QuotaMonitorService>();
		await monitor.StartOrUpdateAsync(QuotaMonitorOptions.Default, CancellationToken.None);

		var issues = (await harness.Issues.GetIssuesAsync()).DataAs<IssueListResult>();
		Assert.That(issues!.Issues.Any(i => i.Id == "agy-cli-missing"), Is.True);

		var failOutcome = await harness.Actions.ExecuteAsync("refresh-quota", new Dictionary<string, object?>());
		Assert.That(failOutcome.Succeeded, Is.False);
	}

	[Test]
	public async Task Widget_type_registers_and_ui_provider_serves_widget_and_config()
	{
		var (harness, _) = CreateHarness();
		await using var _ = harness;
		await harness.InitializeIntegrationsAsync();

		var integration = harness.Services.GetRequiredService<PluginIntegration>();
		var widgetTypes = integration.GetWidgetTypes();
		Assert.That(widgetTypes.Count, Is.EqualTo(1));
		Assert.That(widgetTypes[0].Id, Is.EqualTo(PluginIntegration.WidgetLocalId));
		Assert.That(widgetTypes[0].DefaultShortPressAction?.ActionId, Is.EqualTo("show-quota-details"));

		var widgetSession = await integration.CreateSessionAsync(new UiSessionRequest
		{
			UiModelVersion = 1,
			Surface = new UiSurface
			{
				Kind = UiSurfaceKinds.Widget,
				SessionMode = UiSessionModes.Shared,
				Attributes = new Dictionary<string, JsonElement>
				{
					[UiWidgetSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(PluginIntegration.WidgetLocalId),
					[UiWidgetSurfaceAttributes.Data] = JsonDocument.Parse(Widgets.GeminiWidgetOptions.DefaultDataJson).RootElement.Clone()
				}
			}
		}, CancellationToken.None);

		Assert.That(widgetSession, Is.Not.Null);
		Assert.That(widgetSession!.BuildTree().Root, Is.Not.Null);
		await widgetSession.DisposeAsync();

		var configSession = await integration.CreateSessionAsync(new UiSessionRequest
		{
			UiModelVersion = 1,
			Surface = new UiSurface
			{
				Kind = UiSurfaceKinds.Config,
				SessionMode = UiSessionModes.Exclusive,
				Attributes = new Dictionary<string, JsonElement>
				{
					[UiConfigSurfaceAttributes.EntryPoint] = JsonSerializer.SerializeToElement(UiConfigEntryPoints.WidgetConfig),
					[UiConfigSurfaceAttributes.WidgetType] = JsonSerializer.SerializeToElement(PluginIntegration.WidgetLocalId),
					[UiConfigSurfaceAttributes.WidgetData] = JsonDocument.Parse(Widgets.GeminiWidgetOptions.DefaultDataJson).RootElement.Clone()
				}
			}
		}, CancellationToken.None);

		Assert.That(configSession, Is.Not.Null);
		Assert.That(configSession!.BuildTree().Root, Is.Not.Null);
		await configSession.DisposeAsync();
	}
}

[TestFixture]
public sealed class LocalizationTests
{
	[Test]
	public void Catalog_contains_english_and_french_with_matching_keys()
	{
		Assert.That(Strings.LocalizationCatalog.Scope, Is.EqualTo("plugin:com.sroff.gemini-usage-meter"));
		Assert.That(Strings.LocalizationCatalog.Cultures, Does.Contain("en"));
		Assert.That(Strings.LocalizationCatalog.Cultures, Does.Contain("fr"));

		var enKeys = Strings.LocalizationCatalog.KeysOf("en").ToHashSet();
		var frKeys = Strings.LocalizationCatalog.KeysOf("fr").ToHashSet();
		Assert.That(frKeys, Is.SupersetOf(enKeys));
	}
}
