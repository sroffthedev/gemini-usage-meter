using System.Globalization;
using System.Text.Json;
using GeminiUsageMeter.Models;

namespace GeminiUsageMeter.Services;

public static class AgyQuotaParser
{
	public static GeminiUsageSnapshot Parse(
		string json,
		DateTimeOffset nowUtc,
		int localConversationsCount,
		QuotaPaceEstimate? pace = null)
	{
		if (string.IsNullOrWhiteSpace(json))
		{
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Error,
				nowUtc,
				null,
				null,
				null,
				null,
				pace ?? new QuotaPaceEstimate(null, null, null, null),
				localConversationsCount,
				"Empty response from agy usage.");
		}

		using var doc = JsonDocument.Parse(json);
		var root = doc.RootElement;

		if (root.TryGetProperty("status", out var statusEl) &&
			statusEl.ValueKind == JsonValueKind.String &&
			!string.Equals(statusEl.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
		{
			var message = root.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.String
				? respEl.GetString()
				: "agy usage returned a non-success status.";
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Error,
				nowUtc,
				null,
				null,
				null,
				null,
				pace ?? new QuotaPaceEstimate(null, null, null, null),
				localConversationsCount,
				message);
		}

		if (!root.TryGetProperty("command", out var commandEl) ||
			!commandEl.TryGetProperty("data", out var dataEl) ||
			!dataEl.TryGetProperty("groups", out var groupsEl) ||
			groupsEl.ValueKind != JsonValueKind.Array)
		{
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Error,
				nowUtc,
				null,
				null,
				null,
				null,
				pace ?? new QuotaPaceEstimate(null, null, null, null),
				localConversationsCount,
				"Unexpected JSON structure from agy usage.");
		}

		QuotaBucketSnapshot? gemini5h = null;
		QuotaBucketSnapshot? geminiWeekly = null;
		QuotaBucketSnapshot? thirdParty5h = null;
		QuotaBucketSnapshot? thirdPartyWeekly = null;

		foreach (var group in groupsEl.EnumerateArray())
		{
			var groupName = group.TryGetProperty("name", out var gn) && gn.ValueKind == JsonValueKind.String
				? gn.GetString() ?? string.Empty
				: string.Empty;

			if (!group.TryGetProperty("buckets", out var bucketsEl) || bucketsEl.ValueKind != JsonValueKind.Array)
			{
				continue;
			}

			foreach (var bucket in bucketsEl.EnumerateArray())
			{
				var id = bucket.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
					? idEl.GetString() ?? string.Empty
					: string.Empty;
				var name = bucket.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
					? nameEl.GetString() ?? id
					: id;
				var window = bucket.TryGetProperty("window", out var winEl) && winEl.ValueKind == JsonValueKind.String
					? winEl.GetString() ?? string.Empty
					: string.Empty;

				if (!bucket.TryGetProperty("remaining_fraction", out var fracEl) ||
					fracEl.ValueKind != JsonValueKind.Number ||
					!fracEl.TryGetDouble(out var remainingFraction))
				{
					continue;
				}

				DateTimeOffset? resetTime = null;
				if (bucket.TryGetProperty("reset_time", out var resetEl) &&
					resetEl.ValueKind == JsonValueKind.String &&
					DateTimeOffset.TryParse(
						resetEl.GetString(),
						CultureInfo.InvariantCulture,
						DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
						out var parsedReset))
				{
					resetTime = parsedReset;
				}

				var item = new QuotaBucketSnapshot(
					id,
					groupName,
					name,
					window,
					Math.Clamp(remainingFraction, 0.0, 1.0),
					resetTime);

				if (string.Equals(id, "gemini-5h", StringComparison.OrdinalIgnoreCase))
				{
					gemini5h = item;
				}
				else if (string.Equals(id, "gemini-weekly", StringComparison.OrdinalIgnoreCase))
				{
					geminiWeekly = item;
				}
				else if (string.Equals(id, "3p-5h", StringComparison.OrdinalIgnoreCase))
				{
					thirdParty5h = item;
				}
				else if (string.Equals(id, "3p-weekly", StringComparison.OrdinalIgnoreCase))
				{
					thirdPartyWeekly = item;
				}
			}
		}

		return new GeminiUsageSnapshot(
			QuotaConnectionState.Connected,
			nowUtc,
			gemini5h,
			geminiWeekly,
			thirdParty5h,
			thirdPartyWeekly,
			pace ?? new QuotaPaceEstimate(null, null, null, null),
			localConversationsCount);
	}

	public static string FormatResetCountdown(TimeSpan? remaining)
	{
		if (remaining is null)
		{
			return "--";
		}

		var r = remaining.Value;
		if (r <= TimeSpan.Zero)
		{
			return "0m";
		}

		if (r.TotalDays >= 1.0)
		{
			return $"{(int)r.TotalDays}d {r.Hours}h";
		}

		if (r.TotalHours >= 1.0)
		{
			return $"{(int)r.TotalHours}h {r.Minutes}m";
		}

		return $"{Math.Max(1, (int)Math.Ceiling(r.TotalMinutes))}m";
	}
}
