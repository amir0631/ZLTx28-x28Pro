using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CellPilot.Helpers;
using CellPilot.Models;
using CellPilot.Services;

namespace CellPilot.Providers.Tozed;

/// <summary>
/// Full Telemetry + Radio Control driver for Tozed ZLT X28 / X28 Pro (Firmware 1.5.13+ http.cgi JSON API).
/// Verified commands:
///   - 232 (GET):  Login salt token
///   - 100 (POST): SHA256(token + password) authentication
///   - 233 (GET):  Fresh CSRF token required for POST mutations (RESET_LOGIN_TIME)
///   - 101 (POST): Logout
///   - 18  (GET):  FLOW_INFO (exact rxBytes/txBytes)
///   - 205 (GET):  SYS_INFO_NETWORK (4G/5G RF telemetry & traffic)
///   - 133 (GET):  ROUTER_INFO (WAN IP, Gateway, DNS, APN, uptime)
///   - 207 (GET):  DEVICE_INFO (temp, CPU, RAM, Flash, model/firmware)
///   - 223/224/225 (GET): Connected DHCP + Wi-Fi 2.4G/5G clients
///   - 12  (GET):  SMS_INFO (Base64 CSV inbox)
///   - 394 (GET):  GET_STATUS_BAR
///   - 161 (GET/POST): LOCK_BAND (4G & 5G multi-band CA bitmask lock)
///   - 160 (GET/POST): LOCK_PHY_CELL (subcmd 0 = 4G EARFCN+PCI, subcmd 1 = 5G Band+ARFCN+PCI)
///   - 256 (GET/POST): NETWORKSET_MODE_MT2731 (Auto/5G/4G mode)
///   - 342 (GET):  PCI_SCAN (nearby 4G & 5G towers with PCI, EARFCN, RSRP)
/// </summary>
public sealed class TozedZltX28Provider : IModemProvider, IRadioControlProvider, IDeviceControlProvider
{
    public static readonly ProviderDescriptor ProviderInfo = new(
        Id: "tozed-zlt-x28",
        DisplayName: "Tozed ZLT X28 / X28 Series (FW 1.5.x)",
        Vendor: "Tozed Kangwei",
        DefaultIp: "192.168.70.1",
        DefaultUsername: "admin",
        Capabilities:
            ModemCapabilities.SignalTelemetry |
            ModemCapabilities.TrafficCounters |
            ModemCapabilities.ConnectedDevices |
            ModemCapabilities.SmsInbox |
            ModemCapabilities.HardwareHealth |
            ModemCapabilities.BandLock |
            ModemCapabilities.CellPciLock |
            ModemCapabilities.CellScan |
            ModemCapabilities.NetworkModeSwitch,
        Factory: () => new TozedZltX28Provider());

    private readonly HttpClient _http;
    private readonly HttpClient _scanHttp;
    private readonly SemaphoreSlim _authLock = new(1, 1);

    private string _modemIp = string.Empty;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private string _sessionId = string.Empty;
    private DateTime _lastKeepAliveUtc = DateTime.MinValue;
    private DateTime _lastDevicePollUtc = DateTime.MinValue;

    public TozedZltX28Provider()
    {
        var handler1 = new HttpClientHandler { UseCookies = false };
        _http = new HttpClient(handler1) { Timeout = TimeSpan.FromSeconds(12) };

        var handler2 = new HttpClientHandler { UseCookies = false };
        _scanHttp = new HttpClient(handler2) { Timeout = TimeSpan.FromSeconds(120) };
    }

    public ProviderDescriptor Descriptor => ProviderInfo;
    public bool IsAuthenticated => !string.IsNullOrEmpty(_sessionId);

    public void Configure(string ip, string username, string password)
    {
        string normalized = SettingsService.NormalizeHost(ip);
        if (!string.Equals(_modemIp, normalized, StringComparison.OrdinalIgnoreCase) ||
            _username != username ||
            _password != password)
        {
            _sessionId = string.Empty;
        }
        _modemIp = normalized;
        _username = username;
        _password = password;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(
        string ip,
        string username,
        string password,
        CancellationToken ct = default)
    {
        string host = SettingsService.NormalizeHost(ip);
        if (string.IsNullOrWhiteSpace(host))
            return new ConnectionTestResult(false, "INVALID_IP", "Modem IP address is required.");

        try
        {
            using var tokenDoc = await PostRawAsync(_http, host, new
            {
                cmd = 232,
                method = "GET",
                sessionId = "",
                language = "EN"
            }, ct);

            var r232 = tokenDoc.RootElement;
            if (GetStr(r232, "buffer") == "0")
            {
                int nextTime = FormatHelper.ParseFirstInt(GetStr(r232, "netx_login_time")) ?? 0;
                int waitSec = Math.Max(1, 180 - nextTime);
                return new ConnectionTestResult(false, "LOCKED", $"Account temporarily locked. Try again in {waitSec}s.");
            }

            string token = GetStr(r232, "token");
            string clientSid = GenerateSessionId();
            string hash = ComputeSha256Hex(token + password);

            using var loginDoc = await PostRawAsync(_http, host, new
            {
                cmd = 100,
                method = "POST",
                sessionId = clientSid,
                username,
                passwd = hash,
                isAutoUpgrade = "0",
                subcmd = 0,
                language = "EN"
            }, ct);

            var r100 = loginDoc.RootElement;
            if (GetStr(r100, "login_fail") == "fail" || GetStr(r100, "login_fail2") == "fail")
            {
                string tries = GetStr(r100, "login_times");
                return new ConnectionTestResult(false, "AUTH_FAIL",
                    string.IsNullOrWhiteSpace(tries)
                        ? "Invalid username or password."
                        : $"Invalid username or password (attempts: {tries}).");
            }

            if (!GetBool(r100, "success") || GetStr(r100, "AUTH") != "AUTH")
                return new ConnectionTestResult(false, "AUTH_FAIL", "Authentication rejected by the modem.");

            string sid = GetStr(r100, "sessionId");
            if (string.IsNullOrEmpty(sid)) sid = clientSid;

            string model = "ZLT X28";
            string fw = "";
            try
            {
                using var sysDoc = await PostRawAsync(_http, host, new
                {
                    cmd = 113,
                    method = "GET",
                    sessionId = sid,
                    language = "EN"
                }, ct);
                var r113 = sysDoc.RootElement;
                string m = GetStr(r113, "idu_dev_type");
                if (!string.IsNullOrEmpty(m)) model = m;
                fw = GetStr(r113, "fake_version");
            }
            catch { }

            try
            {
                using var _ = await PostRawAsync(_http, host, new
                {
                    cmd = 101,
                    method = "POST",
                    sessionId = sid,
                    language = "EN"
                }, ct);
            }
            catch { }

            return new ConnectionTestResult(true, "OK", "Connected successfully.", model, fw);
        }
        catch (TaskCanceledException)
        {
            return new ConnectionTestResult(false, "TIMEOUT", $"Connection to {host} timed out.");
        }
        catch (HttpRequestException ex)
        {
            return new ConnectionTestResult(false, "UNREACHABLE", $"Cannot reach {host}: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(false, "ERROR", ex.Message);
        }
    }

    public async Task LoginAsync(CancellationToken ct = default)
    {
        await _authLock.WaitAsync(ct);
        try
        {
            if (string.IsNullOrWhiteSpace(_modemIp))
                throw new InvalidOperationException("Modem IP is not configured.");

            using var tokenDoc = await PostRawAsync(_http, _modemIp, new
            {
                cmd = 232,
                method = "GET",
                sessionId = "",
                language = "EN"
            }, ct);

            var r232 = tokenDoc.RootElement;
            if (GetStr(r232, "buffer") == "0")
                throw new InvalidOperationException("Modem login temporarily locked.");

            string token = GetStr(r232, "token");
            string clientSid = GenerateSessionId();
            string hash = ComputeSha256Hex(token + _password);

            using var loginDoc = await PostRawAsync(_http, _modemIp, new
            {
                cmd = 100,
                method = "POST",
                sessionId = clientSid,
                username = _username,
                passwd = hash,
                isAutoUpgrade = "0",
                subcmd = 0,
                language = "EN"
            }, ct);

            var r100 = loginDoc.RootElement;
            if (GetStr(r100, "login_fail") == "fail" || GetStr(r100, "login_fail2") == "fail" ||
                !GetBool(r100, "success") || GetStr(r100, "AUTH") != "AUTH")
            {
                _sessionId = string.Empty;
                throw new UnauthorizedAccessException("Modem login failed. Check username/password.");
            }

            string returnedSid = GetStr(r100, "sessionId");
            _sessionId = string.IsNullOrEmpty(returnedSid) ? clientSid : returnedSid;
        }
        finally
        {
            _authLock.Release();
        }
    }

    public async Task LogoutAsync()
    {
        string sid = _sessionId;
        _sessionId = string.Empty;
        if (string.IsNullOrEmpty(sid) || string.IsNullOrWhiteSpace(_modemIp))
            return;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var _ = await PostRawAsync(_http, _modemIp, new
            {
                cmd = 101,
                method = "POST",
                sessionId = sid,
                language = "EN"
            }, cts.Token);
        }
        catch { }
    }

    // =========================================================================
    // TELEMETRY (READ-ONLY)
    // =========================================================================

    public async Task<(long RxBytes, long TxBytes)> PopulateFastMetricsAsync(ModemSnapshot target, CancellationToken ct = default)
    {
        if (!IsAuthenticated) await LoginAsync(ct);

        long rxBytes = target.SessionRxBytes;
        long txBytes = target.SessionTxBytes;

        using (var flowDoc = await PostGetAsync(18, null, ct))
        {
            var r = flowDoc.RootElement;
            rxBytes = FormatHelper.ParseLongSafe(GetStr(r, "rxBytes"));
            txBytes = FormatHelper.ParseLongSafe(GetStr(r, "txBytes"));
            target.SessionRxBytes = rxBytes;
            target.SessionTxBytes = txBytes;
            long up = FormatHelper.ParseLongSafe(GetStr(r, "uptime"));
            if (up > 0) target.UptimeSeconds = up;
        }

        using (var netDoc = await PostGetAsync(205, null, ct))
        {
            var r = netDoc.RootElement;
            target.OperatorName = Fallback(GetStr(r, "network_operator"), target.OperatorName);
            target.NetworkType = Fallback(GetStr(r, "network_type_str"), target.NetworkType);
            target.Plmn = Fallback(GetStr(r, "PLMN"), target.Plmn);
            target.SignalBars = Math.Clamp(FormatHelper.ParseFirstInt(GetStr(r, "signal_lvl")) ?? 0, 0, 5);

            target.LteBand = GetStr(r, "currentband");
            target.LteBandwidth = GetStr(r, "bandwidth");
            target.LteRsrp = GetStr(r, "RSRP");
            target.LteRsrq = GetStr(r, "RSRQ");
            target.LteRssi = GetStr(r, "RSSI");
            target.LteSinr = GetStr(r, "SINR");
            target.LtePci = GetStr(r, "PCI");
            target.LteFreq = GetStr(r, "FREQ");
            target.LteEnbId = GetStr(r, "ENODEBID");
            target.LteCellId = GetStr(r, "CELL_ID");
            target.LteCqi = GetStr(r, "CQI");
            target.LteDlMcs = GetStr(r, "dl_mcs");
            target.LteUlMcs = GetStr(r, "ul_mcs");
            target.LteMaxDlQam = GetStr(r, "max_dl_qam");
            target.LteMaxUlQam = GetStr(r, "max_ul_qam");
            target.LteRank = GetStr(r, "rank_4g");
            target.LteBler = GetStr(r, "bler_4g");
            target.LteTac = GetStr(r, "tac_4g");

            target.NrBand = GetStr(r, "currentband_5g");
            target.NrBandwidth = GetStr(r, "bandwidth_5g");
            target.NrRsrp = GetStr(r, "RSRP_5G");
            target.NrRsrq = GetStr(r, "RSRQ_5G");
            target.NrRssi = GetStr(r, "RSSI_5G");
            target.NrSinr = GetStr(r, "SINR_5G");
            target.NrPci = GetStr(r, "PCI_5G");
            target.NrFreq = GetStr(r, "FREQ_5G");
            target.NrCellId = GetStr(r, "CELL_ID_5G");
            target.NrMaxDlQam = GetStr(r, "max_dl_qam_5g");
            target.NrMaxUlQam = GetStr(r, "max_ul_qam_5g");
            target.NrRank = GetStr(r, "rank_5g");

            target.SessionDownloadMb = FormatHelper.ParseDoubleSafe(GetStr(r, "flow_dl"));
            target.SessionUploadMb = FormatHelper.ParseDoubleSafe(GetStr(r, "flow_ul"));
            target.MonthlyTotalMb = FormatHelper.ParseDoubleSafe(GetStr(r, "mon_total_flow"));
            long dial = FormatHelper.ParseLongSafe(GetStr(r, "dial_time"));
            if (dial > 0) target.DialTimeSeconds = dial;
        }

        // Fast connected-devices refresh every 4 seconds so newly joined/left clients appear promptly
        if ((DateTime.UtcNow - _lastDevicePollUtc).TotalSeconds >= 4)
        {
            try
            {
                await PopulateDevicesAsync(target, ct);
                _lastDevicePollUtc = DateTime.UtcNow;
            }
            catch (SessionExpiredException) { throw; }
            catch { }
        }

        return (rxBytes, txBytes);
    }

    public async Task PopulateSlowMetricsAsync(ModemSnapshot target, CancellationToken ct = default)
    {
        if (!IsAuthenticated) await LoginAsync(ct);

        using (var routerDoc = await PostGetAsync(133, null, ct))
        {
            var r = routerDoc.RootElement;
            target.WanIp = Fallback(GetStr(r, "wan_ip"), "—");
            target.WanIpv6 = GetStr(r, "wan_ipv6_ip");
            target.WanGateway = Fallback(GetStr(r, "wan_gateway"), "—");
            target.WanDns1 = Fallback(GetStr(r, "wan_dns"), "—");
            target.WanDns2 = GetStr(r, "wan_dns2");
            target.LanIp = Fallback(GetStr(r, "lanIp"), _modemIp);
            target.ApnName = Fallback(GetStr(r, "apn_name"), "—");
            long up = FormatHelper.ParseLongSafe(GetStr(r, "uptime"));
            if (up > 0) target.UptimeSeconds = up;
        }

        using (var devDoc = await PostGetAsync(207, null, ct))
        {
            var r = devDoc.RootElement;
            target.TemperatureC = FormatHelper.ParseFirstInt(GetStr(r, "device_temperature"));
            target.CpuLoad = Fallback(GetStr(r, "cpuload"), "—");
            target.CpuUsage = GetStr(r, "cpu_usage");
            target.DeviceModel = Fallback(GetStr(r, "board_type"), "ZLT X28");
            target.HardwareVersion = Fallback(GetStr(r, "hwversion"), "—");
            target.FirmwareVersion = Fallback(GetStr(r, "real_fwversion"), GetStr(r, "fake_version"));
            target.ModuleType = Fallback(GetStr(r, "module_type"), "—");
            target.OsVersion = Fallback(GetStr(r, "system_version"), "—");

            long up = FormatHelper.ParseLongSafe(GetStr(r, "uptime"));
            if (up > 0) target.UptimeSeconds = up;

            ParseMemoryInfo(GetStr(r, "memory"), target);
            ParseFlashInfo(GetStr(r, "flash_total"), GetStr(r, "flash_availeble"), target);
        }

        using (var barDoc = await PostGetAsync(394, null, ct))
        {
            var r = barDoc.RootElement;
            target.Wifi24gEnabled = GetStr(r, "wlan2g_switch") == "1";
            target.Wifi5gEnabled = GetStr(r, "wlan5g_switch") == "1";
            int? barUnread = FormatHelper.ParseFirstInt(GetStr(r, "sms_unread"));
            if (barUnread.HasValue) target.SmsUnread = barUnread.Value;
        }

        if ((DateTime.UtcNow - _lastDevicePollUtc).TotalSeconds >= 3)
        {
            await PopulateDevicesAsync(target, ct);
            _lastDevicePollUtc = DateTime.UtcNow;
        }
        await PopulateSmsAsync(target, ct);

        try
        {
            target.LockState = await GetLockStateAsync(ct);
        }
        catch (SessionExpiredException) { throw; }
        catch { }

        // Keep Tozed POST session warm every 90s so switching profiles after 20+ minutes never expires
        if ((DateTime.UtcNow - _lastKeepAliveUtc).TotalSeconds >= 90)
        {
            try
            {
                _ = await FetchCsrfTokenAsync(ct);
                _lastKeepAliveUtc = DateTime.UtcNow;
            }
            catch (SessionExpiredException) { throw; }
            catch { }
        }
    }

    // =========================================================================
    // RADIO CONTROL (BAND LOCK, PCI/EARFCN LOCK, NETWORK MODE, CELL SCAN)
    // =========================================================================

    public async Task<RadioLockState> GetLockStateAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) await LoginAsync(ct);

        var state = new RadioLockState();

        // 1) LOCK_BAND (161 GET)
        using (var bandDoc = await PostGetAsync(161, null, ct))
        {
            var r = bandDoc.RootElement;
            state.SupportedLteBands = TozedBandBitmask.DecodeHexMask(GetStr(r, "all_band_4g"));
            state.SupportedNrBands = TozedBandBitmask.DecodeHexMask(GetStr(r, "all_band_5g"));
            state.LteBandLockEnabled = GetStr(r, "band_4g_switch") == "1";
            state.NrBandLockEnabled = GetStr(r, "band_5g_switch") == "1";
            state.LockedLteBands = TozedBandBitmask.DecodeHexMask(GetStr(r, "band_4g_mask"));
            state.LockedNrBands = TozedBandBitmask.DecodeHexMask(GetStr(r, "band_5g_mask"));
        }

        // 2) LOCK_PHY_CELL (160 GET)
        using (var cellDoc = await PostGetAsync(160, null, ct))
        {
            var r = cellDoc.RootElement;
            state.LteCellLockEnabled = GetStr(r, "lte_lock_sw") == "1";
            state.NrCellLockEnabled = GetStr(r, "nr_lock_sw") == "1";

            string[] lteFreqs = SplitCsv(GetStr(r, "lte_lock_freq"));
            string[] ltePcis = SplitCsv(GetStr(r, "lte_lock_pci"));
            for (int i = 0; i < lteFreqs.Length; i++)
            {
                state.LockedLteCells.Add(new CellLockEntry
                {
                    Earfcn = lteFreqs[i],
                    Pci = i < ltePcis.Length ? ltePcis[i] : string.Empty
                });
            }

            string[] nrFreqs = SplitCsv(GetStr(r, "nr_lock_freq"));
            string[] nrPcis = SplitCsv(GetStr(r, "nr_lock_pci"));
            string[] nrBands = SplitCsv(GetStr(r, "nr_lock_cell_band"));
            for (int i = 0; i < nrFreqs.Length; i++)
            {
                state.LockedNrCells.Add(new CellLockEntry
                {
                    Earfcn = nrFreqs[i],
                    Pci = i < nrPcis.Length ? nrPcis[i] : string.Empty,
                    Band = i < nrBands.Length ? nrBands[i] : string.Empty
                });
            }
        }

        // 3) NETWORKSET_MODE_MT2731 (256 GET)
        try
        {
            using var modeDoc = await PostGetAsync(256, null, ct);
            string rawMode = GetStr(modeDoc.RootElement, "networkMode").ToUpperInvariant();
            state.NetworkMode = FromTozedNetworkMode(rawMode);
        }
        catch (SessionExpiredException) { throw; }
        catch { }

        return state;
    }

    public async Task UnlockAllAsync(CancellationToken ct = default)
    {
        await ApplyProfileAsync(RadioProfile.CreateUnlockAll(), ct);
    }

    public async Task ApplyProfileAsync(RadioProfile profile, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (!IsAuthenticated || attempt > 0)
                    await LoginAsync(ct);

                await ApplyProfileCoreAsync(profile, ct);
                _lastKeepAliveUtc = DateTime.UtcNow;
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception) when (attempt == 0)
            {
                // Silent relogin + retry on expired session or transient CGI socket drop
                _sessionId = string.Empty;
                await Task.Delay(650, ct);
            }
        }
    }

    private async Task ApplyProfileCoreAsync(RadioProfile profile, CancellationToken ct)
    {
        RadioLockState? current = null;
        try { current = await GetLockStateAsync(ct); }
        catch (SessionExpiredException) { throw; }
        catch { }

        // 1) Network Mode (cmd=256) — only send if changed to avoid redundant radio resets
        string desiredMode = profile.IsBuiltInUnlock ? "AUTO" : (string.IsNullOrWhiteSpace(profile.NetworkMode) ? "AUTO" : profile.NetworkMode);
        if (current is null || !string.Equals(current.NetworkMode, desiredMode, StringComparison.OrdinalIgnoreCase))
        {
            using (await PostMutationAsync(256, new Dictionary<string, object>
            {
                ["networkMode"] = ToTozedNetworkMode(desiredMode)
            }, ct)) { }
            await Task.Delay(250, ct);
        }

        // 2) 4G Cell Lock (cmd=160, subcmd=0) — only clear if currently locked, or apply if specified
        bool wantLteCell = !profile.IsBuiltInUnlock && profile.LteCellLocks.Count > 0;
        if (wantLteCell)
        {
            using (await PostMutationAsync(160, new Dictionary<string, object>
            {
                ["subcmd"] = 0,
                ["lte_lock_sw"] = "1",
                ["lte_lock_freq"] = string.Join(",", profile.LteCellLocks.Select(c => c.Earfcn.Trim())),
                ["lte_lock_pci"] = string.Join(",", profile.LteCellLocks.Select(c => c.Pci.Trim()))
            }, ct)) { }
            await Task.Delay(250, ct);
        }
        else if (current is null || current.LteCellLockEnabled)
        {
            using (await PostMutationAsync(160, new Dictionary<string, object>
            {
                ["subcmd"] = 0,
                ["lte_lock_sw"] = "0",
                ["lte_lock_freq"] = "",
                ["lte_lock_pci"] = ""
            }, ct)) { }
            await Task.Delay(250, ct);
        }

        // 3) 5G Cell Lock (cmd=160, subcmd=1) — only clear if currently locked, or apply if specified
        bool wantNrCell = !profile.IsBuiltInUnlock && profile.NrCellLocks.Count > 0;
        if (wantNrCell)
        {
            using (await PostMutationAsync(160, new Dictionary<string, object>
            {
                ["subcmd"] = 1,
                ["nr_lock_sw"] = "1",
                ["nr_lock_freq"] = string.Join(",", profile.NrCellLocks.Select(c => c.Earfcn.Trim())),
                ["nr_lock_pci"] = string.Join(",", profile.NrCellLocks.Select(c => c.Pci.Trim())),
                ["nr_lock_cell_band"] = string.Join(",", profile.NrCellLocks.Select(c => c.Band.Trim()))
            }, ct)) { }
            await Task.Delay(250, ct);
        }
        else if (current is null || current.NrCellLockEnabled)
        {
            using (await PostMutationAsync(160, new Dictionary<string, object>
            {
                ["subcmd"] = 1,
                ["nr_lock_sw"] = "0",
                ["nr_lock_freq"] = "",
                ["nr_lock_pci"] = "",
                ["nr_lock_cell_band"] = ""
            }, ct)) { }
            await Task.Delay(250, ct);
        }

        // 4) Band Lock (cmd=161)
        bool lock4g = !profile.IsBuiltInUnlock && profile.LteBands.Count > 0;
        bool lock5g = !profile.IsBuiltInUnlock && profile.NrBands.Count > 0;

        if (lock5g && profile.NrBands.Count == 1 && TozedBandBitmask.SulOnly5gBands.Contains(profile.NrBands[0]))
            lock5g = false;

        string mask4g = lock4g ? TozedBandBitmask.EncodeHexMask(profile.LteBands) : "";
        string mask5g = lock5g ? TozedBandBitmask.EncodeHexMask(profile.NrBands) : "";

        using (await PostMutationAsync(161, new Dictionary<string, object>
        {
            ["band4gRadio"] = lock4g ? "1" : "0",
            ["lock4gBand"] = mask4g,
            ["band5gRadio"] = lock5g ? "1" : "0",
            ["lock5gBand"] = mask5g
        }, ct)) { }
    }

    public async Task<List<ScannedCell>> ScanCellsAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) await LoginAsync(ct);

        var payload = new Dictionary<string, object>
        {
            ["cmd"] = 342,
            ["method"] = "GET",
            ["sessionId"] = _sessionId,
            ["language"] = "EN",
            ["sccan_pci"] = "1"
        };

        using var doc = await PostRawAsync(_scanHttp, _modemIp, payload, ct);
        var r = doc.RootElement;
        CheckAuthError(r);

        var results = new List<ScannedCell>();
        if (GetStr(r, "message") != "0" && !GetBool(r, "success"))
            return results;

        // 4G LTE scanned cells
        string[] pci4 = SplitCsv(GetStr(r, "pcid_4g"));
        string[] rsrp4 = SplitCsv(GetStr(r, "rsrp_4g"));
        string[] freq4 = SplitCsv(GetStr(r, "earfcn_4g"));
        string[] eci4 = SplitCsv(GetStr(r, "eci"));
        for (int i = 0; i < pci4.Length; i++)
        {
            results.Add(new ScannedCell
            {
                Is5g = false,
                Pci = pci4[i],
                Rsrp = i < rsrp4.Length ? FormatHelper.ParseFirstInt(rsrp4[i]) : null,
                Earfcn = i < freq4.Length ? freq4[i] : string.Empty,
                CellId = i < eci4.Length ? eci4[i] : string.Empty
            });
        }

        // 5G NR scanned cells
        string[] pci5 = SplitCsv(GetStr(r, "pcid_5g"));
        string[] rsrp5 = SplitCsv(GetStr(r, "rsrp_5g"));
        string[] freq5 = SplitCsv(GetStr(r, "earfcn_5g"));
        string[] nci5 = SplitCsv(GetStr(r, "nci"));
        for (int i = 0; i < pci5.Length; i++)
        {
            results.Add(new ScannedCell
            {
                Is5g = true,
                Pci = pci5[i],
                Rsrp = i < rsrp5.Length ? FormatHelper.ParseFirstInt(rsrp5[i]) : null,
                Earfcn = i < freq5.Length ? freq5[i] : string.Empty,
                CellId = i < nci5.Length ? nci5[i] : string.Empty
            });
        }

        return results
            .Where(c => !string.IsNullOrWhiteSpace(c.Earfcn) && !string.IsNullOrWhiteSpace(c.Pci))
            .OrderByDescending(c => c.Rsrp ?? -999)
            .ToList();
    }

    // =========================================================================
    // DEVICE ACCESS CONTROL (BLOCK / UNBLOCK VIA ROUTER MAC FILTER CMD=23 + 20)
    // =========================================================================

    private sealed record MacFilterRule(bool EnableRule, bool EnableLink, string IpPro, string Mac, string Remark);

    public async Task<HashSet<string>> GetBlockedMacsAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) await LoginAsync(ct);
        var rules = await GetMacFilterRulesAsync(ct);
        return rules
            .Where(r => r.EnableRule && !r.EnableLink && !string.IsNullOrWhiteSpace(r.Mac))
            .Select(r => r.Mac.ToUpperInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetDeviceBlockedAsync(string macAddress, string deviceName, bool block, CancellationToken ct = default)
    {
        string normMac = macAddress.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normMac))
            return;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (!IsAuthenticated || attempt > 0)
                    await LoginAsync(ct);

                await SetDeviceBlockedCoreAsync(normMac, deviceName, block, ct);
                _lastDevicePollUtc = DateTime.MinValue;
                _lastKeepAliveUtc = DateTime.UtcNow;
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception) when (attempt == 0)
            {
                _sessionId = string.Empty;
                await Task.Delay(500, ct);
            }
        }
    }

    private async Task SetDeviceBlockedCoreAsync(string normMac, string deviceName, bool block, CancellationToken ct)
    {
        if (block)
        {
            // Ensure router firewall switch is enabled (cmd=367)
            try
            {
                using var fwDoc = await PostGetAsync(367, null, ct);
                if (GetStr(fwDoc.RootElement, "fw_switch") != "1")
                {
                    using (await PostMutationAsync(367, new Dictionary<string, object>
                    {
                        ["fw_switch"] = "1",
                        ["level"] = "low",
                        ["success"] = true
                    }, ct)) { }
                    await Task.Delay(150, ct);
                }
            }
            catch (SessionExpiredException) { throw; }
            catch { }

            // Ensure default MAC policy allows everyone except explicitly blocked rules (cmd=30)
            try
            {
                using var defDoc = await PostGetAsync(30, null, ct);
                bool needDefaultAllow = false;
                if (defDoc.RootElement.TryGetProperty("datas", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
                {
                    string v4 = GetStr(arr[0], "acceptAll");
                    if (!string.Equals(v4, "true", StringComparison.OrdinalIgnoreCase))
                        needDefaultAllow = true;
                }
                if (needDefaultAllow)
                {
                    using (await PostMutationAsync(30, new Dictionary<string, object>
                    {
                        ["success"] = true,
                        ["datas"] = new object[]
                        {
                            new Dictionary<string, object> { ["enableRule"] = true, ["acceptAll"] = "true", ["ippro"] = "IPV4" },
                            new Dictionary<string, object> { ["enableRule"] = true, ["acceptAll"] = "true", ["ippro"] = "IPV6" }
                        }
                    }, ct)) { }
                    await Task.Delay(150, ct);
                }
            }
            catch (SessionExpiredException) { throw; }
            catch { }
        }

        // Preserve all existing MAC filter rules, updating only the target MAC
        var existing = await GetMacFilterRulesAsync(ct);
        var updated = existing
            .Where(r => !string.Equals(r.Mac, normMac, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (block)
        {
            string safeRemark = string.IsNullOrWhiteSpace(deviceName) ? "Blocked" : deviceName.Trim();
            if (safeRemark.Length > 28) safeRemark = safeRemark[..28];
            updated.Add(new MacFilterRule(true, false, "IPV4", normMac, safeRemark));
        }

        var datasPayload = updated.Select(r => new Dictionary<string, object>
        {
            ["enableRule"] = r.EnableRule,
            ["enableLink"] = r.EnableLink,
            ["ippro"] = string.IsNullOrWhiteSpace(r.IpPro) ? "IPV4" : r.IpPro,
            ["mac"] = r.Mac.ToUpperInvariant(),
            ["remark"] = r.Remark ?? string.Empty
        }).ToList();

        using (await PostMutationAsync(23, new Dictionary<string, object>
        {
            ["success"] = true,
            ["datas"] = datasPayload
        }, ct)) { }

        await Task.Delay(150, ct);

        // Apply firewall rules immediately on the router (cmd=20 APPLY_FILTER)
        using (await PostMutationAsync(20, new Dictionary<string, object>(), ct)) { }
    }

    private async Task<List<MacFilterRule>> GetMacFilterRulesAsync(CancellationToken ct)
    {
        var list = new List<MacFilterRule>();
        try
        {
            using var doc = await PostGetAsync(23, new Dictionary<string, object> { ["getfun"] = true }, ct);
            if (doc.RootElement.TryGetProperty("datas", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string mac = GetStr(item, "mac").ToUpperInvariant();
                    if (string.IsNullOrWhiteSpace(mac)) continue;
                    list.Add(new MacFilterRule(
                        EnableRule: GetBool(item, "enableRule"),
                        EnableLink: GetBool(item, "enableLink"),
                        IpPro: Fallback(GetStr(item, "ippro"), "IPV4"),
                        Mac: mac,
                        Remark: GetStr(item, "remark")));
                }
            }
        }
        catch (SessionExpiredException) { throw; }
        catch { }

        return list;
    }

    // =========================================================================
    // PRIVATE HELPERS
    // =========================================================================

    private async Task<string> FetchCsrfTokenAsync(CancellationToken ct)
    {
        using var doc = await PostGetAsync(233, null, ct);
        return GetStr(doc.RootElement, "token");
    }

    private async Task<JsonDocument> PostMutationAsync(int cmd, Dictionary<string, object> fields, CancellationToken ct)
    {
        string csrfToken = await FetchCsrfTokenAsync(ct);

        var payload = new Dictionary<string, object>
        {
            ["cmd"] = cmd,
            ["method"] = "POST",
            ["sessionId"] = _sessionId,
            ["token"] = csrfToken,
            ["language"] = "EN"
        };

        foreach (var kv in fields)
            payload[kv.Key] = kv.Value;

        var doc = await PostRawAsync(_http, _modemIp, payload, ct);
        CheckAuthError(doc.RootElement);
        return doc;
    }

    private async Task<JsonDocument> PostGetAsync(int cmd, Dictionary<string, object>? extraFields, CancellationToken ct)
    {
        var payload = new Dictionary<string, object>
        {
            ["cmd"] = cmd,
            ["method"] = "GET",
            ["sessionId"] = _sessionId,
            ["language"] = "EN"
        };

        if (extraFields is not null)
        {
            foreach (var kv in extraFields)
                payload[kv.Key] = kv.Value;
        }

        var doc = await PostRawAsync(_http, _modemIp, payload, ct);
        CheckAuthError(doc.RootElement);
        return doc;
    }

    private void CheckAuthError(JsonElement root)
    {
        if (!GetBool(root, "success"))
        {
            string msg = GetStr(root, "message");
            if (msg == "NO_AUTH" || msg == "LOGIN_TIMEOUT")
            {
                _sessionId = string.Empty;
                throw new SessionExpiredException(msg);
            }
        }
    }

    private async Task PopulateDevicesAsync(ModemSnapshot target, CancellationToken ct)
    {
        var byMac = new Dictionary<string, ConnectedDeviceInfo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var dhcpDoc = await PostGetAsync(223, null, ct);
            if (dhcpDoc.RootElement.TryGetProperty("dhcp_list_info", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string mac = GetStr(item, "mac").ToUpperInvariant();
                    if (string.IsNullOrEmpty(mac)) continue;
                    string iface = GetStr(item, "interface");
                    byMac[mac] = new ConnectedDeviceInfo
                    {
                        MacAddress = mac,
                        IpAddress = GetStr(item, "ip"),
                        Hostname = GetStr(item, "hostname"),
                        ConnectionType = iface.Contains("wlan", StringComparison.OrdinalIgnoreCase) ? "Wi-Fi" : "LAN"
                    };
                }
            }
        }
        catch (SessionExpiredException) { throw; }
        catch { }

        await MergeWifiClientsAsync(224, "wlan24g_wifi_info", "Wi-Fi 2.4G", byMac, ct);
        await MergeWifiClientsAsync(225, "wlan5g_wifi_info", "Wi-Fi 5G", byMac, ct);

        // Merge router MAC filter blocklist so blocked clients show status and remain unblockable even if offline
        var macRules = await GetMacFilterRulesAsync(ct);
        foreach (var rule in macRules.Where(r => r.EnableRule && !r.EnableLink))
        {
            if (byMac.TryGetValue(rule.Mac, out var existing))
            {
                existing.IsBlocked = true;
            }
            else
            {
                byMac[rule.Mac] = new ConnectedDeviceInfo
                {
                    MacAddress = rule.Mac,
                    Hostname = string.IsNullOrWhiteSpace(rule.Remark) ? rule.Mac : rule.Remark,
                    IpAddress = "—",
                    ConnectionType = "Blocked",
                    IsBlocked = true
                };
            }
        }

        target.Devices = byMac.Values
            .OrderBy(d => d.ConnectionType == "Blocked")
            .ThenByDescending(d => d.ConnectionType.Contains("5G"))
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task MergeWifiClientsAsync(
        int cmd,
        string arrayProp,
        string bandLabel,
        Dictionary<string, ConnectedDeviceInfo> byMac,
        CancellationToken ct)
    {
        try
        {
            using var doc = await PostGetAsync(cmd, null, ct);
            if (doc.RootElement.TryGetProperty(arrayProp, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string mac = GetStr(item, "mac").ToUpperInvariant();
                    if (string.IsNullOrEmpty(mac)) continue;

                    if (!byMac.TryGetValue(mac, out var dev))
                    {
                        dev = new ConnectedDeviceInfo { MacAddress = mac };
                        byMac[mac] = dev;
                    }

                    dev.ConnectionType = bandLabel;
                    string ip = GetStr(item, "ip");
                    if (!string.IsNullOrEmpty(ip)) dev.IpAddress = ip;
                    string user = GetStr(item, "user");
                    if (!string.IsNullOrEmpty(user) && string.IsNullOrEmpty(dev.Hostname)) dev.Hostname = user;
                    dev.Ssid = GetStr(item, "ssid");
                    dev.RssiDbm = GetStr(item, "rssi");
                    dev.TxRateMbps = GetStr(item, "txrate");
                    dev.RxRateMbps = GetStr(item, "rxrate");
                }
            }
        }
        catch (SessionExpiredException) { throw; }
        catch { }
    }

    private async Task PopulateSmsAsync(ModemSnapshot target, CancellationToken ct)
    {
        try
        {
            using var smsDoc = await PostGetAsync(12, new Dictionary<string, object>
            {
                ["page_num"] = 1,
                ["subcmd"] = 0
            }, ct);

            var r = smsDoc.RootElement;
            target.SmsTotal = FormatHelper.ParseFirstInt(GetStr(r, "sms_total")) ?? 0;
            target.SmsUnread = FormatHelper.ParseFirstInt(GetStr(r, "sms_unread")) ?? target.SmsUnread;
            target.SmsInboxFull = GetStr(r, "receive_full") == "1";

            var messages = new List<SmsMessageInfo>();
            string rawList = GetStr(r, "sms_list");
            if (!string.IsNullOrWhiteSpace(rawList))
            {
                foreach (string b64Entry in rawList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    try
                    {
                        string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64Entry));
                        string[] parts = decoded.Split(' ');
                        if (parts.Length >= 5)
                        {
                            messages.Add(new SmsMessageInfo
                            {
                                Index = parts[0],
                                IsUnread = parts[1] == "0",
                                Sender = parts[2].Replace('$', ' '),
                                Timestamp = $"{parts[3]} {parts[4]}",
                                Body = parts.Length > 5 ? string.Join(" ", parts.Skip(5)) : string.Empty
                            });
                        }
                    }
                    catch { }
                }
            }

            target.Messages = messages;
        }
        catch (SessionExpiredException) { throw; }
        catch { }
    }

    private static async Task<JsonDocument> PostRawAsync(HttpClient client, string host, object payload, CancellationToken ct)
    {
        string url = $"http://{host}/cgi-bin/http.cgi";
        string json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(url, content, ct);
        response.EnsureSuccessStatusCode();

        string raw = await response.Content.ReadAsStringAsync(ct);
        int braceIndex = raw.IndexOf('{');
        return braceIndex < 0 ? JsonDocument.Parse("{}") : JsonDocument.Parse(raw[braceIndex..]);
    }

    private static string ToTozedNetworkMode(string normalized) => normalized?.ToUpperInvariant() switch
    {
        "4G_ONLY" => "4",
        "5G_NSA" => "C",
        "5G_SA" => "10",
        "5G_4G" => "1C",
        _ => "1E" // Auto (5G SA+NSA/4G/3G)
    };

    private static string FromTozedNetworkMode(string raw) => raw switch
    {
        "4" => "4G_ONLY",
        "C" => "5G_NSA",
        "10" => "5G_SA",
        "1C" => "5G_4G",
        _ => "AUTO"
    };

    private static string[] SplitCsv(string raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<string>()
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void ParseMemoryInfo(string memoryRaw, ModemSnapshot target)
    {
        var nums = new List<double>();
        if (!string.IsNullOrWhiteSpace(memoryRaw))
        {
            foreach (string part in memoryRaw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string digits = part.Replace("kB", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (double.TryParse(digits, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double kb))
                    nums.Add(kb);
            }
        }

        if (nums.Count >= 2 && nums[0] > 0)
        {
            double totalKb = nums[0];
            double freeKb = nums[1];
            double buffersKb = nums.Count >= 3 ? nums[2] : 0;
            double cachedKb = nums.Count >= 4 ? nums[3] : 0;

            double availableKb = freeKb + buffersKb + cachedKb;
            double usedKb = Math.Max(0, totalKb - (availableKb <= totalKb ? availableKb : freeKb));

            target.MemoryTotalMb = totalKb / 1024.0;
            target.MemoryUsedMb = usedKb / 1024.0;
            target.MemoryUsedPercent = Math.Clamp((usedKb / totalKb) * 100.0, 0, 100);
        }
    }

    private static void ParseFlashInfo(string totalRaw, string availRaw, ModemSnapshot target)
    {
        double totalKb = FormatHelper.ParseDoubleSafe(totalRaw.Replace("kB", "", StringComparison.OrdinalIgnoreCase));
        double availKb = FormatHelper.ParseDoubleSafe(availRaw.Replace("kB", "", StringComparison.OrdinalIgnoreCase));
        if (totalKb > 0)
        {
            target.FlashTotalMb = totalKb / 1024.0;
            target.FlashAvailableMb = availKb / 1024.0;
            double usedKb = Math.Max(0, totalKb - availKb);
            target.FlashUsedPercent = Math.Clamp((usedKb / totalKb) * 100.0, 0, 100);
        }
    }

    private static string GetStr(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return string.Empty;
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => prop.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static bool GetBool(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return false;
        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => prop.GetString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true || prop.GetString() == "1",
            JsonValueKind.Number => prop.TryGetInt32(out int n) && n != 0,
            _ => false
        };
    }

    private static string Fallback(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) || value.Equals("NULL", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : value;

    private static string GenerateSessionId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private static string ComputeSha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public void Dispose()
    {
        _http.Dispose();
        _scanHttp.Dispose();
        _authLock.Dispose();
    }
}
