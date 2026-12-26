using System.Text.Json;
using GeminiUsageMeter.Actions;
using GeminiUsageMeter.Models;
using GeminiUsageMeter.Services;
using GeminiUsageMeter.Widgets;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Events;
using MacroDeck.Sdk.Issues;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Variables;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using Serilog;

namespace GeminiUsageMeter;

public sealed class PluginIntegration :
	IPluginIntegration,
	IVariableProvider,
	IEventProvider,
	IIntegrationIssueProvider,
	IWidgetTypeProvider,
	IUiProvider
{
	public const string WidgetLocalId = "gemini-quota";
	public const string QuotaRefreshedEventId = "quota-refreshed";
	public const string QuotaThresholdReachedEventId = "quota-threshold-reached";

	private const string CliMissingIssueId = "agy-cli-missing";
	private const string NotSignedInIssueId = "agy-not-authenticated";

	private readonly QuotaMonitorService _monitor;
	private readonly TimeProvider _timeProvider;
	private readonly ILogger _logger;
	private readonly UiState<GeminiUsageSnapshot> _widgetState;

	private IIntegrationContext? _context;
	private string? _registeredWidgetTypeId;

	public PluginIntegration(
		QuotaMonitorService monitor,
		TimeProvider timeProvider,
		ILogger logger)
	{
		_monitor = monitor;
		_timeProvider = timeProvider;
		_logger = logger.ForContext<PluginIntegration>();
		_widgetState = new UiState<GeminiUsageSnapshot>(monitor.Current);
		Actions =
		[
			new RefreshQuotaAction(monitor),
			new ShowQuotaDetailsAction(monitor)
		];

		_monitor.SnapshotUpdated += OnSnapshotUpdated;
		_monitor.ThresholdCrossed += OnThresholdCrossed;
	}

	public IReadOnlyList<IActionDefinition> Actions { get; }

	public IReadOnlyList<VariableDefinition> Variables { get; } =
	[
		VariableDefinition.Eager("gemini_5h_used_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "five-hour-used-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.FiveHourUsed() },
		VariableDefinition.Eager("gemini_5h_remaining_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "five-hour-remaining-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.FiveHourRemaining() },
		VariableDefinition.Eager("gemini_5h_reset_minutes", VariableType.Numeric, decimalPlaces: 0)
			with { Id = "five-hour-reset-minutes", Unit = "min", DisplayName = Strings.Variables.FiveHourResetMinutes() },
		VariableDefinition.Eager("gemini_5h_reset_text", VariableType.Text)
			with { Id = "five-hour-reset-text", DisplayName = Strings.Variables.FiveHourResetText() },
		VariableDefinition.Eager("gemini_5h_burn_rate_per_hour", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "five-hour-burn-rate", Unit = "%/h", DisplayName = Strings.Variables.FiveHourBurnRate() },
		VariableDefinition.Eager("gemini_5h_runway_hours", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "five-hour-runway-hours", Unit = "h", DisplayName = Strings.Variables.FiveHourRunway() },

		VariableDefinition.Eager("gemini_weekly_used_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "weekly-used-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.WeeklyUsed() },
		VariableDefinition.Eager("gemini_weekly_remaining_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "weekly-remaining-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.WeeklyRemaining() },
		VariableDefinition.Eager("gemini_weekly_reset_minutes", VariableType.Numeric, decimalPlaces: 0)
			with { Id = "weekly-reset-minutes", Unit = "min", DisplayName = Strings.Variables.WeeklyResetMinutes() },
		VariableDefinition.Eager("gemini_weekly_reset_text", VariableType.Text)
			with { Id = "weekly-reset-text", DisplayName = Strings.Variables.WeeklyResetText() },

		VariableDefinition.Eager("gemini_3p_5h_used_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "third-party-five-hour-used-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.ThirdPartyFiveHourUsed() },
		VariableDefinition.Eager("gemini_3p_weekly_used_percent", VariableType.Numeric, decimalPlaces: 1)
			with { Id = "third-party-weekly-used-percent", Unit = "%", SemanticKind = VariableSemanticKinds.Percentage, DisplayName = Strings.Variables.ThirdPartyWeeklyUsed() },

		VariableDefinition.Eager("gemini_local_sessions_count", VariableType.Numeric, decimalPlaces: 0)
			with { Id = "local-sessions-count", DisplayName = Strings.Variables.LocalSessions() },
		VariableDefinition.Eager("gemini_quota_connected", VariableType.Boolean)
			with { Id = "quota-connected", DisplayName = Strings.Variables.Connected() },
		VariableDefinition.Eager("gemini_quota_status", VariableType.Text)
			with { Id = "quota-status", DisplayName = Strings.Variables.Status() }
	];

	public IReadOnlyList<EventDefinition> EventDefinitions { get; } =
	[
		new EventDefinition
		{
			Id = QuotaRefreshedEventId,
			Name = Strings.Events.QuotaRefreshed.Name(),
			Description = Strings.Events.QuotaRefreshed.Description(),
			PayloadParameters =
			[
				ActionParameter.Number("fiveHourUsedPercent", Strings.Variables.FiveHourUsed()),
				ActionParameter.Number("weeklyUsedPercent", Strings.Variables.WeeklyUsed())
			]
		},
		new EventDefinition
		{
			Id = QuotaThresholdReachedEventId,
			Name = Strings.Events.ThresholdReached.Name(),
			Description = Strings.Events.ThresholdReached.Description(),
			PayloadParameters =
			[
				ActionParameter.Text("bucketId", Strings.Events.ThresholdReached.BucketLabel()),
				ActionParameter.Number("usedPercent", Strings.Events.ThresholdReached.UsedLabel()),
				ActionParameter.Number("thresholdPercent", Strings.Events.ThresholdReached.ThresholdLabel())
			]
		}
	];

	public IReadOnlyList<UiSurfaceDeclaration> Surfaces { get; } =
	[
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Preview, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Dialog, SessionMode = UiSessionModes.Exclusive }
	];

	public async Task InitializeAsync(IIntegrationContext context)
	{
		_context = context;
		await _monitor.StartOrUpdateAsync(QuotaMonitorOptions.Default, CancellationToken.None);
		_logger.Information("Gemini Usage Meter initialized.");
	}

	public async Task ShutdownAsync()
	{
		_context = null;
		await _monitor.StopAsync();
	}

	public ValueTask<VariableReading> ReadAsync(string localId, CancellationToken cancellationToken = default)
	{
		var s = _monitor.Current;
		var now = _timeProvider.GetUtcNow();

		return ValueTask.FromResult(localId switch
		{
			"five-hour-used-percent" => ReadNumber(s.GeminiFiveHour?.UsedPercent),
			"five-hour-remaining-percent" => ReadNumber(s.GeminiFiveHour?.RemainingPercent),
			"five-hour-reset-minutes" => ReadResetMinutes(s.GeminiFiveHour, now),
			"five-hour-reset-text" => s.GeminiFiveHour is null
				? VariableReading.Unavailable
				: VariableReading.Of(AgyQuotaParser.FormatResetCountdown(s.GeminiFiveHour.GetTimeUntilReset(now))),
			"five-hour-burn-rate" => ReadNumber(s.Pace.FiveHourBurnRatePercentPerHour),
			"five-hour-runway-hours" => ReadNumber(s.Pace.FiveHourRunwayHours),

			"weekly-used-percent" => ReadNumber(s.GeminiWeekly?.UsedPercent),
			"weekly-remaining-percent" => ReadNumber(s.GeminiWeekly?.RemainingPercent),
			"weekly-reset-minutes" => ReadResetMinutes(s.GeminiWeekly, now),
			"weekly-reset-text" => s.GeminiWeekly is null
				? VariableReading.Unavailable
				: VariableReading.Of(AgyQuotaParser.FormatResetCountdown(s.GeminiWeekly.GetTimeUntilReset(now))),

			"third-party-five-hour-used-percent" => ReadNumber(s.ThirdPartyFiveHour?.UsedPercent),
			"third-party-weekly-used-percent" => ReadNumber(s.ThirdPartyWeekly?.UsedPercent),

			"local-sessions-count" => VariableReading.Of(s.LocalConversationsCount),
			"quota-connected" => VariableReading.Of(s.State == QuotaConnectionState.Connected),
			"quota-status" => VariableReading.Of(s.State.ToString()),
			_ => VariableReading.Unavailable
		});
	}

	public Task<IReadOnlyList<IntegrationIssue>> GetIssuesAsync(CancellationToken cancellationToken = default)
	{
		var s = _monitor.Current;
		IReadOnlyList<IntegrationIssue> issues = s.State switch
		{
			QuotaConnectionState.CliNotFound =>
			[
				new IntegrationIssue
				{
					Id = CliMissingIssueId,
					Title = Strings.Issues.CliMissingTitle(),
					Description = Strings.Issues.CliMissingDescription(),
					Severity = IntegrationIssueSeverity.Error,
					ActionLabel = Strings.Issues.RetryAction(),
					HelpUrl = new Uri("https://antigravity.google/docs/cli/reference")
				}
			],
			QuotaConnectionState.NotAuthenticated =>
			[
				new IntegrationIssue
				{
					Id = NotSignedInIssueId,
					Title = Strings.Issues.NotAuthenticatedTitle(),
					Description = Strings.Issues.NotAuthenticatedDescription(),
					Severity = IntegrationIssueSeverity.Warning,
					ActionLabel = Strings.Issues.RetryAction()
				}
			],
			_ => []
		};

		return Task.FromResult(issues);
	}

	public async Task<IssueResolution> ResolveIssueAsync(string issueId, CancellationToken cancellationToken = default)
	{
		if (issueId is not (CliMissingIssueId or NotSignedInIssueId))
		{
			return IssueResolution.Failed(Strings.Issues.UnknownIssue());
		}

		var refreshed = await _monitor.RefreshNowAsync(cancellationToken);
		return refreshed.State == QuotaConnectionState.Connected
			? IssueResolution.Ok()
			: IssueResolution.Failed(Strings.Errors.RefreshFailed());
	}

	public async Task InitializeAsync(IWidgetTypeProviderContext context, CancellationToken cancellationToken = default)
	{
		var descriptor = BuildWidgetDescriptor();
		var registration = await context.RegisterWidgetTypeAsync(descriptor, cancellationToken);
		_registeredWidgetTypeId = registration.WidgetTypeId;
	}

	public IReadOnlyList<WidgetTypeDescriptor> GetWidgetTypes() => [BuildWidgetDescriptor()];

	public Task<IUiSession?> CreateSessionAsync(UiSessionRequest request, CancellationToken cancellationToken)
	{
		var surface = request.Surface;
		var attributes = surface.Attributes;

		if (surface.Kind is UiSurfaceKinds.Widget or UiSurfaceKinds.Preview)
		{
			if (!IsOurWidgetType(attributes, UiWidgetSurfaceAttributes.WidgetType))
			{
				return Task.FromResult<IUiSession?>(null);
			}

			var isSample = attributes.TryGetValue(UiWidgetSurfaceAttributes.Sample, out var sampleEl)
				&& sampleEl.ValueKind == JsonValueKind.True;
			var state = isSample ? new UiState<GeminiUsageSnapshot>(CreateSampleSnapshot()) : _widgetState;
			var root = GeminiUsageWidgetView.Build(surface, state, _timeProvider, isSample);
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, root)));
		}

		if (surface.Kind == UiSurfaceKinds.Config &&
			attributes.TryGetValue(UiConfigSurfaceAttributes.EntryPoint, out var epEl) &&
			epEl.ValueKind == JsonValueKind.String &&
			epEl.GetString() == UiConfigEntryPoints.WidgetConfig &&
			IsOurWidgetType(attributes, UiConfigSurfaceAttributes.WidgetType))
		{
			var data = attributes.TryGetValue(UiConfigSurfaceAttributes.WidgetData, out var dataEl)
				? dataEl
				: JsonDocument.Parse(GeminiWidgetOptions.DefaultDataJson).RootElement.Clone();
			var root = GeminiUsageWidgetConfigView.Build(data, includeEditor: true);
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, root)));
		}

		if (surface.Kind == UiSurfaceKinds.Dialog &&
			attributes.TryGetValue(UiDialogSurfaceAttributes.ViewId, out var viewIdEl) &&
			viewIdEl.GetString() == ShowQuotaDetailsAction.DetailsDialogViewId)
		{
			var root = GeminiQuotaDetailsDialogView.Build(
				_widgetState,
				_timeProvider,
				() => _monitor.RefreshNowAsync(CancellationToken.None));
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, root)));
		}

		return Task.FromResult<IUiSession?>(null);
	}

	private bool IsOurWidgetType(IReadOnlyDictionary<string, JsonElement> attributes, string key)
	{
		if (!attributes.TryGetValue(key, out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
		{
			return false;
		}

		var value = typeEl.GetString();
		return string.Equals(value, _registeredWidgetTypeId, StringComparison.Ordinal)
			|| string.Equals(value, $"com.sroff.gemini-usage-meter::{WidgetLocalId}", StringComparison.Ordinal)
			|| string.Equals(value, WidgetLocalId, StringComparison.Ordinal);
	}

	private static WidgetTypeDescriptor BuildWidgetDescriptor()
		=> new(
			WidgetLocalId,
			Strings.Widget.DescriptorName(),
			Strings.Widget.DescriptorDescription(),
			DefaultData: GeminiWidgetOptions.DefaultDataJson,
			DataSchema: GeminiWidgetOptions.DataSchemaJson,
			HasConfiguration: true)
		{
			SupportsFlows = true,
			DefaultShortPressAction = new WidgetDefaultAction("show-quota-details"),
			AppearanceProperties =
			[
				WidgetAppearanceProperty.BackgroundColor,
				WidgetAppearanceProperty.Label,
				WidgetAppearanceProperty.LabelColor,
				WidgetAppearanceProperty.AccentColor
			]
		};

	private void OnSnapshotUpdated(object? sender, (GeminiUsageSnapshot Snapshot, bool PublishEvent) e)
	{
		var snapshot = e.Snapshot;
		_widgetState.Value = snapshot;
		_ = _context?.Variables.RequestRefreshAsync();

		if (e.PublishEvent && snapshot.State == QuotaConnectionState.Connected)
		{
			_context?.Events.Publish(QuotaRefreshedEventId, new Dictionary<string, object?>
			{
				["fiveHourUsedPercent"] = snapshot.GeminiFiveHour?.UsedPercent ?? 0.0,
				["weeklyUsedPercent"] = snapshot.GeminiWeekly?.UsedPercent ?? 0.0
			});
		}
	}

	private void OnThresholdCrossed(object? sender, (string BucketId, double UsedPercent, int ThresholdPercent) e)
	{
		_context?.Events.Publish(QuotaThresholdReachedEventId, new Dictionary<string, object?>
		{
			["bucketId"] = e.BucketId,
			["usedPercent"] = e.UsedPercent,
			["thresholdPercent"] = e.ThresholdPercent
		});
	}

	private static VariableReading ReadNumber(double? value)
		=> value is null ? VariableReading.Unavailable : VariableReading.Of(value.Value);

	private static VariableReading ReadResetMinutes(QuotaBucketSnapshot? bucket, DateTimeOffset now)
	{
		var remaining = bucket?.GetTimeUntilReset(now);
		return remaining is null
			? VariableReading.Unavailable
			: VariableReading.Of(Math.Ceiling(remaining.Value.TotalMinutes));
	}

	private GeminiUsageSnapshot CreateSampleSnapshot()
	{
		var now = _timeProvider.GetUtcNow();
		return new GeminiUsageSnapshot(
			QuotaConnectionState.Connected,
			now,
			new QuotaBucketSnapshot("gemini-5h", "Gemini Models", "5h", "5h", 0.76, now.AddHours(3.5)),
			new QuotaBucketSnapshot("gemini-weekly", "Gemini Models", "Weekly", "weekly", 0.91, now.AddDays(2)),
			new QuotaBucketSnapshot("3p-5h", "Claude and GPT", "5h", "5h", 1.0, null),
			new QuotaBucketSnapshot("3p-weekly", "Claude and GPT", "Weekly", "weekly", 0.38, now.AddDays(2)),
			new QuotaPaceEstimate(4.2, 18.0, 0.9, 100.0),
			14);
	}
}
