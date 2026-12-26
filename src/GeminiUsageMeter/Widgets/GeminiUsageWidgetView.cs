using System.Globalization;
using System.Text.Json;
using GeminiUsageMeter.Models;
using GeminiUsageMeter.Services;
using MacroDeck.Localization;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;

namespace GeminiUsageMeter.Widgets;

internal static class GeminiUsageWidgetView
{
	private const string TrackHex = "#2a2d35";

	public static UiElement Build(
		UiSurface surface,
		UiState<GeminiUsageSnapshot> snapshotState,
		TimeProvider timeProvider,
		bool isSample)
	{
		var data = surface.Attributes.TryGetValue(UiWidgetSurfaceAttributes.Data, out var rawData)
			? rawData
			: JsonDocument.Parse(GeminiWidgetOptions.DefaultDataJson).RootElement.Clone();
		var options = GeminiWidgetOptions.Read(data);
		var appearance = UiWidgetAppearance.Read(data);
		var safeArea = UiWidgetSafeArea.For(surface);

		var rootContent = new UiResponsive
		{
			Key = "responsive",
			Fill = true,
			Default = BuildColumnsTile(snapshotState, options, appearance, timeProvider, isSample, compact: true),
			Variants =
			[
				new UiResponsiveVariant
				{
					MinWidth = 1.6,
					MinHeight = 1.6,
					Content = BuildColumnsTile(snapshotState, options, appearance, timeProvider, isSample, compact: false)
				},
				new UiResponsiveVariant
				{
					MinWidth = 1.6,
					Content = BuildWideTile(snapshotState, options, appearance, timeProvider, isSample)
				},
				new UiResponsiveVariant
				{
					MinHeight = 1.6,
					Content = BuildTallTile(snapshotState, options, appearance, timeProvider, isSample)
				}
			]
		};

		return new UiStack
		{
			Key = "root",
			Padding = safeArea,
			Background = appearance.BackgroundColor ?? string.Empty,
			Children = [rootContent]
		};
	}

	private static UiStack BuildColumnsTile(
		UiState<GeminiUsageSnapshot> state,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample,
		bool compact)
	{
		var columns = new List<UiElement>();

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.FiveHour)
		{
			columns.Add(BuildColumn("g5h", Strings.Widget.FiveHourTitle(), state, s => s.GeminiFiveHour, options, appearance, timeProvider, isSample, compact));
		}

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.Weekly)
		{
			columns.Add(BuildColumn("gwk", Strings.Widget.WeeklyTitle(), state, s => s.GeminiWeekly, options, appearance, timeProvider, isSample, compact));
		}

		// Show Claude/GPT only on large tiles (2x2+), never on compact 1x1 tiles.
		if (options.ShowThirdParty && !compact)
		{
			var thirdPartySelector = options.FocusBucket == QuotaFocusBucket.Weekly
				? (Func<GeminiUsageSnapshot, QuotaBucketSnapshot?>)(s => s.ThirdPartyWeekly)
				: (s => s.ThirdPartyFiveHour);
			var thirdPartyLabel = options.FocusBucket == QuotaFocusBucket.Weekly
				? Strings.Widget.ThirdPartyWeekly()
				: Strings.Widget.ThirdPartyFiveHour();
			columns.Add(BuildColumn("p3", thirdPartyLabel, state, thirdPartySelector, options, appearance, timeProvider, isSample, compact));
		}

		return new UiStack
		{
			Key = compact ? "cols-compact" : "cols-large",
			Justify = UiComponentJustify.SpaceBetween,
			Gap = compact ? 0.02 : 0.025,
			Children =
			[
				new UiStack
				{
					Key = "cols-row",
					Direction = UiComponentDirections.Horizontal,
					Fill = true,
					Gap = compact ? 0.035 : 0.05,
					Children = columns
				},
				BuildUpdatedFooter(state, timeProvider, isSample, compact ? 0.075 : 0.06)
			]
		};
	}

	private static UiStack BuildWideTile(
		UiState<GeminiUsageSnapshot> state,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample)
	{
		var brandText = string.IsNullOrWhiteSpace(appearance.Label)
			? Strings.Widget.DefaultTitle()
			: (UiText)appearance.Label;

		var children = new List<UiElement>
		{
			new UiStack
			{
				Key = "brand",
				MainSize = 0.22,
				Justify = UiComponentJustify.Center,
				Align = UiComponentAlignments.Center,
				Gap = 0.015,
				Children =
				[
					new UiTextRun
					{
						Key = "brand-lbl",
						Text = brandText,
						Size = 0.075,
						MinSize = 0.055,
						Weight = UiComponentTextWeights.SemiBold,
						Color = appearance.LabelColor ?? string.Empty,
						Role = UiComponentTextRoles.Secondary,
						Align = UiComponentAlignments.Center,
						MaxLines = 1
					}
				]
			}
		};

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.FiveHour)
		{
			children.Add(BuildWideColumn("g5h", "5h", state, s => s.GeminiFiveHour, options, appearance, timeProvider, isSample));
		}

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.Weekly)
		{
			children.Add(BuildWideColumn("gwk", "7d", state, s => s.GeminiWeekly, options, appearance, timeProvider, isSample));
		}

		if (options.ShowThirdParty)
		{
			children.Add(BuildWideColumn("p3", "Claude", state, s => s.ThirdPartyFiveHour, options, appearance, timeProvider, isSample));
		}

		return new UiStack
		{
			Key = "wide",
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Gap = 0.04,
			Children = children
		};
	}

	private static UiStack BuildTallTile(
		UiState<GeminiUsageSnapshot> state,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample)
	{
		var rows = new List<UiElement>();

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.FiveHour)
		{
			rows.Add(BuildTallRow("g5h", Strings.Widget.FiveHourTitle(), state, s => s.GeminiFiveHour, options, appearance, timeProvider, isSample));
		}

		if (options.FocusBucket is QuotaFocusBucket.Both or QuotaFocusBucket.Weekly)
		{
			rows.Add(BuildTallRow("gwk", Strings.Widget.WeeklyTitle(), state, s => s.GeminiWeekly, options, appearance, timeProvider, isSample));
		}

		if (options.ShowThirdParty)
		{
			rows.Add(BuildTallRow("p3", Strings.Widget.ThirdPartyFiveHour(), state, s => s.ThirdPartyFiveHour, options, appearance, timeProvider, isSample));
		}

		rows.Add(BuildUpdatedFooter(state, timeProvider, isSample, 0.06));

		return new UiStack
		{
			Key = "tall",
			Justify = UiComponentJustify.SpaceBetween,
			Gap = 0.025,
			Children = rows
		};
	}

	private static UiStack BuildColumn(
		string keyPrefix,
		LocalizedText title,
		UiState<GeminiUsageSnapshot> state,
		Func<GeminiUsageSnapshot, QuotaBucketSnapshot?> selector,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample,
		bool compact)
	{
		var titleSize = compact ? 0.085 : 0.075;
		var resetSize = compact ? 0.075 : 0.065;

		UiElement body = options.VisualStyle == QuotaVisualStyle.Rings
			? new UiLayer
			{
				Key = $"{keyPrefix}-ring-box",
				Fill = true,
				Children =
				[
					new UiGauge
					{
						Key = $"{keyPrefix}-gauge",
						Fill = true,
						StartAngle = 0d,
						EndAngle = 360d,
						Thickness = UiLength.OfParent(0.14, 0.015),
						TrackColor = TrackHex,
						Level = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
						LevelColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
					},
					new UiStack
					{
						Key = $"{keyPrefix}-center",
						Justify = UiComponentJustify.Center,
						Align = UiComponentAlignments.Center,
						Children =
						[
							new UiTextRun
							{
								Key = $"{keyPrefix}-pct",
								Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
								Size = UiLength.OfParent(0.24, 0.03),
								MinSize = 0.08,
								Weight = UiComponentTextWeights.Bold,
								Align = UiComponentAlignments.Center,
								MaxLines = 1
							}
						]
					}
				]
			}
			: new UiStack
			{
				Key = $"{keyPrefix}-bar-box",
				Fill = true,
				Justify = UiComponentJustify.Center,
				Gap = 0.03,
				Children =
				[
					new UiTextRun
					{
						Key = $"{keyPrefix}-pct",
						Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
						Size = compact ? 0.17 : 0.15,
						MinSize = 0.09,
						Weight = UiComponentTextWeights.Bold,
						Align = UiComponentAlignments.Center,
						MaxLines = 1
					},
					new UiRangeBar
					{
						Key = $"{keyPrefix}-bar",
						MainSize = compact ? 0.085 : 0.075,
						Thickness = compact ? 0.085 : 0.075,
						Start = 0,
						End = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
						StartColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance)),
						EndColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
					}
				]
			};

		var children = new List<UiElement>
		{
			new UiTextRun
			{
				Key = $"{keyPrefix}-title",
				Text = title,
				Size = titleSize,
				MinSize = 0.055,
				Weight = UiComponentTextWeights.Medium,
				Role = UiComponentTextRoles.Secondary,
				Align = UiComponentAlignments.Center,
				MaxLines = 1
			},
			body
		};

		if (options.ShowResetTimers)
		{
			children.Add(new UiTextRun
			{
				Key = $"{keyPrefix}-rst",
				Text = UiText.From(() => FormatResetShort(selector(state.Value), timeProvider, isSample)),
				Size = resetSize,
				MinSize = 0.05,
				Role = UiComponentTextRoles.Muted,
				Align = UiComponentAlignments.Center,
				MaxLines = 1
			});
		}

		return new UiStack
		{
			Key = $"{keyPrefix}-col",
			Fill = true,
			Justify = UiComponentJustify.SpaceBetween,
			Gap = 0.015,
			Children = children
		};
	}

	private static UiStack BuildWideColumn(
		string keyPrefix,
		string shortLabel,
		UiState<GeminiUsageSnapshot> state,
		Func<GeminiUsageSnapshot, QuotaBucketSnapshot?> selector,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample)
	{
		UiElement visual = options.VisualStyle == QuotaVisualStyle.Rings
			? new UiLayer
			{
				Key = $"{keyPrefix}-wring",
				Fill = true,
				Children =
				[
					new UiGauge
					{
						Key = $"{keyPrefix}-wgauge",
						Fill = true,
						StartAngle = 0d,
						EndAngle = 360d,
						Thickness = UiLength.OfParent(0.14, 0.015),
						TrackColor = TrackHex,
						Level = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
						LevelColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
					},
					new UiStack
					{
						Key = $"{keyPrefix}-wcenter",
						Justify = UiComponentJustify.Center,
						Align = UiComponentAlignments.Center,
						Children =
						[
							new UiTextRun
							{
								Key = $"{keyPrefix}-wpct",
								Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
								Size = UiLength.OfParent(0.24, 0.03),
								MinSize = 0.08,
								Weight = UiComponentTextWeights.Bold,
								Align = UiComponentAlignments.Center,
								MaxLines = 1
							}
						]
					}
				]
			}
			: new UiStack
			{
				Key = $"{keyPrefix}-wbar-box",
				Fill = true,
				Justify = UiComponentJustify.Center,
				Gap = 0.025,
				Children =
				[
					new UiTextRun
					{
						Key = $"{keyPrefix}-wpct",
						Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
						Size = 0.17,
						MinSize = 0.09,
						Weight = UiComponentTextWeights.Bold,
						Align = UiComponentAlignments.Center,
						MaxLines = 1
					},
					new UiRangeBar
					{
						Key = $"{keyPrefix}-wbar",
						MainSize = 0.08,
						Thickness = 0.08,
						Start = 0,
						End = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
						StartColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance)),
						EndColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
					}
				]
			};

		return new UiStack
		{
			Key = $"{keyPrefix}-wcol",
			Fill = true,
			Justify = UiComponentJustify.SpaceBetween,
			Gap = 0.015,
			Children =
			[
				visual,
				new UiTextRun
				{
					Key = $"{keyPrefix}-wsub",
					Text = UiText.From(() =>
					{
						var rst = FormatResetShort(selector(state.Value), timeProvider, isSample);
						return string.IsNullOrEmpty(rst) ? shortLabel : $"{shortLabel} · {rst}";
					}),
					Size = 0.075,
					MinSize = 0.05,
					Role = UiComponentTextRoles.Muted,
					Align = UiComponentAlignments.Center,
					MaxLines = 1
				}
			]
		};
	}

	private static UiStack BuildTallRow(
		string keyPrefix,
		LocalizedText title,
		UiState<GeminiUsageSnapshot> state,
		Func<GeminiUsageSnapshot, QuotaBucketSnapshot?> selector,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance,
		TimeProvider timeProvider,
		bool isSample)
	{
		if (options.VisualStyle == QuotaVisualStyle.Bars)
		{
			var barChildren = new List<UiElement>
			{
				new UiStack
				{
					Key = $"{keyPrefix}-tbar-hdr",
					Direction = UiComponentDirections.Horizontal,
					Justify = UiComponentJustify.SpaceBetween,
					Align = UiComponentAlignments.Center,
					Children =
					[
						new UiTextRun
						{
							Key = $"{keyPrefix}-ttitle",
							Text = title,
							Size = 0.08,
							MinSize = 0.055,
							Weight = UiComponentTextWeights.Medium,
							Role = UiComponentTextRoles.Secondary,
							MaxLines = 1
						},
						new UiTextRun
						{
							Key = $"{keyPrefix}-tpct",
							Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
							Size = 0.11,
							MinSize = 0.075,
							Weight = UiComponentTextWeights.Bold,
							Align = UiComponentAlignments.End,
							MaxLines = 1
						}
					]
				},
				new UiRangeBar
				{
					Key = $"{keyPrefix}-tbar",
					MainSize = 0.06,
					Thickness = 0.06,
					Start = 0,
					End = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
					StartColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance)),
					EndColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
				}
			};

			if (options.ShowResetTimers)
			{
				barChildren.Add(new UiTextRun
				{
					Key = $"{keyPrefix}-trst",
					Text = UiText.From(() => FormatResetShort(selector(state.Value), timeProvider, isSample)),
					Size = 0.065,
					MinSize = 0.045,
					Role = UiComponentTextRoles.Muted,
					MaxLines = 1
				});
			}

			return new UiStack
			{
				Key = $"{keyPrefix}-trow",
				Fill = true,
				Justify = UiComponentJustify.Center,
				Gap = 0.015,
				Children = barChildren
			};
		}

		return new UiStack
		{
			Key = $"{keyPrefix}-trow",
			Fill = true,
			Direction = UiComponentDirections.Horizontal,
			Align = UiComponentAlignments.Center,
			Gap = 0.04,
			Children =
			[
				new UiLayer
				{
					Key = $"{keyPrefix}-tring",
					MainSize = 0.42,
					Children =
					[
						new UiGauge
						{
							Key = $"{keyPrefix}-tgauge",
							Fill = true,
							StartAngle = 0d,
							EndAngle = 360d,
							Thickness = UiLength.OfParent(0.14, 0.015),
							TrackColor = TrackHex,
							Level = UiValue.From(() => GetDisplayFraction(selector(state.Value), options.DisplayMode)),
							LevelColor = UiValue.From(() => ResolveColor(selector(state.Value), options, appearance))
						},
						new UiStack
						{
							Key = $"{keyPrefix}-tcenter",
							Justify = UiComponentJustify.Center,
							Align = UiComponentAlignments.Center,
							Children =
							[
								new UiTextRun
								{
									Key = $"{keyPrefix}-tpct",
									Text = UiText.From(() => FormatPercentText(selector(state.Value), options.DisplayMode)),
									Size = UiLength.OfParent(0.24, 0.03),
									MinSize = 0.075,
									Weight = UiComponentTextWeights.Bold,
									Align = UiComponentAlignments.Center,
									MaxLines = 1
								}
							]
						}
					]
				},
				new UiStack
				{
					Key = $"{keyPrefix}-tinfo",
					Fill = true,
					Justify = UiComponentJustify.Center,
					Gap = 0.01,
					Children =
					[
						new UiTextRun
						{
							Key = $"{keyPrefix}-ttitle",
							Text = title,
							Size = 0.08,
							MinSize = 0.055,
							Weight = UiComponentTextWeights.Medium,
							Role = UiComponentTextRoles.Secondary,
							MaxLines = 1
						},
						new UiTextRun
						{
							Key = $"{keyPrefix}-trst",
							Text = UiText.From(() => FormatResetShort(selector(state.Value), timeProvider, isSample)),
							Size = 0.07,
							MinSize = 0.05,
							Role = UiComponentTextRoles.Muted,
							MaxLines = 1
						}
					]
				}
			]
		};
	}

	private static UiTextRun BuildUpdatedFooter(
		UiState<GeminiUsageSnapshot> state,
		TimeProvider timeProvider,
		bool isSample,
		double size)
	{
		return new UiTextRun
		{
			Key = "updated",
			Text = UiText.From(() => FormatUpdatedFooter(state.Value, timeProvider, isSample)),
			Size = size,
			MinSize = 0.045,
			Role = UiComponentTextRoles.Muted,
			Align = UiComponentAlignments.Center,
			MaxLines = 1
		};
	}

	private static double GetDisplayFraction(QuotaBucketSnapshot? bucket, QuotaDisplayMode mode)
	{
		if (bucket is null)
		{
			return 0.0;
		}

		var pct = mode == QuotaDisplayMode.Used ? bucket.UsedPercent : bucket.RemainingPercent;
		return Math.Clamp(pct / 100.0, 0.0, 1.0);
	}

	private static string FormatPercentText(QuotaBucketSnapshot? bucket, QuotaDisplayMode mode)
	{
		if (bucket is null)
		{
			return "--";
		}

		var pct = mode == QuotaDisplayMode.Used ? bucket.UsedPercent : bucket.RemainingPercent;
		return string.Format(CultureInfo.InvariantCulture, "{0:0}%", Math.Round(pct));
	}

	private static string ResolveColor(
		QuotaBucketSnapshot? bucket,
		GeminiWidgetOptions options,
		UiWidgetAppearanceValues appearance)
	{
		if (bucket is null)
		{
			return "#8e8e93";
		}

		return options.Thresholds.ColorAt(bucket.UsedPercent)
			?? appearance.AccentColor
			?? "#34c759";
	}

	private static string FormatResetShort(
		QuotaBucketSnapshot? bucket,
		TimeProvider timeProvider,
		bool isSample)
	{
		if (bucket is null)
		{
			return "--";
		}

		if (bucket.ResetTimeUtc is null)
		{
			// Keep a non-empty placeholder so columns without an active reset stay vertically aligned.
			return "Ready";
		}

		var now = isSample ? bucket.ResetTimeUtc.Value.AddHours(-3).AddMinutes(-21) : timeProvider.GetUtcNow();
		if (isSample && bucket.Window == "weekly")
		{
			now = bucket.ResetTimeUtc.Value.AddDays(-6).AddHours(-22);
		}

		return AgyQuotaParser.FormatResetCountdown(bucket.GetTimeUntilReset(now));
	}

	private static string FormatUpdatedFooter(
		GeminiUsageSnapshot snapshot,
		TimeProvider timeProvider,
		bool isSample)
	{
		if (snapshot.State == QuotaConnectionState.CliNotFound)
		{
			return "agy CLI missing";
		}

		if (snapshot.State == QuotaConnectionState.NotAuthenticated)
		{
			return "Run agy login";
		}

		if (snapshot.State == QuotaConnectionState.Error)
		{
			return "Retry needed";
		}

		if (isSample)
		{
			return "Updated 1m ago";
		}

		var elapsed = timeProvider.GetUtcNow() - snapshot.UpdatedAtUtc;
		if (elapsed.TotalMinutes < 1)
		{
			return "Updated just now";
		}

		if (elapsed.TotalHours < 1)
		{
			return $"Updated {(int)elapsed.TotalMinutes}m ago";
		}

		return $"Updated {(int)elapsed.TotalHours}h ago";
	}
}
