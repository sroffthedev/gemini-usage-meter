using GeminiUsageMeter.Models;
using MacroDeck.Sdk.Logging;
using Serilog;

namespace GeminiUsageMeter.Services;

public sealed record QuotaMonitorOptions(
	TimeSpan PollInterval,
	int AlertThresholdPercent,
	string? CustomAgyPath)
{
	public static readonly QuotaMonitorOptions Default = new(
		TimeSpan.FromSeconds(60),
		80,
		null);
}

public sealed class QuotaMonitorService : IAsyncDisposable
{
	private sealed record SamplePoint(
		DateTimeOffset TimestampUtc,
		double? FiveHourUsedPercent,
		double? WeeklyUsedPercent);

	private static readonly TimeSpan PaceWindow = TimeSpan.FromMinutes(30);
	private static readonly TimeSpan MinManualRefreshGap = TimeSpan.FromSeconds(5);

	private readonly IAgyCliReader _reader;
	private readonly TimeProvider _timeProvider;
	private readonly ILogger _logger;
	private readonly FailureEpisodeTracker _failureTracker = new();
	private readonly Lock _gate = new();
	private readonly SemaphoreSlim _refreshLock = new(1, 1);
	private readonly List<SamplePoint> _history = [];

	private QuotaMonitorOptions _options = QuotaMonitorOptions.Default;
	private GeminiUsageSnapshot _current;
	private DateTimeOffset _lastManualRefreshUtc = DateTimeOffset.MinValue;
	private bool _fiveHourAlertRaised;
	private bool _weeklyAlertRaised;
	private CancellationTokenSource? _loopCts;
	private Task? _loopTask;

	public QuotaMonitorService(
		IAgyCliReader reader,
		TimeProvider timeProvider,
		ILogger logger)
	{
		_reader = reader;
		_timeProvider = timeProvider;
		_logger = logger.ForContext<QuotaMonitorService>();
		_current = GeminiUsageSnapshot.Empty(timeProvider.GetUtcNow());
	}

	public event EventHandler<(GeminiUsageSnapshot Snapshot, bool PublishEvent)>? SnapshotUpdated;

	public event EventHandler<(string BucketId, double UsedPercent, int ThresholdPercent)>? ThresholdCrossed;

	public GeminiUsageSnapshot Current
	{
		get
		{
			lock (_gate)
			{
				return _current;
			}
		}
	}

	public QuotaMonitorOptions Options
	{
		get
		{
			lock (_gate)
			{
				return _options;
			}
		}
	}

	public async Task StartOrUpdateAsync(
		QuotaMonitorOptions options,
		CancellationToken cancellationToken)
	{
		lock (_gate)
		{
			_options = options;
		}

		await StopLoopAsync();

		_loopCts = new CancellationTokenSource();
		var token = _loopCts.Token;

		await RefreshInternalAsync(isManual: false, publishEvent: false, cancellationToken);
		_loopTask = Task.Run(() => RunPollLoopAsync(token), token);
	}

	public Task StopAsync() => StopLoopAsync();

	public async Task<GeminiUsageSnapshot> RefreshNowAsync(CancellationToken cancellationToken)
	{
		var now = _timeProvider.GetUtcNow();
		lock (_gate)
		{
			if (now - _lastManualRefreshUtc < MinManualRefreshGap &&
				_current.State == QuotaConnectionState.Connected)
			{
				return _current;
			}

			_lastManualRefreshUtc = now;
		}

		return await RefreshInternalAsync(isManual: true, publishEvent: true, cancellationToken);
	}

	private async Task RunPollLoopAsync(CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			var interval = Options.PollInterval;
			try
			{
				await Task.Delay(interval, _timeProvider, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				break;
			}

			try
			{
				await RefreshInternalAsync(isManual: false, publishEvent: true, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception ex)
			{
				_logger.Warning(ex, "Quota poll tick failed unexpectedly.");
			}
		}
	}

	private async Task<GeminiUsageSnapshot> RefreshInternalAsync(
		bool isManual,
		bool publishEvent,
		CancellationToken cancellationToken)
	{
		await _refreshLock.WaitAsync(cancellationToken);
		try
		{
			var options = Options;
			var raw = await _reader.ReadQuotaAsync(options.CustomAgyPath, cancellationToken);

			GeminiUsageSnapshot enriched;
			List<(string BucketId, double UsedPercent, int ThresholdPercent)> crossed = [];

			lock (_gate)
			{
				if (raw.State == QuotaConnectionState.Connected)
				{
					RecordSampleLocked(raw);
					var pace = ComputePaceLocked(raw);
					enriched = raw with { Pace = pace };
					crossed.AddRange(EvaluateThresholdsLocked(enriched, options.AlertThresholdPercent));
				}
				else
				{
					// Keep previous bucket metrics visible on transient errors while updating status.
					enriched = _current.State == QuotaConnectionState.Connected
						? _current with
						{
							State = raw.State,
							UpdatedAtUtc = raw.UpdatedAtUtc,
							LocalConversationsCount = raw.LocalConversationsCount,
							ErrorDetail = raw.ErrorDetail
						}
						: raw;
				}

				_current = enriched;
			}

			LogEpisode(raw, isManual);
			SnapshotUpdated?.Invoke(this, (enriched, publishEvent));

			if (publishEvent)
			{
				foreach (var item in crossed)
				{
					ThresholdCrossed?.Invoke(this, item);
				}
			}

			return enriched;
		}
		finally
		{
			_refreshLock.Release();
		}
	}

	private void RecordSampleLocked(GeminiUsageSnapshot snapshot)
	{
		var point = new SamplePoint(
			snapshot.UpdatedAtUtc,
			snapshot.GeminiFiveHour?.UsedPercent,
			snapshot.GeminiWeekly?.UsedPercent);

		_history.Add(point);
		var cutoff = snapshot.UpdatedAtUtc - PaceWindow;
		while (_history.Count > 2 && _history[0].TimestampUtc < cutoff)
		{
			_history.RemoveAt(0);
		}
	}

	private QuotaPaceEstimate ComputePaceLocked(GeminiUsageSnapshot latest)
	{
		if (_history.Count < 2)
		{
			return new QuotaPaceEstimate(null, null, null, null);
		}

		var first = _history[0];
		var elapsedHours = (latest.UpdatedAtUtc - first.TimestampUtc).TotalHours;
		if (elapsedHours < 1.0 / 60.0)
		{
			return new QuotaPaceEstimate(null, null, null, null);
		}

		var (rate5h, runway5h) = ComputeBucketPace(
			first.FiveHourUsedPercent,
			latest.GeminiFiveHour?.UsedPercent,
			latest.GeminiFiveHour?.RemainingPercent,
			elapsedHours);

		var (rateWeekly, runwayWeekly) = ComputeBucketPace(
			first.WeeklyUsedPercent,
			latest.GeminiWeekly?.UsedPercent,
			latest.GeminiWeekly?.RemainingPercent,
			elapsedHours);

		return new QuotaPaceEstimate(rate5h, runway5h, rateWeekly, runwayWeekly);
	}

	private static (double? BurnRatePerHour, double? RunwayHours) ComputeBucketPace(
		double? startUsed,
		double? endUsed,
		double? remainingPercent,
		double elapsedHours)
	{
		if (startUsed is null || endUsed is null || remainingPercent is null)
		{
			return (null, null);
		}

		var delta = endUsed.Value - startUsed.Value;
		if (delta <= 0.05)
		{
			// Quota reset or idle period; avoid dividing by zero or reporting negative burn.
			return (0.0, null);
		}

		var rate = delta / elapsedHours;
		var runway = rate > 0.0 ? remainingPercent.Value / rate : (double?)null;
		return (Math.Round(rate, 1), runway is not null ? Math.Round(runway.Value, 1) : null);
	}

	private List<(string BucketId, double UsedPercent, int ThresholdPercent)> EvaluateThresholdsLocked(
		GeminiUsageSnapshot snapshot,
		int threshold)
	{
		var alerts = new List<(string, double, int)>();
		if (threshold <= 0 || threshold > 100)
		{
			return alerts;
		}

		if (snapshot.GeminiFiveHour is not null)
		{
			if (snapshot.GeminiFiveHour.UsedPercent >= threshold)
			{
				if (!_fiveHourAlertRaised)
				{
					_fiveHourAlertRaised = true;
					alerts.Add(("gemini-5h", snapshot.GeminiFiveHour.UsedPercent, threshold));
				}
			}
			else if (snapshot.GeminiFiveHour.UsedPercent < threshold - 5)
			{
				_fiveHourAlertRaised = false;
			}
		}

		if (snapshot.GeminiWeekly is not null)
		{
			if (snapshot.GeminiWeekly.UsedPercent >= threshold)
			{
				if (!_weeklyAlertRaised)
				{
					_weeklyAlertRaised = true;
					alerts.Add(("gemini-weekly", snapshot.GeminiWeekly.UsedPercent, threshold));
				}
			}
			else if (snapshot.GeminiWeekly.UsedPercent < threshold - 5)
			{
				_weeklyAlertRaised = false;
			}
		}

		return alerts;
	}

	private void LogEpisode(GeminiUsageSnapshot raw, bool isManual)
	{
		if (raw.State == QuotaConnectionState.Connected)
		{
			var end = _failureTracker.RecordSuccess();
			if (end is not null)
			{
				_logger.Information(
					"Gemini quota connection recovered after {FailureCount} failed checks.",
					end.Failures);
			}
			else if (isManual)
			{
				_logger.Information(
					"Refreshed Gemini quotas: 5h used {FiveHourUsed:F0}%, weekly used {WeeklyUsed:F0}%.",
					raw.GeminiFiveHour?.UsedPercent ?? 0,
					raw.GeminiWeekly?.UsedPercent ?? 0);
			}

			return;
		}

		var detail = raw.ErrorDetail ?? "Unknown error";
		var signal = _failureTracker.RecordFailure(detail);
		if (signal.Kind == FailureEpisodeSignalKind.Onset)
		{
			_logger.Warning(
				"Gemini quota check failed ({State}): {Detail}",
				raw.State,
				signal.LastError);
		}
		else if (signal.Kind == FailureEpisodeSignalKind.SummaryDue)
		{
			_logger.Warning(
				"Gemini quota check still failing ({FailureCount} failures, {State}): {Detail}",
				signal.ConsecutiveFailures,
				raw.State,
				signal.LastError);
		}
	}

	private async Task StopLoopAsync()
	{
		var cts = _loopCts;
		var task = _loopTask;
		_loopCts = null;
		_loopTask = null;

		if (cts is not null)
		{
			await cts.CancelAsync();
			cts.Dispose();
		}

		if (task is not null)
		{
			try
			{
				await task;
			}
			catch (OperationCanceledException)
			{
				// Normal shutdown.
			}
		}
	}

	public async ValueTask DisposeAsync()
	{
		await StopLoopAsync();
		_refreshLock.Dispose();
	}
}
