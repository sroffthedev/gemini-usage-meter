using System.Diagnostics;
using System.Runtime.InteropServices;
using GeminiUsageMeter.Models;
using Serilog;

namespace GeminiUsageMeter.Services;

public interface IAgyCliReader
{
	Task<GeminiUsageSnapshot> ReadQuotaAsync(
		string? customExecutablePath,
		CancellationToken cancellationToken);
}

public sealed class AgyCliReader : IAgyCliReader
{
	private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

	private readonly TimeProvider _timeProvider;
	private readonly ILogger _logger;

	public AgyCliReader(TimeProvider timeProvider, ILogger logger)
	{
		_timeProvider = timeProvider;
		_logger = logger.ForContext<AgyCliReader>();
	}

	public async Task<GeminiUsageSnapshot> ReadQuotaAsync(
		string? customExecutablePath,
		CancellationToken cancellationToken)
	{
		var now = _timeProvider.GetUtcNow();
		var conversationCount = CountLocalConversations();
		var executable = ResolveExecutablePath(customExecutablePath);

		if (executable is null)
		{
			return new GeminiUsageSnapshot(
				QuotaConnectionState.CliNotFound,
				now,
				null,
				null,
				null,
				null,
				new QuotaPaceEstimate(null, null, null, null),
				conversationCount,
				"Antigravity CLI (agy) executable was not found.");
		}

		var startInfo = new ProcessStartInfo
		{
			FileName = executable,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true
		};
		startInfo.ArgumentList.Add("usage");
		startInfo.ArgumentList.Add("--json");

		using var process = new Process { StartInfo = startInfo };
		using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeoutCts.CancelAfter(CommandTimeout);

		try
		{
			if (!process.Start())
			{
				return new GeminiUsageSnapshot(
					QuotaConnectionState.Error,
					now,
					null,
					null,
					null,
					null,
					new QuotaPaceEstimate(null, null, null, null),
					conversationCount,
					"Failed to start agy process.");
			}

			var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
			var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

			await process.WaitForExitAsync(timeoutCts.Token);
			var stdout = await stdoutTask;
			var stderr = await stderrTask;

			if (process.ExitCode != 0)
			{
				var combined = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
				var state = IsAuthError(combined)
					? QuotaConnectionState.NotAuthenticated
					: QuotaConnectionState.Error;
				return new GeminiUsageSnapshot(
					state,
					now,
					null,
					null,
					null,
					null,
					new QuotaPaceEstimate(null, null, null, null),
					conversationCount,
					Truncate(combined, 240));
			}

			return AgyQuotaParser.Parse(stdout, now, conversationCount);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			TryKill(process);
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Error,
				now,
				null,
				null,
				null,
				null,
				new QuotaPaceEstimate(null, null, null, null),
				conversationCount,
				"agy usage timed out.");
		}
		catch (OperationCanceledException)
		{
			TryKill(process);
			throw;
		}
		catch (Exception ex)
		{
			_logger.Debug(ex, "Unexpected failure invoking agy usage");
			return new GeminiUsageSnapshot(
				QuotaConnectionState.Error,
				now,
				null,
				null,
				null,
				null,
				new QuotaPaceEstimate(null, null, null, null),
				conversationCount,
				ex.Message);
		}
	}

	internal static string? ResolveExecutablePath(string? customPath)
	{
		if (!string.IsNullOrWhiteSpace(customPath))
		{
			var trimmed = customPath.Trim();
			return File.Exists(trimmed) ? trimmed : null;
		}

		var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "agy.exe" : "agy";
		var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		if (!string.IsNullOrWhiteSpace(home))
		{
			var geminiBin = Path.Combine(home, ".gemini", "bin", exeName);
			if (File.Exists(geminiBin))
			{
				return geminiBin;
			}
		}

		var pathEnv = Environment.GetEnvironmentVariable("PATH");
		if (!string.IsNullOrWhiteSpace(pathEnv))
		{
			foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
			{
				var candidate = Path.Combine(segment.Trim(), exeName);
				if (File.Exists(candidate))
				{
					return candidate;
				}
			}
		}

		return null;
	}

	private static int CountLocalConversations()
	{
		try
		{
			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			if (string.IsNullOrWhiteSpace(home))
			{
				return 0;
			}

			var brainDir = Path.Combine(home, ".gemini", "antigravity", "brain");
			if (!Directory.Exists(brainDir))
			{
				return 0;
			}

			return Directory.EnumerateDirectories(brainDir).Count();
		}
		catch
		{
			return 0;
		}
	}

	private static bool IsAuthError(string text)
		=> text.Contains("not signed in", StringComparison.OrdinalIgnoreCase)
			|| text.Contains("login", StringComparison.OrdinalIgnoreCase)
			|| text.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase)
			|| text.Contains("401", StringComparison.OrdinalIgnoreCase);

	private static string Truncate(string value, int maxLength)
	{
		var trimmed = value.Trim();
		return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
	}

	private static void TryKill(Process process)
	{
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
		}
		catch
		{
			// Best-effort cleanup on timeout or cancellation.
		}
	}
}
