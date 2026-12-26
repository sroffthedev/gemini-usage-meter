using GeminiUsageMeter.Models;
using GeminiUsageMeter.Services;
using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;

namespace GeminiUsageMeter.Actions;

public sealed class RefreshQuotaAction : IActionDefinition
{
	private readonly QuotaMonitorService _monitor;

	public RefreshQuotaAction(QuotaMonitorService monitor)
	{
		_monitor = monitor;
	}

	public string Id => "refresh-quota";

	public LocalizedText Name => Strings.Actions.RefreshQuota.Name();

	public LocalizedText Description => Strings.Actions.RefreshQuota.Description();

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
			var snapshot = await _monitor.RefreshNowAsync(context.CancellationToken);
			return snapshot.State switch
			{
				QuotaConnectionState.Connected => ActionResult.Success(),
				QuotaConnectionState.CliNotFound => ActionResult.Failed(
					ActionErrorCodes.NotConnected,
					Strings.Errors.CliNotFound()),
				QuotaConnectionState.NotAuthenticated => ActionResult.Failed(
					ActionErrorCodes.PermissionDenied,
					Strings.Errors.NotAuthenticated()),
				_ => ActionResult.Failed(
					ActionErrorCodes.ProviderError,
					Strings.Errors.RefreshFailed())
			};
		}
	}
}
