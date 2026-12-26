namespace GeminiUsageMeter.Models;

public enum QuotaConnectionState
{
	Unknown = 0,
	Connected = 1,
	CliNotFound = 2,
	NotAuthenticated = 3,
	Error = 4
}

public sealed record QuotaBucketSnapshot(
	string Id,
	string GroupName,
	string Name,
	string Window,
	double RemainingFraction,
	DateTimeOffset? ResetTimeUtc)
{
	public double RemainingPercent => Math.Clamp(RemainingFraction * 100.0, 0.0, 100.0);

	public double UsedPercent => Math.Clamp(100.0 - RemainingPercent, 0.0, 100.0);

	public TimeSpan? GetTimeUntilReset(DateTimeOffset nowUtc)
	{
		if (ResetTimeUtc is null)
		{
			return null;
		}

		var delta = ResetTimeUtc.Value - nowUtc;
		return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
	}
}

public sealed record QuotaPaceEstimate(
	double? FiveHourBurnRatePercentPerHour,
	double? FiveHourRunwayHours,
	double? WeeklyBurnRatePercentPerHour,
	double? WeeklyRunwayHours);

public sealed record GeminiUsageSnapshot(
	QuotaConnectionState State,
	DateTimeOffset UpdatedAtUtc,
	QuotaBucketSnapshot? GeminiFiveHour,
	QuotaBucketSnapshot? GeminiWeekly,
	QuotaBucketSnapshot? ThirdPartyFiveHour,
	QuotaBucketSnapshot? ThirdPartyWeekly,
	QuotaPaceEstimate Pace,
	int LocalConversationsCount,
	string? ErrorDetail = null)
{
	public static GeminiUsageSnapshot Empty(DateTimeOffset nowUtc) => new(
		QuotaConnectionState.Unknown,
		nowUtc,
		null,
		null,
		null,
		null,
		new QuotaPaceEstimate(null, null, null, null),
		0);
}
