using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Storage.Streams;

internal static class HrBridge
{
    private static readonly Guid HeartRateServiceUuid = new Guid("0000180d-0000-1000-8000-00805f9b34fb");
    private static readonly Guid HeartRateMeasurementUuid = new Guid("00002a37-0000-1000-8000-00805f9b34fb");

    private static string _out = "";
    private static ulong _macNumeric;
    private static bool _scanMode;
    private static bool _scanAll;
    private static int _timeoutSec = 8;
    private static int _parentPid;
    private static bool _detailedLog;

    private static int _advertCount;
    private static bool _firstAdvertLogged;
    private static bool _sawHr;
    private static int _bpm;
    private static string _deviceMac = "";
    private static int _rr1;
    private static int _rr2;
    private static long _lastBeatUnix;
    private static string _status = "starting";
    private static string _deviceName = "";
    private static readonly object _lock = new object();
    private static readonly string LogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hrbridge.log");
    private static Mutex _singleton;

    // ---------- 连接前先「看这条地址有没有在广播」 ----------
    private static BluetoothLEAdvertisementWatcher _adWatcher;
    private static ulong _watchMac;
    private static long _lastAdvertMs;
    /// <summary>true = 我们自己停的（已连上），不是系统把 watcher 停了，不要自动重开。</summary>
    private static volatile bool _adWatchPaused;

    /// <summary>当前时间（毫秒，单调递增，避免 TickCount 24 天溢出）。</summary>
    private static long NowMs()
    {
        return DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
    }

    private static void StartAdvertWatch(ulong mac)
    {
        _watchMac = mac;
        try
        {
            _adWatcher = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Active
            };
            _adWatcher.Received += OnAdvert;
            _adWatcher.Stopped += OnAdvertWatcherStopped;
            _adWatcher.Start();
            Log("advert watcher started for " + MacString(mac));
        }
        catch (Exception ex)
        {
            Log("advert watcher failed: " + ex.Message + " (falling back to direct connect)");
            _adWatcher = null;
        }
    }

    private static void OnAdvert(BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        try
        {
            if (e.BluetoothAddress == _watchMac)
            {
                _lastAdvertMs = NowMs();
            }
        }
        catch
        {
        }
    }

    /// <summary>适配器重启 / 用户关掉蓝牙都会把 watcher 停掉 —— 3 秒后重开， 否则「等广播」会变成永远等不到（而且日志里看不出来）。</summary>
    private static void OnAdvertWatcherStopped(BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementWatcherStoppedEventArgs e)
    {
        Log("advert watcher stopped err=" + e.Error);
        if (_adWatchPaused) return;
        Task.Run(async delegate
        {
            await Task.Delay(3000);
            try
            {
                if (_adWatcher != null && !_adWatchPaused)
                {
                    _adWatcher.Start();
                    Log("advert watcher restarted");
                }
            }
            catch (Exception ex)
            {
                Log("advert watcher restart failed: " + ex.Message);
            }
        });
    }

    /// <summary>已建立链路：先停止广播监听（扫描和连接同时跑，个别适配器会互相拖累）。</summary>
    private static void PauseAdvertWatch()
    {
        try
        {
            _adWatchPaused = true;
            if (_adWatcher != null) _adWatcher.Stop();
        }
        catch
        {
        }
    }

    /// <summary>链路断了：重新开始听广播，并把「最后看见时间」清零（等一条新的广播再连）。</summary>
    private static void ResumeAdvertWatch()
    {
        try
        {
            _lastAdvertMs = 0;
            _adWatchPaused = false;
            if (_adWatcher != null) _adWatcher.Start();
        }
        catch
        {
        }
    }

    /// <summary>目标设备最近是否在广播（6 秒内）。</summary>
    private static bool DeviceIsAdvertising()
    {
        if (_adWatcher == null || _lastAdvertMs <= 0) return false;
        return NowMs() - _lastAdvertMs < 6000;
    }

    private static void Log(string msg)
    {
        if (!_detailedLog) return;
        try
        {
            File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss") + " " + msg + "\r\n", new UTF8Encoding(false));
        }
        catch
        {
        }
    }

    private sealed class ScanEntry
    {
        public ulong Address;
        public string Name;
        public bool HasHr;
        public bool Known;
        public bool Paired;
        public bool HasData;
        public int Rssi;
        public readonly List<string> Uuids = new List<string>();
    }

    private static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--scan") { _scanMode = true; }
            else if (a == "--all") { _scanAll = true; }
            else if (a == "--timeout" && i + 1 < args.Length) { int.TryParse(args[++i], out _timeoutSec); }
            else if (a == "--parent" && i + 1 < args.Length) { int.TryParse(args[++i], out _parentPid); }
            else if (a == "--mac-numeric" && i + 1 < args.Length) { ulong.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out _macNumeric); }
            else if (a == "--detailed-log") { _detailedLog = true; }
        }
        if (_timeoutSec <= 0) _timeoutSec = 8;
        _out = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, _scanMode ? "hr_scan.json" : "hr_live.json");
        if (!_detailedLog)
        {
            try { if (File.Exists(LogPath)) File.Delete(LogPath); } catch { }
        }
        Log("start scan=" + _scanMode + " all=" + _scanAll + " out=" + _out + " mac=" + _macNumeric + " timeout=" + _timeoutSec + " parent=" + _parentPid);
        if (_parentPid > 0) StartParentWatchdog();
        if (!_scanMode)
        {
            bool createdNew;
            _singleton = new Mutex(true, "InfoHudHrBridgeSingleton", out createdNew);
            if (!createdNew)
            {
                Log("another bridge is already running, exit");
                return 0;
            }
        }

        AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log("UNHANDLED: " + e.ExceptionObject); };
        try
        {
            if (_scanMode)
            {
                RunScan().GetAwaiter().GetResult();
            }
            else
            {
                WriteLive();
                RunConnect().GetAwaiter().GetResult();
            }
            Log("exiting normally");
            return 0;
        }
        catch (Exception ex)
        {
            Log("FATAL: " + ex);
            _status = "fatal " + ex.Message;
            try { WriteLive(); } catch { }
            return 1;
        }
    }

    private static void StartParentWatchdog()
    {
        Task.Run(async delegate
        {
            while (true)
            {
                await Task.Delay(2000);
                try
                {
                    Process.GetProcessById(_parentPid);
                }
                catch (ArgumentException)
                {
                    Log("parent " + _parentPid + " gone, quitting");
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    Log("watchdog ignored: " + ex.GetType().Name);
                }
            }
        });
    }

    private static long Now()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private static string ShortUuid(Guid g)
    {
        string s = g.ToString();
        if (s.StartsWith("0000") && s.EndsWith("-0000-1000-8000-00805f9b34fb"))
        {
            return s.Substring(4, 4).ToUpperInvariant();
        }
        return s.Substring(0, 8).ToUpperInvariant();
    }

    private static string MacString(ulong addr)
    {
        byte[] b = BitConverter.GetBytes(addr);
        Array.Resize(ref b, 6);
        return string.Join(":", b.Select(x => x.ToString("X2")).ToArray());
    }

    private static string Escape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "/").Replace("\"", "'");
    }

    private static async Task RunScan()
    {
        Dictionary<ulong, ScanEntry> found = new Dictionary<ulong, ScanEntry>();
        BluetoothLEAdvertisementWatcher watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };
        TypedEventHandler<BluetoothLEAdvertisementWatcher, BluetoothLEAdvertisementReceivedEventArgs> onReceived =
            delegate (BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            try
            {
            lock (_lock)
            {
                _advertCount++;
                if (!_firstAdvertLogged) { _firstAdvertLogged = true; Log("first advert addr=" + MacString(e.BluetoothAddress) + " name='" + (e.Advertisement != null ? e.Advertisement.LocalName : "") + "'"); }
                ScanEntry entry;
                if (!found.TryGetValue(e.BluetoothAddress, out entry))
                {
                    entry = new ScanEntry { Address = e.BluetoothAddress };
                    found[e.BluetoothAddress] = entry;
                }
                BluetoothLEAdvertisement ad = e.Advertisement;
                if (ad != null)
                {
                    if (!string.IsNullOrEmpty(ad.LocalName)) entry.Name = ad.LocalName;
                    if (ad.ServiceUuids != null)
                    {
                        foreach (Guid g in ad.ServiceUuids)
                        {
                            if (g == HeartRateServiceUuid) { entry.HasHr = true; _sawHr = true; }
                            string sh = ShortUuid(g);
                            if (sh.Length > 0 && !entry.Uuids.Contains(sh)) entry.Uuids.Add(sh);
                        }
                    }
                    if (ad.ManufacturerData != null && ad.ManufacturerData.Count > 0) entry.HasData = true;
                    if (ad.DataSections != null && ad.DataSections.Count > 0) entry.HasData = true;
                }
                entry.Rssi = e.RawSignalStrengthInDBm;
            }
            }
            catch (Exception ex) { Log("recv error: " + ex.Message); }
        };
        watcher.Received += onReceived;
        watcher.Stopped += delegate (BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementWatcherStoppedEventArgs e) { Log("watcher stopped err=" + e.Error); };
        await Task.Delay(8000);
        // 适配器未就绪（0x800710DF）时重试几次，中途打开蓝牙也能接上。
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                watcher.Start();
                break;
            }
            catch (Exception ex)
            {
                Log("watcher start failed (" + attempt + "): " + ex.Message);
                if (attempt >= 5)
                {
                    throw;
                }
                await Task.Delay(2000);
            }
        }
        Log("watcher status=" + watcher.Status);
        await Task.Delay(_timeoutSec * 1000);
        Log("pass1 adverts=" + _advertCount + " sawHr=" + _sawHr);
        if (!_sawHr)
        {
            await Task.Delay(1000);
            await Task.Delay(_timeoutSec * 1000);
            Log("pass2 adverts=" + _advertCount + " sawHr=" + _sawHr);
        }
        watcher.Stop();
        Log("scan done adverts=" + _advertCount);

        await AddKnownDevices(found);

        bool le = false, central = false, peripheral = false, classic = false;
        string aname = "", amac = "";
        try
        {
            BluetoothAdapter ad = await BluetoothAdapter.GetDefaultAsync();
            if (ad != null)
            {
                le = ad.IsLowEnergySupported;
                central = ad.IsCentralRoleSupported;
                peripheral = ad.IsPeripheralRoleSupported;
                classic = ad.IsClassicSupported;
                amac = MacString(ad.BluetoothAddress);
            }
        }
        catch { }

        List<string> radios = new List<string>();
        try
        {
            var rs = await Radio.GetRadiosAsync();
            foreach (Radio r in rs)
            {
                radios.Add("{\"kind\":\"" + r.Kind + "\",\"state\":\"" + r.State + "\",\"name\":\"" + Escape(r.Name) + "\"}");
            }
        }
        catch { }

        List<ScanEntry> list;
        lock (_lock)
        {
            list = found.Values
                .Where(v => _scanAll || v.HasHr || v.Known || !string.IsNullOrEmpty(v.Name) || v.HasData || v.Uuids.Count > 0)
                .OrderByDescending(v => v.HasHr)
                .ThenByDescending(v => v.Known)
                .ThenByDescending(v => !string.IsNullOrEmpty(v.Name))
                .ThenByDescending(v => v.Rssi)
                .Take(200)
                .ToList();
        }

        StringBuilder sb = new StringBuilder();
        sb.Append("{\"total\":").Append(_advertCount)
          .Append(",\"known\":").Append(_knownSeen)
          .Append(",\"adapter\":{\"le\":").Append(le ? "true" : "false")
          .Append(",\"central\":").Append(central ? "true" : "false")
          .Append(",\"peripheral\":").Append(peripheral ? "true" : "false")
          .Append(",\"classic\":").Append(classic ? "true" : "false")
          .Append(",\"name\":\"").Append(Escape(aname)).Append('"')
          .Append(",\"mac\":\"").Append(amac).Append("\"}")
          .Append(",\"radios\":[").Append(string.Join(",", radios.ToArray())).Append(']')
          .Append(",\"devices\":[");
        for (int i = 0; i < list.Count; i++)
        {
            ScanEntry v = list[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"mac\":\"").Append(MacString(v.Address)).Append('"')
              .Append(",\"name\":\"").Append(Escape(v.Name)).Append('"')
              .Append(",\"hr\":").Append(v.HasHr ? "true" : "false")
              .Append(",\"known\":").Append(v.Known ? "true" : "false")
              .Append(",\"paired\":").Append(v.Paired ? "true" : "false")
              .Append(",\"data\":").Append(v.HasData ? "true" : "false")
              .Append(",\"svc\":\"").Append(string.Join(",", v.Uuids.ToArray())).Append('"')
              .Append(",\"rssi\":").Append(v.Rssi).Append('}');
        }
        sb.Append("]}");
        WriteOwnOutput(_out, sb.ToString());
    }

    private static int _knownSeen;

    private static async Task AddKnownDevices(Dictionary<ulong, ScanEntry> found)
    {
        try
        {
            DeviceInformationCollection devices = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector());
            int n = 0;
            foreach (DeviceInformation di in devices)
            {
                if (n++ > 60) break;
                ulong addr = 0;
                string name = di.Name;
                bool paired = false;
                try { paired = di.Pairing != null && di.Pairing.IsPaired; }
                catch { }
                try
                {
                    BluetoothLEDevice dev = await BluetoothLEDevice.FromIdAsync(di.Id);
                    if (dev != null)
                    {
                        addr = dev.BluetoothAddress;
                        if (!string.IsNullOrEmpty(dev.Name)) name = dev.Name;
                    }
                }
                catch { }
                if (addr == 0) continue;
                _knownSeen++;
                ScanEntry e;
                lock (_lock)
                {
                    if (!found.TryGetValue(addr, out e))
                    {
                        e = new ScanEntry { Address = addr };
                        found[addr] = e;
                    }
                }
                e.Known = true;
                e.Paired = paired;
                if (!string.IsNullOrEmpty(name)) e.Name = name;
            }
        }
        catch { }
    }

    private static async Task RunConnect()
    {
        ulong mac = _macNumeric;
        if (mac == 0)
        {
            _status = "no device";
            Log("no mac given, waiting for the picked device");
            while (true)
            {
                WriteLive();
                await Task.Delay(3000);
            }
        }
        StartAdvertWatch(mac);
        Log("connect loop started, target=" + MacString(mac));
        int failures = 0;
        long lastDirectMs = 0;
        while (true)
        {
            bool everConnected = false;
            bool attempted = false;
            try
            {
                long nowForDirect = NowMs();
                bool direct = (nowForDirect - lastDirectMs > 30000);
                if (direct) lastDirectMs = nowForDirect;
                bool seen = direct || DeviceIsAdvertising();
                if (seen)
                {
                    attempted = true;
                    everConnected = await Connect(mac);
                }
                else
                {
                    _status = "waiting for broadcast";
                    WriteLive();
                    long nowMs = NowMs();
                    if (nowMs - _lastWaitLogMs > 60000)
                    {
                        _lastWaitLogMs = nowMs;
                        Log("waiting for advertisement from " + MacString(mac)
                            + " (band asleep / broadcast off / still linked to the phone?) lastSeen="
                            + (_lastAdvertMs > 0 ? ((nowMs - _lastAdvertMs) / 1000) + "s ago" : "never"));
                    }
                }
            }
            catch (Exception ex)
            {
                _status = "error: " + ex.Message;
                Log("connect error: " + ex.Message);
                WriteLive();
            }
            if (everConnected)
            {
                failures = 0;
                await Task.Delay(1200);
                continue;
            }
            if (attempted) failures++;
            bool busy = _status != null && _status.IndexOf("AccessDenied", StringComparison.OrdinalIgnoreCase) >= 0;
            if (busy) Log("access denied, waiting for the old link to drop");
            int delay = busy ? 12000 : Math.Min(9000, 1500 * Math.Max(1, failures));
            if (!DeviceIsAdvertising()) delay = Math.Min(delay, 1000);
            WriteLive();
            await Task.Delay(delay);
        }
    }

    private static long _lastWaitLogMs;

    private static async Task<bool> Connect(ulong mac)
    {
        _status = "connecting";
        _bpm = 0;
        _rr1 = 0;
        _rr2 = 0;
        _lastBeatUnix = 0;
        WriteLive();
        BluetoothLEDevice dev = null;
        GattDeviceService service = null;
        GattCharacteristic ch = null;
        try
        {
            dev = await BluetoothLEDevice.FromBluetoothAddressAsync(mac);
            if (dev == null)
            {
                _status = "device null";
                Log("device null " + MacString(mac));
                return false;
            }
            _deviceName = dev.Name ?? "";
            _deviceMac = MacString(mac);

            GattDeviceServicesResult svcResult = await dev.GetGattServicesForUuidAsync(HeartRateServiceUuid, BluetoothCacheMode.Uncached);
            if (svcResult.Status != GattCommunicationStatus.Success || svcResult.Services.Count == 0)
            {
                _status = "no hr service (" + svcResult.Status + ")";
                Log("no hr service " + MacString(mac) + " status=" + svcResult.Status);
                return false;
            }
            service = svcResult.Services[0];

            GattCharacteristicsResult chResult = await service.GetCharacteristicsForUuidAsync(HeartRateMeasurementUuid, BluetoothCacheMode.Uncached);
            if (chResult.Status != GattCommunicationStatus.Success || chResult.Characteristics.Count == 0)
            {
                _status = "no measurement char (" + chResult.Status + ")";
                Log("no measurement char status=" + chResult.Status);
                return false;
            }
            ch = chResult.Characteristics[0];
            ch.ValueChanged += OnValueChanged;
            GattCommunicationStatus ccc = await ch.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
            if (ccc != GattCommunicationStatus.Success)
            {
                _status = "cccd " + ccc;
                Log("cccd " + ccc);
                return false;
            }
            _status = "connected";
            Log("connected device='" + _deviceName + "' mac=" + MacString(mac));
            PauseAdvertWatch();
            WriteLive();

            int ticks = 0;
            while (dev.ConnectionStatus == BluetoothConnectionStatus.Connected)
            {
                await Task.Delay(1000);
                WriteLive();
                ticks++;
                if (ticks % 10 == 0) Log("alive bpm=" + _bpm + " conn=" + dev.ConnectionStatus);
            }
            _status = "closed";
            Log("link dropped, conn=" + dev.ConnectionStatus + " (going back to waiting for broadcast)");
            return true;
        }
        finally
        {
            if (ch != null) { try { ch.ValueChanged -= OnValueChanged; } catch { } }
            if (service != null) { try { service.Dispose(); } catch { } }
            if (dev != null) { try { dev.Dispose(); } catch { } }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            ResumeAdvertWatch();
        }
    }

    private static void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
    {
        try
        {
            byte[] data = new byte[args.CharacteristicValue.Length];
            using (DataReader reader = DataReader.FromBuffer(args.CharacteristicValue))
            {
                reader.ReadBytes(data);
            }
            if (data.Length < 2) return;
            byte flags = data[0];
            int hr;
            int rrOffset;
            if ((flags & 0x01) != 0)
            {
                if (data.Length < 3) return;
                hr = data[1] | (data[2] << 8);
                rrOffset = 3;
            }
            else
            {
                hr = data[1];
                rrOffset = 2;
            }
            _bpm = hr;
            _rr1 = 0;
            _rr2 = 0;
            if ((flags & 0x10) != 0 && data.Length >= rrOffset + 2)
            {
                _rr1 = data[rrOffset] | (data[rrOffset + 1] << 8);
                if (data.Length >= rrOffset + 4)
                {
                    _rr2 = data[rrOffset + 2] | (data[rrOffset + 3] << 8);
                }
            }
            _lastBeatUnix = Now();
        }
        catch
        {
        }
    }

    private static bool WriteOwnOutput(string path, string content)
    {
        try
        {
            string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string full = Path.GetFullPath(path);
            string prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string tmp = full + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(full)) File.Replace(tmp, full, null); else File.Move(tmp, full);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteLive()
    {
        try
        {
            long now = Now();
            double beatAge = _lastBeatUnix == 0 ? -1 : (now - _lastBeatUnix);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"bpm\":").Append(_bpm)
              .Append(",\"rr\":[").Append(_rr1).Append(',').Append(_rr2).Append(']')
              .Append(",\"ts\":").Append(now)
              .Append(",\"beatAge\":").Append(beatAge.ToString("0.0", CultureInfo.InvariantCulture))
              .Append(",\"status\":\"").Append(Escape(_status)).Append('"')
              .Append(",\"device\":\"").Append(Escape(_deviceName)).Append('"')
              .Append(",\"mac\":\"").Append(_deviceMac).Append("\"}");
            if (!WriteOwnOutput(_out, sb.ToString())) return;
            _writeFailLogged = false;
        }
        catch (Exception ex)
        {
            if (!_writeFailLogged)
            {
                _writeFailLogged = true;
                Log("write fail out=" + _out + " : " + ex.Message);
            }
        }
    }

    private static bool _writeFailLogged;
}
