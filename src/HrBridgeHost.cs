using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityModManagerNet;

namespace InfoHud
{
    /// <summary>心率桥（HrBridge.exe）的进程管理。</summary>
    internal static class HrBridgeHost
    {
        private static UnityModManager.ModEntry _entry;

        /// <summary>本游戏进程的 PID（传给 HrBridge 的 --parent，桥靠它判断父进程还在不在）。</summary>
        private static int _ownPid;

        internal static void Init(UnityModManager.ModEntry modEntry)
        {
            _entry = modEntry;
            try { _ownPid = Process.GetCurrentProcess().Id; } catch { _ownPid = 0; }
        }

        private static HrSettings S
        {
            get { return Main.Conf.Hr; }
        }

        /// <summary>mod 目录（Hr.ModPath 也转到这里）。</summary>
        internal static string ModDir
        {
            get
            {
                string p = _entry != null ? _entry.Path : "";
                if (string.IsNullOrEmpty(p)) return "";
                return p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        private static string ModPath
        {
            get { return ModDir; }
        }

        private const string BridgeExeName = "HrBridge.exe";

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        internal static string FilterMacInput(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder hex = new StringBuilder(12);
            for (int i = 0; i < raw.Length && hex.Length < 12; i++)
            {
                if (HexDigit(raw[i]) >= 0) hex.Append(char.ToUpperInvariant(raw[i]));
            }
            StringBuilder sb = new StringBuilder(17);
            for (int i = 0; i < hex.Length; i++)
            {
                if (i > 0 && (i & 1) == 0) sb.Append(':');
                sb.Append(hex[i]);
            }
            return sb.ToString();
        }

        internal static bool TryParseMacAddress(string text, out ulong value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim();
            if (s.Length != 17) return false;
            ulong v = 0;
            for (int i = 0; i < 6; i++)
            {
                int o = i * 3;
                if (i < 5 && s[o + 2] != ':') return false;
                int hi = HexDigit(s[o]);
                int lo = HexDigit(s[o + 1]);
                if (hi < 0 || lo < 0) return false;
                v |= ((ulong)(byte)((hi << 4) | lo)) << (8 * i);
            }
            if (v == 0) return false;
            value = v;
            return true;
        }

        internal static string FormatMac(ulong value)
        {
            StringBuilder sb = new StringBuilder(17);
            for (int i = 0; i < 6; i++)
            {
                if (i > 0) sb.Append(':');
                sb.Append(((byte)((value >> (8 * i)) & 0xff)).ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>Returns the fixed HrBridge.exe next to this mod, or an empty string.</summary>
        internal static string BridgeExePath()
        {
            try
            {
                string root = ModDir;
                if (string.IsNullOrEmpty(root)) return "";
                root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string exe = Path.GetFullPath(Path.Combine(root, BridgeExeName));
                string prefix = root + Path.DirectorySeparatorChar;
                return exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? exe : "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>桥每秒写一次的状态文件（Hr.ReadLive 读它）。</summary>
        internal static string LivePath
        {
            get { return Path.Combine(ModPath, "hr_live.json"); }
        }

        private static string ScanPath
        {
            get { return Path.Combine(ModPath, "hr_scan.json"); }
        }

        /// <summary>扫描 / 启动时的状态说明（设置页连接那一行显示它）。</summary>
        internal static string ScanMessage
        {
            get { return _scanMessage; }
        }

        /// <summary>扫描到的蓝牙适配器信息（设置页第二行）。</summary>
        internal static string ScanAdapter
        {
            get { return _scanAdapter; }
        }

        /// <summary>扫描到的设备列表（设置页逐行画出来）。</summary>
        internal static List<HrDevice> ScanDevices
        {
            get { return _scanDevices; }
        }

        /// <summary>正在扫描（Hr.CheckBridgeHealth 用它跳过健康检查）。</summary>
        internal static bool Scanning
        {
            get { return _scanning; }
        }

        /// <summary>「检测到另一个不由本 mod 管理的 HrBridge」那一行说明（没有就是空串）。</summary>
        internal static string BridgeNote
        {
            get { return _bridgeNote; }
        }

        private static Process _proc;
        private static float _lastBridgeStart = -100f;
        private static bool _autoScanned;

        private static bool _forceConnect;
        private static bool _manualStop;

        internal static bool ForceConnect
        {
            get { return _forceConnect; }
            set { _forceConnect = value; }
        }

        internal static bool ManualStop
        {
            get { return _manualStop; }
            set { _manualStop = value; }
        }

        private static readonly List<HrDevice> _scanDevices = new List<HrDevice>();
        private static Process _scanProc;
        private static float _scanStart = -1f;
        private static bool _scanning;
        private static string _scanMessage = "";
        private static string _scanAdapter = "";

        // ---------- bridge ----------

        /// <summary>这个 mod **自己启动**的那个 HrBridge 的 PID 与启动时刻。</summary>
        private static int _bridgePid;
        private static long _bridgeStartTicks;

        /// <summary>检测到「不是本 mod 启动的 HrBridge」时的一句话，显示在设置页连接状态后面。</summary>
        private static string _bridgeNote = "";
        /// <summary>上一次报过的外部进程 PID（只在 PID 变化时写日志，避免每帧刷屏）。</summary>
        private static int _externalBridgePid;

        private static void LogBridge(string msg)
        {
            if (!Main.DetailedLogEnabled) return;
            try
            {
                if (_entry != null) _entry.Logger.Log("InfoHud: [bridge] " + msg);
            }
            catch
            {
            }
        }

        private static bool BridgeAlive()
        {
            try
            {
                return _proc != null && !_proc.HasExited;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>记下「这是我们启动的进程」（PID + 启动时刻，PID 被系统复用后不会误认）。</summary>
        private static void RememberOwnBridge(Process p)
        {
            _proc = p;
            _bridgePid = 0;
            _bridgeStartTicks = 0;
            if (p == null) return;
            try { _bridgePid = p.Id; } catch { }
            try { _bridgeStartTicks = p.StartTime.ToUniversalTime().Ticks; } catch { }
            LogBridge("started pid=" + _bridgePid);
            _bridgeNote = "";
        }

        private static void ClearOwnBridge()
        {
            _proc = null;
            _bridgePid = 0;
            _bridgeStartTicks = 0;
        }

        /// <summary>枚举同名进程，找出**不是我们启动的**那些。</summary>
        private static bool DetectExternalBridge()
        {
            try
            {
                Process[] running = Process.GetProcessesByName("HrBridge");
                for (int i = 0; i < running.Length; i++)
                {
                    Process p = running[i];
                    if (p == null) continue;
                    int pid = 0;
                    try { pid = p.Id; } catch { }
                    if (pid <= 0) continue;
                    if (pid == _bridgePid && _bridgePid > 0) continue;
                    if (pid == _ownPid) continue;
                    if (pid != _externalBridgePid)
                    {
                        _externalBridgePid = pid;
                        LogBridge("external HrBridge detected pid=" + pid + " (not managed by this mod)");
                    }
                    _bridgeNote = Main.Tr(
                        "another HrBridge is running (PID " + pid + "), not managed by this mod",
                        "检测到另一个 HrBridge（PID " + pid + "），不由本 mod 管理");
                    return true;
                }
                _externalBridgePid = 0;
                _bridgeNote = "";
            }
            catch
            {
            }
            return false;
        }

        internal static void EnsureBridge()
        {
            if (!S.Enabled || !S.BridgeAutoStart) return;
            if (_scanning) return;
            if (string.IsNullOrEmpty(S.DeviceMac)) return;
            ulong macValue;
            if (!TryParseMacAddress(S.DeviceMac, out macValue))
            {
                _scanMessage = "invalid MAC";
                return;
            }
            if (_manualStop) return;
            if (!S.AutoConnect && !_forceConnect) return;
            if (BridgeAlive()) return;
            if (_proc != null && !BridgeAlive())
            {
                LogBridge("exited pid=" + _bridgePid);
                ClearOwnBridge();
            }
            // 先过 3 秒节流：DetectExternalBridge 会枚举全系统进程，不能每帧跑。
            if (Time.realtimeSinceStartup - _lastBridgeStart < 3f) return;
            _lastBridgeStart = Time.realtimeSinceStartup;
            if (DetectExternalBridge())
            {
                return;
            }
            string exe = BridgeExePath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                _scanMessage = "HrBridge.exe not found";
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = ModPath;
                string args = "--mac-numeric " + macValue.ToString(CultureInfo.InvariantCulture);
                if (_ownPid > 0) args += " --parent " + _ownPid;
                if (Main.DetailedLogEnabled) args += " --detailed-log";
                psi.Arguments = args;
                RememberOwnBridge(Process.Start(psi));
            }
            catch (Exception e)
            {
                _scanMessage = "bridge start failed: " + e.Message;
                LogBridge("start failed: " + e.Message);
                ClearOwnBridge();
            }
        }

        /// <summary>只停自己启动的那个（用户手动开的同名人家的进程不动）。</summary>
        internal static void StopBridge()
        {
            KillOwnBridge();
        }

        internal static void RestartBridge()
        {
            KillOwnBridge();
            _lastBridgeStart = -100f;
        }

        /// <summary>原 KillAllBridges 的替代品 —— 只杀 `_proc` 这一个。</summary>
        private static void KillOwnBridge()
        {
            try
            {
                if (_proc != null && !_proc.HasExited)
                {
                    int pid = _bridgePid;
                    try { if (pid <= 0) pid = _proc.Id; } catch { }
                    _proc.Kill();
                    LogBridge("killed pid=" + pid);
                }
            }
            catch
            {
            }
            ClearOwnBridge();
        }

        internal static void StartScan()
        {
            if (_scanProc != null && !_scanProc.HasExited) return;
            string exe = BridgeExePath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                _scanMessage = "HrBridge.exe not found";
                return;
            }
            StopBridge();
            _scanning = true;
            _scanAdapter = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = ModPath;
                psi.Arguments = "--scan --timeout 12" + (S.ScanAll ? " --all" : "")
                    + (Main.DetailedLogEnabled ? " --detailed-log" : "");
                _scanDevices.Clear();
                _scanMessage = "Scanning...";
                _scanProc = Process.Start(psi);
                _scanStart = Time.realtimeSinceStartup;
            }
            catch (Exception e)
            {
                _scanMessage = "scan failed: " + e.Message;
                _scanProc = null;
                _scanning = false;
            }
        }

        internal static void AutoScanOnce()
        {
            if (_autoScanned) return;
            if (!S.Enabled || !S.BridgeAutoStart) return;
            if (!string.IsNullOrEmpty(S.DeviceMac)) return;
            _autoScanned = true;
            if (!_scanning) StartScan();
        }

        internal static void StopScan()
        {
            try
            {
                if (_scanProc != null && !_scanProc.HasExited) _scanProc.Kill();
            }
            catch
            {
            }
            _scanProc = null;
            _scanning = false;
        }

        private static bool JT(JToken t)
        {
            return t != null && t.Type == JTokenType.Boolean && (bool)t;
        }

        internal static void TickScan()
        {
            if (_scanProc == null) return;
            if (Time.realtimeSinceStartup - _scanStart > 60f)
            {
                StopScan();
                _scanMessage = "Scan timeout";
                return;
            }
            if (!_scanProc.HasExited) return;
            _scanProc = null;
            _scanning = false;
            try
            {
                if (!File.Exists(ScanPath))
                {
                    _scanMessage = "No scan result";
                    return;
                }
                JObject root = JObject.Parse(File.ReadAllText(ScanPath, Encoding.UTF8));
                JArray arr = root["devices"] as JArray;
                _scanDevices.Clear();
                if (arr != null)
                {
                    foreach (JToken t in arr)
                    {
                        JObject o = t as JObject;
                        if (o == null) continue;
                        _scanDevices.Add(new HrDevice
                        {
                            Mac = (string)o["mac"],
                            Name = (string)o["name"],
                            HasHr = o["hr"] != null && o["hr"].Type == JTokenType.Boolean && (bool)o["hr"],
                            Known = o["known"] != null && o["known"].Type == JTokenType.Boolean && (bool)o["known"],
                            Paired = o["paired"] != null && o["paired"].Type == JTokenType.Boolean && (bool)o["paired"],
                            HasData = o["data"] != null && o["data"].Type == JTokenType.Boolean && (bool)o["data"],
                            Svc = (string)o["svc"]
                        });
                    }
                }
                int total = root["total"] != null && root["total"].Type != JTokenType.Null ? (int)root["total"] : 0;
                int known = root["known"] != null && root["known"].Type != JTokenType.Null ? (int)root["known"] : 0;
                _scanMessage = "found " + _scanDevices.Count + " (adverts=" + total + ", known=" + known + ")";
                JObject ad = root["adapter"] as JObject;
                string adapter = "";
                if (ad != null)
                {
                    adapter = "adapter: LE=" + JT(ad["le"]) + " central=" + JT(ad["central"]) + " peripheral=" + JT(ad["peripheral"]) + " classic=" + JT(ad["classic"]) + "  " + ((string)ad["name"] ?? "");
                }
                JArray radios = root["radios"] as JArray;
                if (radios != null)
                {
                    foreach (JToken r in radios)
                    {
                        JObject ro = r as JObject;
                        if (ro == null) continue;
                        if ((string)ro["kind"] == "Bluetooth") adapter += "   BT=" + (string)ro["state"];
                    }
                }
                _scanAdapter = adapter;
            }
            catch (Exception e)
            {
                _scanMessage = "scan parse error: " + e.Message;
            }
        }
    }
}
