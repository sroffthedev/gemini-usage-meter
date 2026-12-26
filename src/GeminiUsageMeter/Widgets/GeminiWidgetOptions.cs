using System.Text.Json;
using MacroDeck.Ui.Config;

namespace GeminiUsageMeter.Widgets;

public enum QuotaDisplayMode
{
	Used = 0,
	Remaining = 1
}

public enum QuotaFocusBucket
{
	Both = 0,
	FiveHour = 1,
	Weekly = 2
}

public enum QuotaVisualStyle
{
	Bars = 0,
	Rings = 1
}

public sealed record GeminiWidgetOptions(
	QuotaDisplayMode DisplayMode,
	QuotaFocusBucket FocusBucket,
	QuotaVisualStyle VisualStyle,
	bool ShowThirdParty,
	bool ShowResetTimers,
	UiThresholds Thresholds)
{
	public static readonly UiThresholds DefaultThresholds = new(
	[
		new UiThresholdBand("ok", "#34c759"),
		new UiThresholdBand("warn", "#ffcc00", 60),
		new UiThresholdBand("critical", "#ff3b30", 85)
	]);

	public static string DefaultDataJson => """
		{
			"displayMode": "used",
			"focusBucket": "both",
			"visualStyle": "rings",
			"showThirdParty": false,
			"showResetTimers": true
		}
		""";

	public static string DataSchemaJson => """
		{
			"type": "object",
			"properties": {
				"displayMode": { "type": "string", "enum": ["used", "remaining"] },
				"focusBucket": { "type": "string", "enum": ["both", "5h", "weekly"] },
				"visualStyle": { "type": "string", "enum": ["bars", "rings"] },
				"showThirdParty": { "type": "boolean" },
				"showResetTimers": { "type": "boolean" },
				"thresholds": { "type": "object" },
				"flows": { "type": "array" },
				"border": { "type": "object" },
				"backgroundColor": { "type": "string" },
				"label": { "type": "string" },
				"labelColor": { "type": "string" },
				"accentColor": { "type": "string" }
			}
		}
		""";

	public static GeminiWidgetOptions Read(JsonElement data)
	{
		var displayMode = ReadString(data, "displayMode") == "remaining"
			? QuotaDisplayMode.Remaining
			: QuotaDisplayMode.Used;

		var focusBucket = ReadString(data, "focusBucket") switch
		{
			"5h" => QuotaFocusBucket.FiveHour,
			"weekly" => QuotaFocusBucket.Weekly,
			_ => QuotaFocusBucket.Both
		};

		var visualStyle = ReadString(data, "visualStyle") == "rings"
			? QuotaVisualStyle.Rings
			: QuotaVisualStyle.Bars;

		var showThirdParty = ReadBool(data, "showThirdParty", defaultValue: false);
		var showResetTimers = ReadBool(data, "showResetTimers", defaultValue: true);

		UiThresholds? parsedThresholds = null;
		if (data.ValueKind == JsonValueKind.Object &&
			data.TryGetProperty("thresholds", out var rawThresholds) &&
			UiThresholds.TryParse(rawThresholds, out var parsed))
		{
			parsedThresholds = parsed;
		}

		return new GeminiWidgetOptions(
			displayMode,
			focusBucket,
			visualStyle,
			showThirdParty,
			showResetTimers,
			parsedThresholds ?? DefaultThresholds);
	}

	public static string? ReadString(JsonElement data, string key)
		=> data.ValueKind == JsonValueKind.Object &&
		   data.TryGetProperty(key, out var val) &&
		   val.ValueKind == JsonValueKind.String
			? val.GetString()
			: null;

	public static bool ReadBool(JsonElement data, string key, bool defaultValue)
		=> data.ValueKind == JsonValueKind.Object &&
		   data.TryGetProperty(key, out var val) &&
		   val.ValueKind is JsonValueKind.True or JsonValueKind.False
			? val.GetBoolean()
			: defaultValue;
}
