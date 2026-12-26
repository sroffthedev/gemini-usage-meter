using GeminiUsageMeter.Models;
using GeminiUsageMeter.Services;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Runtime;

namespace GeminiUsageMeter.Widgets;

internal static class GeminiQuotaDetailsDialogView
{
	public static UiElement Build(
		UiState<GeminiUsageSnapshot> snapshotState,
		TimeProvider timeProvider,
		Func<Task> onRefresh)
	{
		return new UiStack
		{
			Key = "dialog-root",
			Gap = 0.04,
			Padding = UiSize.Of(0.05),
			Children =
			[
				new UiTextRun
				{
					Key = "subtitle",
					Text = UiText.From(() => BuildStatusLine(snapshotState.Value)),
					Size = 0.06,
					Role = UiComponentTextRoles.Secondary,
					MaxLines = 2
				},
				BuildSection("g5h", Strings.Widget.FiveHourTitle(), snapshotState, s => s.GeminiFiveHour, timeProvider),
				BuildSection("gwk", Strings.Widget.WeeklyTitle(), snapshotState, s => s.GeminiWeekly, timeProvider),
				BuildSection("p5h", Strings.Widget.ThirdPartyFiveHour(), snapshotState, s => s.ThirdPartyFiveHour, timeProvider),
				BuildSection("pwk", Strings.Widget.ThirdPartyWeekly(), snapshotState, s => s.ThirdPartyWeekly, timeProvider),
				new UiTextRun
				{
					Key = "pace-info",
					Text = UiText.From(() => BuildPaceInfo(snapshotState.Value)),
					Size = 0.055,
					Role = UiComponentTextRoles.Muted,
					MaxLines = 2
				},
				new UiButton
				{
					Key = "refresh-btn",
					Events = [UiEventHandler.OnAsync(UiComponentEvents.Press, _ => onRefresh())],
					Children =
					[
						new UiTextRun
						{
							Key = "refresh-lbl",
							Text = Strings.Dialog.RefreshButton(),
							Size = 0.065,
							Weight = UiComponentTextWeights.SemiBold,
							Align = UiComponentAlignments.Center
						}
					]
				}
			]
		};
	}

	private static UiStack BuildSection(
		string keyPrefix,
		MacroDeck.Localization.LocalizedText title,
		UiState<GeminiUsageSnapshot> state,
		Func<GeminiUsageSnapshot, QuotaBucketSnapshot?> selector,
		TimeProvider timeProvider)
	{
		return new UiStack
		{
			Key = $"{keyPrefix}-sec",
			Gap = 0.015,
			Children =
			[
				new UiStack
				{
					Key = $"{keyPrefix}-hdr",
					Direction = UiComponentDirections.Horizontal,
					Justify = UiComponentJustify.SpaceBetween,
					Children =
					[
						new UiTextRun
						{
							Key = $"{keyPrefix}-t",
							Text = title,
							Size = 0.065,
							Weight = UiComponentTextWeights.SemiBold
						},
						new UiTextRun
						{
							Key = $"{keyPrefix}-v",
							Text = UiText.From(() => FormatRowSummary(selector(state.Value), timeProvider)),
							Size = 0.06,
							Role = UiComponentTextRoles.Secondary,
							Align = UiComponentAlignments.End
						}
					]
				},
				new UiRangeBar
				{
					Key = $"{keyPrefix}-bar",
					MainSize = 0.03,
					Start = 0,
					End = UiValue.From(() => Math.Clamp((selector(state.Value)?.UsedPercent ?? 0.0) / 100.0, 0.0, 1.0)),
					StartColor = UiValue.From(() => ResolveColor(selector(state.Value))),
					EndColor = UiValue.From(() => ResolveColor(selector(state.Value)))
				}
			]
		};
	}

	private static string FormatRowSummary(QuotaBucketSnapshot? bucket, TimeProvider timeProvider)
	{
		if (bucket is null)
		{
			return "--";
		}

		var reset = bucket.ResetTimeUtc is not null
			? $" | ↻ {AgyQuotaParser.FormatResetCountdown(bucket.GetTimeUntilReset(timeProvider.GetUtcNow()))}"
			: string.Empty;
		return $"{bucket.UsedPercent:0.#}% used ({bucket.RemainingPercent:0.#}% left){reset}";
	}

	private static string ResolveColor(QuotaBucketSnapshot? bucket)
	{
		if (bucket is null)
		{
			return "#8e8e93";
		}

		return GeminiWidgetOptions.DefaultThresholds.ColorAt(bucket.UsedPercent) ?? "#4da3ff";
	}

	private static string BuildStatusLine(GeminiUsageSnapshot snapshot)
		=> snapshot.State switch
		{
			QuotaConnectionState.Connected => $"Updated {snapshot.UpdatedAtUtc.ToLocalTime():HH:mm:ss} · {snapshot.LocalConversationsCount} local sessions",
			QuotaConnectionState.CliNotFound => "Antigravity CLI (agy) not found in PATH or ~/.gemini/bin.",
			QuotaConnectionState.NotAuthenticated => "Not signed in. Run 'agy login' in a terminal.",
			QuotaConnectionState.Error => snapshot.ErrorDetail ?? "Failed to read Gemini quotas.",
			_ => "Reading quotas..."
		};

	private static string BuildPaceInfo(GeminiUsageSnapshot snapshot)
	{
		if (snapshot.Pace.FiveHourBurnRatePercentPerHour is > 0 && snapshot.Pace.FiveHourRunwayHours is { } runway)
		{
			return $"5h burn rate: {snapshot.Pace.FiveHourBurnRatePercentPerHour:0.#}%/h (est. runway ~{runway:0.#}h)";
		}

		return "Burn rate & runway will appear after 2+ poll samples.";
	}
}
