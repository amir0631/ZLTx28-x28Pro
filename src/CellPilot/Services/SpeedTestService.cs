using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using CellPilot.Models;

namespace CellPilot.Services;

/// <summary>
/// Lightweight, time-bounded HTTP Download/Upload + ICMP Ping benchmark engine.
/// Uses Cloudflare Speed endpoints by default and supports custom domestic/private URLs.
/// </summary>
public sealed class SpeedTestService : IDisposable
{
    private readonly HttpClient _http;

    public SpeedTestService()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.None
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("CellPilot/1.0");
    }

    public async Task<SpeedTestResult> RunBenchmarkAsync(
        string downloadUrl,
        string uploadUrl,
        string pingHost,
        int durationSeconds,
        CancellationToken ct)
    {
        durationSeconds = Math.Clamp(durationSeconds, 2, 15);
        var result = new SpeedTestResult();

        try
        {
            // 1) Latency & Jitter (5 quick ICMP pings)
            var (avgPing, jitter) = await MeasurePingAsync(pingHost, ct);
            result.PingMs = avgPing;
            result.JitterMs = jitter;

            // 2) Parallel Download Test (strictly time-bounded to conserve mobile data)
            var (dlMbps, dlMb) = await MeasureDownloadAsync(downloadUrl, durationSeconds, ct);
            result.DownloadMbps = dlMbps;

            // 3) Upload Test (strictly time-bounded)
            double ulMb = 0;
            if (!string.IsNullOrWhiteSpace(uploadUrl))
            {
                var (ulMbps, upBytesMb) = await MeasureUploadAsync(uploadUrl, Math.Max(2, durationSeconds - 1), ct);
                result.UploadMbps = ulMbps;
                ulMb = upBytesMb;
            }

            result.BytesTransferredMb = dlMb + ulMb;
            result.Success = result.DownloadMbps > 0.05 || result.PingMs.HasValue;
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    private async Task<(double Mbps, double TotalMb)> MeasureDownloadAsync(string url, int durationSec, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)) return (0, 0);

        using var windowCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        windowCts.CancelAfter(TimeSpan.FromSeconds(durationSec));

        long measuredBytes = 0;
        long totalBytes = 0;
        var sw = Stopwatch.StartNew();
        const double warmupSec = 0.45;

        async Task WorkerAsync()
        {
            byte[] buffer = new byte[64 * 1024];
            while (!windowCts.IsCancellationRequested)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, windowCts.Token);
                    if (!resp.IsSuccessStatusCode) break;

                    await using var stream = await resp.Content.ReadAsStreamAsync(windowCts.Token);
                    int read;
                    while ((read = await stream.ReadAsync(buffer, windowCts.Token)) > 0)
                    {
                        Interlocked.Add(ref totalBytes, read);
                        if (sw.Elapsed.TotalSeconds >= warmupSec)
                            Interlocked.Add(ref measuredBytes, read);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }

        // 3 parallel streams saturate LTE/5G Carrier Aggregation accurately
        await Task.WhenAll(WorkerAsync(), WorkerAsync(), WorkerAsync());
        sw.Stop();

        double activeSec = Math.Max(0.3, sw.Elapsed.TotalSeconds - warmupSec);
        long bytesForRate = measuredBytes > 0 ? measuredBytes : totalBytes;
        double rateSec = measuredBytes > 0 ? activeSec : Math.Max(0.3, sw.Elapsed.TotalSeconds);

        double mbps = (bytesForRate * 8.0) / (rateSec * 1_000_000.0);
        return (Math.Round(mbps, 2), totalBytes / (1024.0 * 1024.0));
    }

    private async Task<(double Mbps, double TotalMb)> MeasureUploadAsync(string url, int durationSec, CancellationToken ct)
    {
        using var windowCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        windowCts.CancelAfter(TimeSpan.FromSeconds(durationSec));

        // Reusable 1 MB random-ish payload chunk
        byte[] payload = new byte[1024 * 1024];
        Random.Shared.NextBytes(payload);

        long totalBytes = 0;
        var sw = Stopwatch.StartNew();

        async Task WorkerAsync()
        {
            while (!windowCts.IsCancellationRequested)
            {
                try
                {
                    using var content = new ByteArrayContent(payload);
                    content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
                    using var resp = await _http.PostAsync(url, content, windowCts.Token);
                    if (!resp.IsSuccessStatusCode) break;
                    Interlocked.Add(ref totalBytes, payload.Length);
                }
                catch (OperationCanceledException) { break; }
                catch { break; }
            }
        }

        await Task.WhenAll(WorkerAsync(), WorkerAsync());
        sw.Stop();

        double elapsed = Math.Max(0.4, sw.Elapsed.TotalSeconds);
        double mbps = (totalBytes * 8.0) / (elapsed * 1_000_000.0);
        return (Math.Round(mbps, 2), totalBytes / (1024.0 * 1024.0));
    }

    private static async Task<(double? AvgPing, double? Jitter)> MeasurePingAsync(string host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host)) return (null, null);
        string target = host.Trim();
        var samples = new List<double>();
        using var ping = new Ping();

        for (int i = 0; i < 4 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(target, 1200);
                if (reply.Status == IPStatus.Success)
                    samples.Add(reply.RoundtripTime);
            }
            catch { }
        }

        // VPN fallback: if ICMP is blocked by active VPN tunnel, measure TCP handshake RTT on port 443
        if (samples.Count == 0)
        {
            string tcpHost = target;
            for (int i = 0; i < 4 && !ct.IsCancellationRequested; i++)
            {
                double? rtt = await MeasureTcpRttAsync(tcpHost, 443, 1800, ct);
                if (!rtt.HasValue && i == 0 && !string.Equals(tcpHost, "1.1.1.1", StringComparison.OrdinalIgnoreCase))
                {
                    tcpHost = "1.1.1.1";
                    rtt = await MeasureTcpRttAsync(tcpHost, 443, 1800, ct);
                }
                if (rtt.HasValue) samples.Add(rtt.Value);
            }
        }

        if (samples.Count == 0) return (null, null);
        double avg = samples.Average();
        double jitter = samples.Count > 1
            ? samples.Zip(samples.Skip(1), (a, b) => Math.Abs(a - b)).Average()
            : 0;
        return (Math.Round(avg, 1), Math.Round(jitter, 1));
    }

    private static async Task<double?> MeasureTcpRttAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, timeoutCts.Token);
            sw.Stop();
            return Math.Max(1.0, sw.Elapsed.TotalMilliseconds);
        }
        catch { return null; }
    }

    public void Dispose() => _http.Dispose();
}
