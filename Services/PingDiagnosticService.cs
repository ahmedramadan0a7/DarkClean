using System.Net.NetworkInformation;
using System.Net.Sockets;
using DarkClean.Models;

namespace DarkClean.Services;

public sealed class PingDiagnosticService
{
    public async Task<PingTestResult> RunAsync(string host, int count = 10, int timeoutMs = 1500, CancellationToken cancellationToken = default)
    {
        host = (host ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 || host.Contains('/') || host.Contains('\\') || host.Any(char.IsWhiteSpace))
            throw new ArgumentException("Enter a valid IP address or host name, not a URL.", nameof(host));

        count = Math.Clamp(count, 1, 30);
        timeoutMs = Math.Clamp(timeoutMs, 500, 5000);
        var samples = new List<long>(count);
        var sent = 0;
        using var ping = new Ping();

        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sent++;
            try
            {
                var reply = await ping.SendPingAsync(host, timeoutMs);
                if (reply.Status == IPStatus.Success)
                    samples.Add(reply.RoundtripTime);
            }
            catch (Exception ex) when (ex is PingException or SocketException or TimeoutException or InvalidOperationException)
            {
                // A timeout or unreachable response counts as packet loss; continue the sample.
            }

            if (i < count - 1)
                await Task.Delay(180, cancellationToken);
        }

        var avg = samples.Count == 0 ? 0 : samples.Average(x => (double)x);
        var jitter = samples.Count < 2
            ? 0
            : samples.Zip(samples.Skip(1), (a, b) => Math.Abs(b - a)).Average(x => (double)x);
        var summary = samples.Count == 0
            ? "No ping replies received. The host may block ICMP, be unreachable, or the internet connection may be offline."
            : samples.Count < sent
                ? $"{sent - samples.Count} of {sent} packets were lost. Compare the gateway and game-server results before changing settings."
                : jitter >= 20
                    ? "Latency is fluctuating. Check Wi-Fi signal quality and background uploads/downloads."
                    : avg >= 100
                        ? "Latency to this target is high. Test the local gateway, then compare with the actual game server and another network."
                        : "No packet loss was observed in this short test. Test the actual game server for a gaming-specific result.";

        return new PingTestResult(
            host,
            sent,
            samples.Count,
            avg,
            samples.Count == 0 ? 0 : samples.Min(),
            samples.Count == 0 ? 0 : samples.Max(),
            jitter,
            samples,
            summary);
    }
}
