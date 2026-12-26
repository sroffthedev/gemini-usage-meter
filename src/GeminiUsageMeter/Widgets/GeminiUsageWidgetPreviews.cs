using System.Text.Json;
using GeminiUsageMeter.Models;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Previews;
using MacroDeck.Ui.Runtime;

namespace GeminiUsageMeter.Widgets;

internal static class GeminiUsageWidgetPreviews
{
	[UiPreview("Gemini Usage (Rings)", Profile = UiPreviewProfiles.Widget)]
	public static UiElement RingsNormal()
		=> BuildSample(QuotaVisualStyle.Rings, 0.76, 0.96, showThirdParty: false);

	[UiPreview("Gemini Usage (Bars)", Profile = UiPreviewProfiles.Widget)]
	public static UiElement BarsNormal()
		=> BuildSample(QuotaVisualStyle.Bars, 0.76, 0.96, showThirdParty: false);

	[UiPreview("Gemini Usage (3 Columns)", Profile = UiPreviewProfiles.Widget)]
	public static UiElement ThreeColumns()
		=> BuildSample(QuotaVisualStyle.Rings, 0.76, 0.96, showThirdParty: true);

	private static UiElement BuildSample(
		QuotaVisualStyle style,
		double fiveHourRemaining,
		double weeklyRemaining,
		bool showThirdParty)
	{
		var now = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);
		var sample = new GeminiUsageSnapshot(
			QuotaConnectionState.Connected,
			now,
			new QuotaBucketSnapshot("gemini-5h", "Gemini Models", "5h", "5h", fiveHourRemaining, now.AddHours(3).AddMinutes(21)),
			new QuotaBucketSnapshot("gemini-weekly", "Gemini Models", "Weekly", "weekly", weeklyRemaining, now.AddDays(6).AddHours(22)),
			new QuotaBucketSnapshot("3p-5h", "Claude and GPT", "5h", "5h", 0.77, now.AddHours(2)),
			new QuotaBucketSnapshot("3p-weekly", "Claude and GPT", "Weekly", "weekly", 0.38, now.AddDays(2)),
			new QuotaPaceEstimate(4.5, 16.0, 0.8, 110.0),
			12);

		var data = JsonSerializer.SerializeToElement(new
		{
			displayMode = "used",
			focusBucket = "both",
			visualStyle = style == QuotaVisualStyle.Rings ? "rings" : "bars",
			showThirdParty,
			showResetTimers = true
		});

		var surface = new UiSurface
		{
			Kind = UiSurfaceKinds.Preview,
			SessionMode = UiSessionModes.Shared,
			Attributes = new Dictionary<string, JsonElement>
			{
				[UiWidgetSurfaceAttributes.Data] = data,
				[UiWidgetSurfaceAttributes.Sample] = JsonSerializer.SerializeToElement(true)
			}
		};

		return GeminiUsageWidgetView.Build(surface, new UiState<GeminiUsageSnapshot>(sample), TimeProvider.System, isSample: true);
	}
}
