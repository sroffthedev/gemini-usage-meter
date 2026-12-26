using GeminiUsageMeter.Services;
using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Ui;

namespace GeminiUsageMeter.Actions;

public sealed class ShowQuotaDetailsAction : IActionDefinition
{
	public const string DetailsDialogViewId = "gemini-quota-details";

	private readonly QuotaMonitorService _monitor;

	public ShowQuotaDetailsAction(QuotaMonitorService monitor)
	{
		_monitor = monitor;
	}

	public string Id => "show-quota-details";

	public LocalizedText Name => Strings.Actions.ShowDetails.Name();

	public LocalizedText Description => Strings.Actions.ShowDetails.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } = [];

	public IActionExecutor CreateExecutor() => new Executor(_monitor);

	private sealed class Executor : IActionExecutor
	{
		private readonly QuotaMonitorService _monitor;

		public Executor(QuotaMonitorService monitor)
		{
			_monitor = monitor;
		}

		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			await _monitor.RefreshNowAsync(context.CancellationToken);

			if (context.Ui is null)
			{
				return ActionResult.Success();
			}

			var opened = await context.Ui.ShowModalAsync(
				context.OriginClientId,
				new ModalDefinition
				{
					ViewId = DetailsDialogViewId,
					Title = Strings.Dialog.Title()
				},
				context.CancellationToken);

			return opened
				? ActionResult.Success()
				: ActionResult.Failed(ActionErrorCodes.ProviderError, Strings.Errors.ModalUnavailable());
		}
	}
}
