using System.Text.Json;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Runtime;

namespace GeminiUsageMeter.Widgets;

internal static class GeminiUsageWidgetConfigView
{
	public static UiElement Build(JsonElement data, bool includeEditor)
	{
		var options = GeminiWidgetOptions.Read(data);

		var displayMode = new UiState<string>(options.DisplayMode == QuotaDisplayMode.Remaining ? "remaining" : "used");
		var focusBucket = new UiState<string>(options.FocusBucket switch
		{
			QuotaFocusBucket.FiveHour => "5h",
			QuotaFocusBucket.Weekly => "weekly",
			_ => "both"
		});
		var visualStyle = new UiState<string>(options.VisualStyle == QuotaVisualStyle.Rings ? "rings" : "bars");
		var showThirdParty = new UiState<bool>(options.ShowThirdParty);
		var showResetTimers = new UiState<bool>(options.ShowResetTimers);

		UiThresholds? parsedThresholds = null;
		if (data.ValueKind == JsonValueKind.Object &&
			data.TryGetProperty("thresholds", out var rawThresholds) &&
			UiThresholds.TryParse(rawThresholds, out var parsed))
		{
			parsedThresholds = parsed;
		}
		var thresholds = new UiState<UiThresholds>(parsedThresholds!);

		var flows = new UiState<JsonElement>(
			data.ValueKind == JsonValueKind.Object && data.TryGetProperty("flows", out var rawFlows)
				? rawFlows
				: JsonSerializer.SerializeToElement(Array.Empty<object>()));

		var properties = new UiWidgetProperties
		{
			Key = "properties",
			Children =
			[
				new UiChoiceInput
				{
					Key = "displayMode",
					Label = Strings.WidgetConfig.DisplayMode.Label(),
					Segmented = true,
					Binding = Bind.To(displayMode),
					Options = UiValue.Of<IReadOnlyList<UiOption>>(
					[
						UiOption.Of("used", Strings.WidgetConfig.DisplayMode.Used()),
						UiOption.Of("remaining", Strings.WidgetConfig.DisplayMode.Remaining())
					])
				},
				new UiChoiceInput
				{
					Key = "focusBucket",
					Label = Strings.WidgetConfig.FocusBucket.Label(),
					Segmented = true,
					Binding = Bind.To(focusBucket),
					Options = UiValue.Of<IReadOnlyList<UiOption>>(
					[
						UiOption.Of("both", Strings.WidgetConfig.FocusBucket.Both()),
						UiOption.Of("5h", Strings.WidgetConfig.FocusBucket.FiveHour()),
						UiOption.Of("weekly", Strings.WidgetConfig.FocusBucket.Weekly())
					])
				},
				new UiChoiceInput
				{
					Key = "visualStyle",
					Label = Strings.WidgetConfig.VisualStyle.Label(),
					Segmented = true,
					Binding = Bind.To(visualStyle),
					Options = UiValue.Of<IReadOnlyList<UiOption>>(
					[
						UiOption.Of("bars", Strings.WidgetConfig.VisualStyle.Bars()),
						UiOption.Of("rings", Strings.WidgetConfig.VisualStyle.Rings())
					])
				},
				new UiBooleanInput
				{
					Key = "showResetTimers",
					Label = Strings.WidgetConfig.ShowResetTimers.Label(),
					Binding = Bind.To(showResetTimers)
				},
				new UiBooleanInput
				{
					Key = "showThirdParty",
					Label = Strings.WidgetConfig.ShowThirdParty.Label(),
					Binding = Bind.To(showThirdParty)
				},
				new UiThresholdsInput
				{
					Key = "thresholds",
					Label = Strings.WidgetConfig.Thresholds.Label(),
					Min = 0,
					Max = 100,
					Step = 1,
					Unit = "%",
					DefaultValue = GeminiWidgetOptions.DefaultThresholds,
					SupportsReset = true,
					Binding = Bind.To(thresholds)
				},
				UiWidgetAppearance.Section(
					data,
					UiWidgetAppearanceFields.BackgroundColor
					| UiWidgetAppearanceFields.TransparentBackground
					| UiWidgetAppearanceFields.Label
					| UiWidgetAppearanceFields.LabelColor
					| UiWidgetAppearanceFields.AccentColor
					| UiWidgetAppearanceFields.Border)
			]
		};

		if (!includeEditor)
		{
			return new UiWidgetConfiguration
			{
				Key = "root",
				Properties = properties
			};
		}

		return new UiWidgetConfiguration
		{
			Key = "root",
			Properties = properties,
			Editor = new UiWidgetEditor
			{
				Key = "editor",
				Children =
				[
					new UiActionsListEditor
					{
						Key = "flows",
						Binding = Bind.To(flows),
						CanRun = true
					}
				]
			}
		};
	}
}
