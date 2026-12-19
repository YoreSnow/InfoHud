using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Runtime.InteropServices;
using ADOFAI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityModManagerNet;

namespace InfoHud
{
    public class HrSettings
    {
        public bool Enabled;
        public float X = 24f;
        public float Y = 760f;
        public float FontSize = 20f;
        public bool ShowHearts = true;
        public Color HeartColor = new Color(0.93f, 0.22f, 0.32f, 1f);
        public Color ValueColor = Color.white;
        /// <summary>Legacy settings slot; the executable is always HrBridge.exe in the mod directory.</summary>
        public string BridgeName = "HrBridge.exe";
        public bool BridgeAutoStart;
        public bool ScanAll;
        public string DeviceMac = "";
        public string DeviceName = "";
        /// <summary>要不要在开游戏时自动连接「上面已经选好的那台」设备。</summary>
        public bool AutoConnect;
        public bool RecordEnabled;
        /// <summary>心率列要不要写进回放文件。</summary>
        public bool RecordBpm;
        /// <summary>是否连时间一起记（回放文件里的墙钟列）。</summary>
        public bool RecordWall;
        public bool AutoSaveOnClear;
        public bool AutoSaveOnDeath;
        public float AutoSaveDeathPercent;
        public bool SaveHotkeyCtrl;
        public string SaveHotkeyName = "F7";
        public bool ReplayEnabled;
        public string ReplayFile = "";
        /// <summary>只在游戏内（真正进关卡）显示心率框。</summary>
        public bool OnlyInGame;
        /// <summary>心跳幅度倍率。</summary>
        public float BeatPulse = 1f;
    }

    internal sealed class HrDevice
    {
        public string Mac;
        public string Name;
        public bool HasHr;
        public bool Known;
        public bool Paired;
        public bool HasData;
        public string Svc;
    }

    internal static class Hr
    {
        private static UnityModManager.ModEntry _entry;


        private static float _lastLiveRead = -100f;
        /// <summary>上一次读到的 live 文件的 (写入时刻, 长度)，用它判断「内容有没有变」。</summary>
        private static long _liveFileTicks = -1;
        private static long _liveFileLen = -1;
        private static int _liveBpm;
        private static double _liveBeatAge = -1;
        private static string _liveStatus = "";
        private static string _liveDevice = "";
        private static string _liveDeviceMac = "";
        private static bool _liveAlive;
        private static string _liveParseError = "";
        /// <summary>桥写 live 文件时的时间戳（unix 秒）。</summary>
        private static long _liveTs;
        /// <summary>上次因为「桥太久没更新」重启它的时间（60 秒冷却）。</summary>
        private static float _lastBridgeKick = -100f;

        private static readonly List<float> _recT = new List<float>();
        private static readonly List<int> _recBpm = new List<int>();
        /// <summary>这一局结束时的 X 精准度（0..1），写进回放文件名里。</summary>
        private static float _recXacc;
        private static readonly List<int> _recWall = new List<int>();
        private static long _recWallStartMs;
        private static float _lastSample = -100f;
        private static bool _recActive;
        private static bool _savedAttempt;
        private static int _recController = -1;
        private static States _recPrevState = States.Start;
        private static float _lastMapTime;
        private static float _recMapTotal;
        private static float _recStartMapTime;
        private static string _recSongName = "";
        private static string _recSongArtist = "";
        private static string _recSongAuthor = "";
        private static double _recSongChartBpm;
        private static int _recSongTiles;

        private static float[] _replayT = new float[0];
        private static int[] _replayBpm = new int[0];
        private static int[] _replayWall = new int[0];
        private static long _replayWallStartMs;
        private static bool _replayHasWall;
        private static float _replayTailStart = -1f;
        private static long _replayTailBaseMs;
        private static float _replayTailLastMapTime;
        private static bool _replayLoaded;
        private static string _lastReplayFile;
        private static string _replaySong = "";
        private static string _replayInfo = "";
        private static string _lastResultText = "";
        private static float _lastResultTime = -100f;

        private static float _beatPhase;
        private static float _bpmAnim = 60f;

        private static readonly Main.BoxCache _box = new Main.BoxCache();
        private static readonly Dictionary<int, Texture2D> _hearts = new Dictionary<int, Texture2D>();
        /// <summary>心形纹理的 LRU 顺序（末尾 = 最近用过）。</summary>
        private static readonly List<int> _heartOrder = new List<int>();
        /// <summary>最多保留几个尺寸（超过就淘汰最久没用的那张）。</summary>
        private const int HeartCacheLimit = 4;
        private static int _dragId;
        private static Vector2 _dragOffset;

        private static KeyCode _saveKey = KeyCode.F7;
        private static string _saveKeyName = "";
        private static bool _saveKeyValid;

        private static bool _foldBridge = true;
        private static bool _foldBox = true;
        private static bool _foldManualMac;

        private static string ModPath
        {
            get { return HrBridgeHost.ModDir; }
        }

        /// <summary>mod 目录。</summary>
        internal static string ModDir
        {
            get { return HrBridgeHost.ModDir; }
        }

        private static string LivePath
        {
            get { return HrBridgeHost.LivePath; }
        }

        private static string RecordsDir
        {
            get { return Path.Combine(ModPath, "HrRecords"); }
        }

        private static HrSettings S
        {
            get { return Main.Conf.Hr; }
        }

        internal static void Init(UnityModManager.ModEntry modEntry)
        {
            _entry = modEntry;
            if (Main.Conf != null && Main.Conf.Hr != null)
            {
                Main.Conf.Hr.BridgeName = "HrBridge.exe";
                string normalizedMac = HrBridgeHost.FilterMacInput(Main.Conf.Hr.DeviceMac);
                ulong parsedMac;
                Main.Conf.Hr.DeviceMac = HrBridgeHost.TryParseMacAddress(normalizedMac, out parsedMac)
                    ? HrBridgeHost.FormatMac(parsedMac) : "";
            }
            HrBridgeHost.Init(modEntry);
        }

        internal static void OnDisable()
        {
            try { FlushExitRecord(); } catch { }
            HrBridgeHost.StopBridge();
            HrBridgeHost.StopScan();
            if (_pickReq != null)
            {
                try { AdoNativePick.NativeFilePick.Abandon(_pickReq); } catch { }
                _pickReq = null;
            }
        }


        /// <summary>用户点了「连接」或者刚在列表里选了一台设备。</summary>
        internal static void ConnectNow()
        {
            HrBridgeHost.ManualStop = false;
            HrBridgeHost.ForceConnect = true;
            HrBridgeHost.RestartBridge();
        }

        /// <summary>用户点了「断开」。</summary>
        internal static void DisconnectNow()
        {
            HrBridgeHost.ManualStop = true;
            HrBridgeHost.ForceConnect = false;
            HrBridgeHost.StopBridge();
            _liveBpm = 0;
            _liveBeatAge = -1;
            _liveStatus = "disconnected";
            _liveAlive = false;
        }

        /// <summary>连接状态。</summary>
        internal static bool IsConnected
        {
            get { return _liveAlive && _liveStatus == "connected"; }
        }


        private static void ReadLive()
        {
            if (Time.realtimeSinceStartup - _lastLiveRead < 0.2f) return;
            _lastLiveRead = Time.realtimeSinceStartup;
            try
            {
                if (!File.Exists(LivePath))
                {
                    _liveAlive = false;
                    _liveFileTicks = -1;
                    _liveFileLen = -1;
                    return;
                }
                FileInfo fi = new FileInfo(LivePath);
                long ticks = fi.LastWriteTimeUtc.Ticks;
                long len = fi.Length;
                if (ticks == _liveFileTicks && len == _liveFileLen)
                {
                    return;
                }
                _liveFileTicks = ticks;
                _liveFileLen = len;
                string text = File.ReadAllText(LivePath, Encoding.UTF8);
                JObject o;
                if (!TryParseLive(text, out o))
                {
                    _liveBpm = 0;
                    _liveBeatAge = -1;
                    _liveStatus = "parse error: " + _liveParseError;
                    _liveAlive = true;
                    return;
                }
                _liveParseError = "";
                _liveBpm = o["bpm"] != null && o["bpm"].Type != JTokenType.Null ? (int)o["bpm"] : 0;
                _liveBeatAge = o["beatAge"] != null && o["beatAge"].Type != JTokenType.Null ? (double)o["beatAge"] : -1;
                _liveStatus = (string)o["status"] ?? "";
                _liveDevice = (string)o["device"] ?? "";
                _liveDeviceMac = (string)o["mac"] ?? "";
                _liveTs = o["ts"] != null && o["ts"].Type != JTokenType.Null ? (long)o["ts"] : 0;
                _liveAlive = true;
            }
            catch
            {
            }
        }

        private static readonly Regex _rxRrPair = new Regex(",\"rr\":(-?\\d+),(-?\\d+)");

        private static bool TryParseLive(string text, out JObject o)
        {
            o = null;
            try
            {
                o = JObject.Parse(text);
                return true;
            }
            catch (Exception e)
            {
                _liveParseError = e.Message;
            }
            string repaired = _rxRrPair.Replace(text, ",\"rr\":[$1,$2]", 1);
            if (repaired != text)
            {
                try
                {
                    o = JObject.Parse(repaired);
                    return true;
                }
                catch (Exception e2)
                {
                    _liveParseError = e2.Message;
                }
            }
            return false;
        }

        private static bool LiveHasSignal
        {
            get { return _liveBpm > 0 && _liveBeatAge >= 0 && _liveBeatAge <= 5.0; }
        }

        /// <summary>桥每写一次 live 文件都会带 ts； 超过 20 秒没更新 = 桥卡住了（例如卡在 GATT 连接调用里，进程还活着但什么都不做）， 这时候踢它一次（60 秒内只踢一次，避免反复重启）。</summary>
        private static void CheckBridgeHealth()
        {
            if (!S.Enabled || !S.BridgeAutoStart) return;
            if (HrBridgeHost.ManualStop || HrBridgeHost.Scanning) return;
            if (string.IsNullOrEmpty(S.DeviceMac)) return;
            if (!_liveAlive || _liveTs <= 0) return;
            long age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _liveTs;
            if (age < 20) return;
            if (Time.realtimeSinceStartup - _lastBridgeKick < 60f) return;
            _lastBridgeKick = Time.realtimeSinceStartup;
            if (_entry != null)
            {
                _entry.Logger.Log("InfoHud: heart-rate bridge silent for " + age + "s (status='" + _liveStatus + "'), restarting it");
            }
            _liveAlive = false;
            HrBridgeHost.RestartBridge();
        }

        /// <summary>只读状态行。</summary>
        public static string StatusText
        {
            get
            {
                try
                {
                    return _liveAlive ? StatusLine() : Main.Tr("bridge not running", "蓝牙桥未运行");
                }
                catch
                {
                    return "";
                }
            }
        }

        /// <summary>把桥写的原始状态翻成一句人话（设置页「连接」那一行）。</summary>
        internal static string StatusLine()
        {
            string s = _liveStatus ?? "";
            if (s == "connected") return Main.Tr("connected", "已连接");
            if (s == "connecting") return Main.Tr("connecting…", "正在连接…");
            if (s == "waiting for broadcast")
                return Main.Tr("waiting for the band's heart-rate broadcast — turn it on and it connects by itself (no re-scan needed)",
                    "等待手环的心率广播：打开广播后会自动连上（不用再扫描）");
            if (s == "closed") return Main.Tr("link dropped, reconnecting…", "连接断了，正在自动重连…");
            if (s == "no device") return Main.Tr("no device picked yet", "还没选设备");
            if (s == "disconnected") return Main.Tr("disconnected", "已断开");
            if (s.StartsWith("no hr service"))
                return Main.Tr("device found but it exposes no heart-rate service (is the broadcast on?)",
                    "连上了但没找到心率服务（手环的心率广播开了吗？）");
            if (s.StartsWith("no measurement char"))
                return Main.Tr("heart-rate service found, but no measurement characteristic",
                    "找到了心率服务，但没有测量特征值");
            if (s.StartsWith("cccd"))
                return Main.Tr("could not subscribe to heart-rate notifications", "订阅心率通知失败");
            if (s.StartsWith("device null"))
                return Main.Tr("device not reachable (asleep? already linked to the phone?)",
                    "连不到设备（手环睡了？还连着手机？）");
            if (s.IndexOf("AccessDenied", StringComparison.OrdinalIgnoreCase) >= 0)
                return Main.Tr("the old link is still busy — waiting for Windows to release it", "上一条连接还占着，等 Windows 释放（约十几秒）");
            if (s.StartsWith("error:")) return Main.Tr("bridge error: ", "蓝牙桥出错：") + s.Substring(6).Trim();
            if (s.StartsWith("fatal")) return Main.Tr("bridge crashed: ", "蓝牙桥崩了：") + s.Substring(5).Trim();
            return s;
        }

        // ---------- replay ----------

        internal const string ReplayExt = ".hrplay";

        /// <summary>回放放完之后，时间框还要按真实时间继续走多久再冻住。</summary>
        internal const float ReplayTailSeconds = 180f;

        /// <summary>是否真正在关卡里（与 InfoHud.OnUpdate 的判定一致）。</summary>
        internal static bool InLevel
        {
            get
            {
                try
                {
                    scrController ctrl = scrController.instance;
                    if (ctrl == null || !ctrl.gameworld) return false;
                    scrLevelMaker lm = scrLevelMaker.instance;
                    return lm != null && lm.listFloors != null && lm.listFloors.Count > 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        internal static bool ReplayLoaded
        {
            get { return _replayLoaded; }
        }

        internal static bool ResultsAverageBpm(out int bpm)
        {
            bpm = 0;
            try
            {
                if (Main.ReplayFeatureOn && _replayLoaded && _replayBpm != null && _replayBpm.Length > 0)
                {
                    if (AverageOf(_replayBpm, out bpm)) return true;
                }
            }
            catch
            {
            }
            try
            {
                return AverageOf(_recBpm, out bpm);
            }
            catch
            {
                bpm = 0;
                return false;
            }
        }

        private static bool AverageOf(List<int> values, out int bpm)
        {
            bpm = 0;
            long sum = 0;
            int n = 0;
            for (int i = 0; i < values.Count; i++)
            {
                int v = values[i];
                if (v <= 0) continue;
                sum += v;
                n++;
            }
            if (n <= 0) return false;
            bpm = (int)Math.Round((double)sum / n);
            return bpm > 0;
        }

        private static bool AverageOf(int[] values, out int bpm)
        {
            bpm = 0;
            long sum = 0;
            int n = 0;
            if (values == null) return false;
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                if (v <= 0) continue;
                sum += v;
                n++;
            }
            if (n <= 0) return false;
            bpm = (int)Math.Round((double)sum / n);
            return bpm > 0;
        }

        internal static void UnloadReplay()
        {
            _replayLoaded = false;
            _replayT = new float[0];
            _replayBpm = new int[0];
            _replayWall = new int[0];
            _replayWallStartMs = 0;
            _replayHasWall = false;
            _replayTailStart = -1f;
            _lastReplayFile = "";
            _replaySong = "";
            _replayInfo = "";
            S.ReplayFile = "";
            S.ReplayEnabled = false;
            try { Live.LoadReplayJson(null); } catch { }
            Main.RequestSave();
        }

        /// <summary>退出重进游戏后**自动卸载心率回放文件**。</summary>
        internal static void ResetReplayOnStartup()
        {
            bool had = _replayLoaded || S.ReplayEnabled || !string.IsNullOrEmpty(S.ReplayFile);
            _replayLoaded = false;
            _replayT = new float[0];
            _replayBpm = new int[0];
            _replayWall = new int[0];
            _replayWallStartMs = 0;
            _replayHasWall = false;
            _replayTailStart = -1f;
            _lastReplayFile = "";
            _replaySong = "";
            _replayInfo = "";
            S.ReplayFile = "";
            S.ReplayEnabled = false;
            if (had)
            {
                Main.SaveSettingsNow();
                if (_entry != null)
                {
                    _entry.Logger.Log("Hr: replay file unloaded on startup");
                }
            }
        }

        // ---------- Windows 原生文件选择框（独立进程，绝不阻塞主线程） ----------

        private static AdoNativePick.PickRequest _pickReq;

        /// <summary>浏览框（原生对话框）是否正开着 —— 设置页把按钮画成「等待选择…」用。</summary>
        internal static bool ReplayPickerBusy { get { return AdoNativePick.NativeFilePick.Busy(_pickReq); } }

        /// <summary>点「选择回放文件…」：起一个 STA 线程弹 Windows 文件对话框，立刻返回。</summary>
        internal static void BeginPickReplayFile()
        {
            if (_pickReq != null) return;
            string dir = RecordsDir;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch
            {
            }
            AdoNativePick.NativeFilePick.Log = delegate (string s)
            {
                if (_entry != null && Main.DetailedLogEnabled) _entry.Logger.Log("Hr" + s);
            };

            _pickReq = AdoNativePick.NativeFilePick.BeginFile(
                Main.Tr("Choose a heart rate replay file", "选择心率回放文件"),
                Main.Tr("Heart rate replay", "心率回放文件") + " (*" + ReplayExt + ")|*" + ReplayExt
                    + "|" + Main.Tr("All files", "所有文件") + " (*.*)|*.*",
                dir, ReplayExt.TrimStart('.'));
            if (_entry != null && Main.DetailedLogEnabled) _entry.Logger.Log("Hr.BeginPickReplayFile dir=" + dir);
        }

        /// <summary>每帧（主线程）看一眼选择框有没有结束。</summary>
        private static void TickPickReplayFile()
        {
            if (_pickReq == null) return;
            if (!AdoNativePick.NativeFilePick.Poll(_pickReq)) return;

            AdoNativePick.PickRequest req = _pickReq;
            _pickReq = null;
            if (_entry != null)
            {
                if (Main.DetailedLogEnabled)
                {
                    _entry.Logger.Log("Hr.PickReplayFile done path=" + (req.Path == null ? "<cancel>" : req.Path)
                        + (req.Failed ? " failed=" + req.Error : ""));
                }
                else
                {
                    _entry.Logger.Log("Hr.PickReplayFile done " + (req.Failed ? "failed" : (req.Path == null ? "<cancel>" : "selected")));
                }
            }
            if (req.Failed && !string.IsNullOrEmpty(req.Error))
            {
                _replayInfo = Main.Tr("File dialog failed: ", "打开文件对话框失败：") + req.Error;
                return;
            }
            if (string.IsNullOrEmpty(req.Path)) return;

            S.ReplayFile = req.Path;
            S.ReplayEnabled = true;
            LoadReplay(req.Path);
            Main.RequestSave();
        }

        private static void LoadReplay(string path)
        {
            _replayLoaded = false;
            _replayT = new float[0];
            _replayBpm = new int[0];
            _replayWall = new int[0];
            _replayWallStartMs = 0;
            _replayHasWall = false;
            _replayTailStart = -1f;
            _replaySong = "";
            _lastReplayFile = path ?? "";
            if (string.IsNullOrEmpty(path))
            {
                try { Live.LoadReplayJson(null); } catch { }
                return;
            }
            try
            {
                if (!File.Exists(path))
                {
                    _replayInfo = Main.Tr("File not found: ", "文件不存在：") + path;
                    return;
                }
                JObject root = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
                JArray samples = root["samples"] as JArray;
                if (samples == null)
                {
                    _replayInfo = Main.Tr("No samples in this file", "文件里没有采样数据");
                    return;
                }
                string song = root["song"] != null ? (string)root["song"] : "";
                long wallStart = 0;
                try { if (root["wallStart"] != null) wallStart = (long)root["wallStart"]; }
                catch { wallStart = 0; }
                bool hasWall = wallStart > 0;
                List<float> ts = new List<float>();
                List<int> bpms = new List<int>();
                List<int> walls = new List<int>();
                foreach (JToken t in samples)
                {
                    JArray pair = t as JArray;
                    if (pair == null || pair.Count < 2) continue;
                    ts.Add((float)pair[0]);
                    bpms.Add((int)pair[1]);
                    if (pair.Count < 3)
                    {
                        hasWall = false;
                        walls.Add(0);
                    }
                    else
                    {
                        walls.Add((int)pair[2]);
                    }
                }
                _replayT = ts.ToArray();
                _replayBpm = bpms.ToArray();
                _replayWall = walls.ToArray();
                _replayWallStartMs = wallStart;
                _replayHasWall = hasWall && _replayT.Length > 0 && _replayWall.Length == _replayT.Length;
                _replayLoaded = _replayT.Length > 0;
                _replaySong = song == null ? "" : song;
                try { Live.LoadReplayJson(root); }
                catch (Exception e) { if (_entry != null) Main.LogException("Hr.LoadDanmaku", e); }
                if (_replayLoaded)
                {
                    _replayInfo = Main.Tr("Loaded: ", "已加载：") + Path.GetFileName(path)
                        + "  (" + _replayT.Length + " " + Main.Tr("samples", "个采样")
                        + (_replaySong.Length > 0 ? ", " + _replaySong : "") + ")";
                }
                else
                {
                    _replayInfo = Main.Tr("No samples in this file", "文件里没有采样数据");
                }
            }
            catch (Exception e)
            {
                _replayInfo = Main.Tr("Load failed: ", "加载失败：") + e.Message;
                if (_entry != null) Main.LogException("Hr.LoadReplay", e);
            }
        }

        private static int ReplayBpmAt(float mapTime)
        {
            if (!_replayLoaded || _replayT.Length == 0) return 0;
            if (mapTime <= _replayT[0]) return _replayBpm[0];
            if (mapTime >= _replayT[_replayT.Length - 1]) return _replayBpm[_replayBpm.Length - 1];
            int lo = 0, hi = _replayT.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (_replayT[mid] <= mapTime) lo = mid; else hi = mid;
            }
            float span = _replayT[hi] - _replayT[lo];
            if (span <= 0.0001f) return _replayBpm[lo];
            float k = (mapTime - _replayT[lo]) / span;
            return Mathf.RoundToInt(Mathf.Lerp(_replayBpm[lo], _replayBpm[hi], k));
        }

        /// <summary>回放时该显示的墙上时间（Unix 毫秒）。</summary>
        internal static bool TryReplayClock(float mapTime, out long wallMs)
        {
            wallMs = 0;
            if (!_replayLoaded || !_replayHasWall || _replayT.Length == 0) return false;

            int n = _replayT.Length;
            if (mapTime < _replayTailLastMapTime - 0.5f) _replayTailStart = -1f;
            _replayTailLastMapTime = mapTime;

            if (mapTime <= _replayT[n - 1])
            {
                _replayTailStart = -1f;
                if (mapTime <= _replayT[0])
                {
                    wallMs = _replayWallStartMs;
                    return true;
                }
                int lo = 0, hi = n - 1;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) / 2;
                    if (_replayT[mid] <= mapTime) lo = mid; else hi = mid;
                }
                float span = _replayT[hi] - _replayT[lo];
                float k = span <= 0.0001f ? 0f : (mapTime - _replayT[lo]) / span;
                wallMs = _replayWallStartMs + _replayWall[lo]
                    + (long)Math.Round((_replayWall[hi] - _replayWall[lo]) * (double)k);
                return true;
            }

            if (_replayTailStart < 0f)
            {
                _replayTailStart = Time.unscaledTime;
                _replayTailBaseMs = _replayWallStartMs + _replayWall[n - 1];
            }
            float passed = Time.unscaledTime - _replayTailStart;
            if (passed < 0f) passed = 0f;
            if (passed > ReplayTailSeconds) passed = ReplayTailSeconds;
            wallMs = _replayTailBaseMs + (long)Math.Round(passed * 1000f);
            return true;
        }

        // ---------- tick ----------

        /// <summary>弹幕录制要跟着心率的录制状态走（只在 PlayerControl / Checkpoint 期间录）。</summary>
        internal static bool RecordingNow
        {
            get { return _recActive; }
        }

        /// <summary>录制 / 回放弹幕也要用这条轴，所以从 private 放开成 internal。</summary>
        internal static float CurrentMapTime
        {
            get
            {
                try
                {
                    scrConductor con = scrConductor.instance;
                    if (con == null) return 0f;
                    float t = (float)(con.addoffset + con.songposition_minusi);
                    if (t < 0f) t = 0f;
                    return t;
                }
                catch
                {
                    return 0f;
                }
            }
        }

        internal static void Tick()
        {
            HrBridgeHost.AutoScanOnce();
            HrBridgeHost.EnsureBridge();
            HrBridgeHost.TickScan();
            ReadLive();
            CheckBridgeHealth();

            TickPickReplayFile();
            bool replayOn = Main.Conf.Hr.ReplayEnabled && Main.ReplayFeatureOn;
            string want = S.ReplayFile == null ? "" : S.ReplayFile.Trim();
            if (Main.ReplayFeatureOn && want.Length > 0 && want != _lastReplayFile)
            {
                if (!S.ReplayEnabled)
                {
                    S.ReplayEnabled = true;
                    replayOn = true;
                    Main.RequestSave();
                    if (_entry != null)
                    {
                        _entry.Logger.Log(Main.DetailedLogEnabled
                            ? "Hr: replay path set externally, auto-enabled " + want
                            : "Hr: replay path set externally, auto-enabled");
                    }
                }
                LoadReplay(want);
            }
            if (!replayOn)
            {
                _replayLoaded = false;
                _lastReplayFile = "";
            }

            CheckSaveHotkey();
            TickRecording();
            TickBeat();
        }

        private static void TickBeat()
        {
            int bpm = DisplayBpm();
            float target = bpm > 0 ? bpm : 60f;
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.1f) dt = 0.1f;
            _bpmAnim += (target - _bpmAnim) * Mathf.Clamp01(dt * 6f);
            if (Mathf.Abs(target - _bpmAnim) < 0.5f) _bpmAnim = target;
            _beatPhase += dt * _bpmAnim / 60f;
            if (_beatPhase >= 1f) _beatPhase -= Mathf.Floor(_beatPhase);
        }

        private static void CheckSaveHotkey()
        {
            if (!Main.ReplayMasterOn) return;
            string name = S.SaveHotkeyName;
            if (string.IsNullOrEmpty(name))
            {
                _saveKey = KeyCode.None;
                return;
            }
            if (!_saveKeyValid || name != _saveKeyName)
            {
                KeyCode parsed;
                _saveKey = Enum.TryParse(name, true, out parsed) ? parsed : KeyCode.None;
                _saveKeyName = name;
                _saveKeyValid = true;
            }
            if (_saveKey == KeyCode.None) return;
            bool ctrlOk = !S.SaveHotkeyCtrl
                || Input.GetKey(KeyCode.LeftControl)
                || Input.GetKey(KeyCode.RightControl);
            if (ctrlOk && Input.GetKeyDown(_saveKey))
            {
                SaveRecord("manual", CurrentProgress());
            }
        }

        private static void TickRecording()
        {
            if (!Main.ReplayMasterOn)
            {
                _recActive = false;
                _recT.Clear();
                _recBpm.Clear();
                _recWall.Clear();
                _recWallStartMs = 0;
                _lastSample = -100f;
                _savedAttempt = true;
                Live.BeginRecord();
                return;
            }
            if (Main.ExportMode)
            {
                if (_recActive || _recT.Count > 0)
                {
                    _recActive = false;
                    _recT.Clear();
                    _recBpm.Clear();
                    _recWall.Clear();
                    _savedAttempt = true;
                }
                return;
            }

            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                FlushExitRecord();
                return;
            }
            int cid = ctrl.GetInstanceID();
            States st = ctrl.state;
            float mapTime = CurrentMapTime;

            bool newAttempt = false;
            if (cid != _recController)
            {
                if (_recController != -1 && _recActive && !_savedAttempt) FlushExitRecord();
                _recController = cid;
                newAttempt = true;
            }
            if ((st == States.Start || st == States.Countdown) && _recPrevState != st)
            {
                newAttempt = true;
            }
            if (newAttempt)
            {
                _recT.Clear();
                _recBpm.Clear();
                _recWall.Clear();
                _recWallStartMs = 0;
                _savedAttempt = false;
                _recActive = S.RecordEnabled;
                _lastSample = -100f;
                Live.BeginRecord();
                _recXacc = 0f;
                _recMapTotal = ComputeMapTotal();
                _recStartMapTime = 0f;
                CaptureChartInfo();
            }
            _recPrevState = st;

            if (mapTime > _lastMapTime) _lastMapTime = mapTime;

            if (_recActive && ctrl.mistakesManager != null)
            {
                float xa = ctrl.mistakesManager.percentXAcc;
                if (!float.IsNaN(xa) && !float.IsInfinity(xa) && xa > 0f) _recXacc = xa;
            }

            bool inRun = st == States.PlayerControl || st == States.Checkpoint;
            if (_recActive && inRun)
            {
                int bpm = LiveHasSignal ? _liveBpm : 0;
                if (Time.unscaledTime - _lastSample >= 0.25f)
                {
                    _lastSample = Time.unscaledTime;
                    if (_recT.Count == 0)
                    {
                        _recStartMapTime = mapTime;
                        _recWallStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    }
                    _recT.Add(mapTime);
                    _recBpm.Add(S.RecordBpm && bpm > 0 ? bpm : 0);
                    if (S.RecordWall)
                    {
                        long nowWall = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        long offWall = nowWall - _recWallStartMs;
                        if (offWall < 0) offWall = 0;
                        if (offWall > int.MaxValue) offWall = int.MaxValue;
                        _recWall.Add((int)offWall);
                    }
                }
            }

            if (_recActive && !_savedAttempt)
            {
                if (st == States.Won)
                {
                    _recActive = false;
                    _savedAttempt = true;
                    if (S.AutoSaveOnClear)
                    {
                        SaveRecord("clear", 1f);
                    }
                }
                else if (st == States.Fail || st == States.Fail2)
                {
                    _recActive = false;
                    _savedAttempt = true;
                    float progress = _recMapTotal > 0f ? Mathf.Clamp01(_lastMapTime / _recMapTotal) : ctrl.percentComplete;
                    if (S.AutoSaveOnDeath)
                    {
                        SaveRecord("death", progress);
                    }
                }
            }

            if (st == States.Start || st == States.Countdown)
            {
                _lastMapTime = 0f;
            }
        }

        /// <summary>离开关卡时的兜底保存。</summary>
        private static void FlushExitRecord()
        {
            if (!Main.ReplayMasterOn)
            {
                _recActive = false;
                _savedAttempt = true;
                _recT.Clear();
                _recBpm.Clear();
                _recWall.Clear();
                _recWallStartMs = 0;
                Live.BeginRecord();
                return;
            }
            if (!_recActive || _savedAttempt || _recT.Count < 1) return;
            _recActive = false;
            _savedAttempt = true;
            float progress = _recMapTotal > 0f ? Mathf.Clamp01(_lastMapTime / _recMapTotal) : 0f;
            SaveRecord("exit", progress);
        }

        /// <summary>这次尝试开始时抓一遍谱面元信息，保存时直接用缓存（离开关卡后 scnGame 已经不是这张谱了）。</summary>
        private static void CaptureChartInfo()
        {
            _recSongName = "";
            _recSongArtist = "";
            _recSongAuthor = "";
            _recSongChartBpm = 0;
            _recSongTiles = 0;
            try
            {
                scnGame game = scnGame.instance;
                if (game != null && game.levelData != null)
                {
                    _recSongName = Main.StripTagsInternal(game.levelData.song);
                    _recSongArtist = Main.StripTagsInternal(game.levelData.artist);
                    _recSongAuthor = Main.StripTagsInternal(game.levelData.author);
                    _recSongChartBpm = game.levelData.bpm;
                }
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm != null && lm.listFloors != null) _recSongTiles = lm.listFloors.Count;
            }
            catch
            {
            }
        }

        private static float ComputeMapTotal()
        {
            try
            {
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm != null && lm.listFloors != null && lm.listFloors.Count > 0)
                {
                    return (float)lm.listFloors[lm.listFloors.Count - 1].entryTime;
                }
            }
            catch
            {
            }
            return 0f;
        }

        /// <summary>这次尝试当前打到的进度（0~1）。</summary>
        private static float CurrentProgress()
        {
            if (_recMapTotal > 0f) return Mathf.Clamp01(_lastMapTime / _recMapTotal);
            try
            {
                scrController c = scrController.instance;
                return c != null ? Mathf.Clamp01(c.percentComplete) : 0f;
            }
            catch
            {
                return 0f;
            }
        }

        // ---------- display value ----------

        internal static int ReplayPreferredBpm()
        {
            if (S.ReplayEnabled && _replayLoaded)
            {
                return ReplayBpmAt(CurrentMapTime);
            }
            return LiveHasSignal ? _liveBpm : 0;
        }

        private static int DisplayBpm()
        {
            if (!Main.ReplayFeatureOn)
            {
                return LiveHasSignal ? _liveBpm : 0;
            }
            return ReplayPreferredBpm();
        }

        // ---------- save / load ----------

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "chart";
            StringBuilder sb = new StringBuilder(s.Length);
            char[] bad = Path.GetInvalidFileNameChars();
            for (int i = 0; i < s.Length && sb.Length < 40; i++)
            {
                char c = s[i];
                bool ok = true;
                for (int j = 0; j < bad.Length; j++) { if (c == bad[j]) { ok = false; break; } }
                sb.Append(ok ? c : '_');
            }
            string r = sb.ToString().Trim();
            return string.IsNullOrEmpty(r) ? "chart" : r;
        }

        private static string RecordFileName(int startPct, int endPct)
        {
            string title;
            if (!string.IsNullOrEmpty(_recSongArtist) && !string.IsNullOrEmpty(_recSongName))
            {
                title = _recSongArtist + "-" + _recSongName;
            }
            else if (!string.IsNullOrEmpty(_recSongName))
            {
                title = _recSongName;
            }
            else if (!string.IsNullOrEmpty(_recSongArtist))
            {
                title = _recSongArtist;
            }
            else
            {
                title = "chart";
            }
            string acc = "";
            if (_recXacc > 0f)
            {
                acc = " " + (_recXacc * 100f).ToString("0.00", CultureInfo.InvariantCulture) + "%";
            }
            return Sanitize(title)
                + " [" + startPct + "%~" + endPct + "%]" + acc
                + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)
                + ReplayExt;
        }

        /// <summary>目标已存在时给文件名追加 " (2)"、" (3)" …（不覆盖已有回放）。</summary>
        private static string UniqueRecordPath(string dir, string fileName)
        {
            string path = Path.Combine(dir, fileName);
            if (!File.Exists(path))
            {
                return path;
            }
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int i = 2; i < 1000; i++)
            {
                string candidate = Path.Combine(dir, baseName + " (" + i + ")" + ext);
                if (!File.Exists(candidate))
                {
                    return candidate;
                }
            }
            return Path.Combine(dir, baseName + " (" + Guid.NewGuid().ToString("N").Substring(0, 6) + ")" + ext);
        }

        private static void SaveRecord(string result, float progress)
        {
            if (!Main.ReplayMasterOn)
            {
                _lastResultText = Main.Tr("Replay feature is off; nothing was saved.", "回放功能已关闭，未保存回放文件。");
                _lastResultTime = Time.realtimeSinceStartup;
                return;
            }
            if (_recT.Count < 1)
            {
                _lastResultText = Main.Tr("No heart rate recorded", "没有可保存的心率数据");
                _lastResultTime = Time.realtimeSinceStartup;
                return;
            }
            try
            {
                if (!Directory.Exists(RecordsDir)) Directory.CreateDirectory(RecordsDir);
                string song = _recSongName;
                string artist = _recSongArtist;
                string author = _recSongAuthor;
                double chartBpm = _recSongChartBpm;
                int tiles = _recSongTiles;

                float startProgress = _recMapTotal > 0f ? Mathf.Clamp01(_recStartMapTime / _recMapTotal) : 0f;
                int startPct = Mathf.Clamp(Mathf.RoundToInt(startProgress * 100f), 0, 100);
                int endPct = Mathf.Clamp(Mathf.RoundToInt(progress * 100f), 0, 100);
                if (startPct > endPct) startPct = endPct;

                JObject root = new JObject();
                root["v"] = 1;
                root["song"] = song;
                root["artist"] = artist;
                root["author"] = author;
                root["bpm"] = chartBpm;
                root["tiles"] = tiles;
                root["mapTotal"] = _recMapTotal;
                root["result"] = result;
                root["progress"] = progress;
                root["progressStart"] = startProgress;
                root["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                bool hasWall = _recWall.Count == _recT.Count && _recWallStartMs > 0;
                if (hasWall) root["wallStart"] = _recWallStartMs;
                JArray arr = new JArray();
                for (int i = 0; i < _recT.Count; i++)
                {
                    JArray pair = new JArray();
                    pair.Add(Math.Round(_recT[i], 2));
                    pair.Add(_recBpm[i]);
                    if (hasWall) pair.Add(_recWall[i]);
                    arr.Add(pair);
                }
                root["samples"] = arr;
                try { Live.AppendReplayJson(root); }
                catch (Exception e) { if (_entry != null) Main.LogException("Hr.AppendDanmaku", e); }

                string fileName = RecordFileName(startPct, endPct);
                string path = UniqueRecordPath(RecordsDir, fileName);
                SafeIo.WriteAllText(path, root.ToString());
                _lastResultText = Main.Tr("Saved: ", "已保存：") + Path.GetFileName(path)
                    + "  (" + _recT.Count + " " + Main.Tr("samples", "个采样") + ")";
                _lastResultTime = Time.realtimeSinceStartup;
            }
            catch (Exception e)
            {
                _lastResultText = Main.Tr("Save failed: ", "保存失败：") + e.Message;
                _lastResultTime = Time.realtimeSinceStartup;
            }
        }

        // ---------- heart texture ----------

        private static Texture2D GetHeart(int size)
        {
            if (size < 4) size = 4;
            Texture2D tex;
            if (_hearts.TryGetValue(size, out tex) && tex != null)
            {
                TouchHeart(size);
                return tex;
            }
            if (_hearts.Remove(size))
            {
                _heartOrder.Remove(size);
            }
            tex = BuildHeart(size);
            _hearts[size] = tex;
            TouchHeart(size);
            while (_heartOrder.Count > HeartCacheLimit)
            {
                int old = _heartOrder[0];
                _heartOrder.RemoveAt(0);
                Texture2D dead;
                if (_hearts.TryGetValue(old, out dead))
                {
                    _hearts.Remove(old);
                    if (dead != null)
                    {
                        UnityEngine.Object.Destroy(dead);
                    }
                }
            }
            return tex;
        }

        /// <summary>把一个尺寸标成「刚用过」（挪到 LRU 末尾）。</summary>
        private static void TouchHeart(int size)
        {
            _heartOrder.Remove(size);
            _heartOrder.Add(size);
        }

        private static Texture2D BuildHeart(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            Color[] px = new Color[size * size];
            const int ss = 3;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float cov = 0f;
                    for (int sy = 0; sy < ss; sy++)
                    {
                        for (int sx = 0; sx < ss; sx++)
                        {
                            float u = (x + (sx + 0.5f) / ss) / size * 2f - 1f;
                            float v = (y + (sy + 0.5f) / ss) / size * 2f - 1f;
                            double hx = u * 1.35;
                            double hy = v * 1.35 + 0.15;
                            double a = hx * hx + hy * hy - 1.0;
                            double f = a * a * a - hx * hx * hy * hy * hy;
                            if (f < 0.0) cov += 1f;
                        }
                    }
                    cov /= ss * ss;
                    px[y * size + x] = new Color(1f, 1f, 1f, cov);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        // ---------- draw ----------

        private static float _boxW;
        private static float _boxH;
        private static int _layoutFont = -1;
        private static bool _layoutHearts;
        private static int _layoutBpm = -1;

        private static void Layout(GUIStyle style, string numText)
        {
            int fs = Mathf.RoundToInt(S.FontSize);
            if (_layoutFont == fs && _layoutHearts == S.ShowHearts && _layoutBpm == numText.Length) return;
            _layoutFont = fs;
            _layoutHearts = S.ShowHearts;
            _layoutBpm = numText.Length;
            float pad = Mathf.Round(S.FontSize * 0.5f);
            float gap = Mathf.Round(S.FontSize * 0.4f);
            float numW = Hud.Measure(numText.Length >= 3 ? numText : "888", style).x;
            float heart = Mathf.Round(Hud.LineHeight(style) * 1.05f);
            float w = pad * 2f + numW;
            if (S.ShowHearts) w += heart + gap;
            _boxW = Mathf.Ceil(w);
            _boxH = Mathf.Ceil(Mathf.Max(heart, Hud.LineHeight(style)) + pad * 2f);
        }

        internal static void Draw(bool visible)
        {
            GUIStyle style = Main.HudStyle;
            bool exportDraws = !Main.ExportMode || (Main.ExportReplayBoxes && _replayLoaded);
            bool want = visible && S.Enabled && (!S.OnlyInGame || InLevel) && style != null && exportDraws;
            if (style == null)
            {
                Vector2 none;
                Main.SlideBegin(7, false, new Rect(S.X, S.Y, 1f, 1f), out none);
                return;
            }

            int bpm = DisplayBpm();
            bool signal = bpm > 0;
            string numText = signal ? bpm.ToString(CultureInfo.InvariantCulture) : "--";
            Layout(style, numText);

            float w = _boxW;
            float h = _boxH;
            Rect rect = new Rect(S.X, S.Y, w, h);
            Vector2 slide;
            if (!Main.SlideBegin(7, want, rect, out slide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(rect);
            }
            if (!Hud.CanPaint)
            {
                return;
            }

            rect.position += slide;
            float pad = Mathf.Round(S.FontSize * 0.5f);
            float gap = Mathf.Round(S.FontSize * 0.4f);
            float heart = Mathf.Round(Hud.LineHeight(style) * 1.05f);
            float lineH = Hud.LineHeight(style);
            float cy = rect.y + h * 0.5f;

            Hud.Texture(rect, _box.Get(Hud.Px(w), Hud.Px(h), Hud.Corner(w, h, Main.Conf.GlobalBox.Round), Main.Conf.GlobalBox.Border, Main.Conf.GlobalBox.Fill), Main.Conf.GlobalBox.BgColor);

            float beatScale = BeatScale(_beatPhase, _bpmAnim);

            float x = rect.x + pad;
            if (S.ShowHearts)
            {
                DrawHeart(new Rect(x, cy - heart * 0.5f, heart, heart), heart, beatScale);
                x += heart + gap;
            }

            float numW = Hud.Measure(numText, style).x;
            Hud.Label(new Rect(x, rect.y + (h - lineH) * 0.5f, numW, lineH), numText, style, S.ValueColor);
        }

        /// <summary>心跳缩放曲线。</summary>
        private static float BeatScale(float phase, float bpm)
        {
            float p = phase - Mathf.Floor(phase);
            float s = 0.13f;
            float pulse = Mathf.Exp(-(p * p) / (2f * s * s));
            float amp = Mathf.Lerp(0.16f, 0.05f, Mathf.InverseLerp(80f, 260f, bpm)) * S.BeatPulse;
            return 1f + amp * pulse;
        }

        private static void DrawHeart(Rect slot, float baseSize, float scale)
        {
            Texture2D tex = GetHeart(Hud.Px(baseSize));
            float drawSize = baseSize * scale;
            Rect r = new Rect(slot.x + (slot.width - drawSize) * 0.5f, slot.y + (slot.height - drawSize) * 0.5f, drawSize, drawSize);
            Hud.Texture(r, tex, S.HeartColor, ScaleMode.StretchToFill, true);
        }

        private static void HandleDrag(Rect rect)
        {
            if (Main.Conf.Locked) return;
            Event e = Event.current;
            if (e == null) return;
            Vector2 mouse = Hud.Mouse;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(mouse))
            {
                _dragId = 7;
                _dragOffset = mouse - new Vector2(S.X, S.Y);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _dragId == 7)
            {
                S.X = mouse.x - _dragOffset.x;
                S.Y = mouse.y - _dragOffset.y;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _dragId == 7)
            {
                _dragId = 0;
                Main.RequestSave();
                e.Use();
            }
        }

        // ---------- settings ----------

        internal static void DrawSettings()
        {
            S.Enabled = GUILayout.Toggle(S.Enabled, " " + Main.Tr("Enable heart rate box", "启用心率框"), Main.UiToggle);
            if (!S.Enabled)
            {
                return;
            }
            S.BridgeAutoStart = GUILayout.Toggle(S.BridgeAutoStart, " " + Main.Tr("Auto start bridge (HrBridge.exe)", "自动启动蓝牙桥（HrBridge.exe）"), Main.UiToggle);

            GUILayout.Label(Main.Tr("Connection", "连接"), Main.UiLabel);
            _foldBridge = true;
            if (_foldBridge)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                string stat = _liveAlive
                    ? (Main.Tr("status: ", "状态：") + StatusLine() + (_liveDevice.Length > 0 ? "  " + _liveDevice : "") + "  bpm=" + _liveBpm)
                    : Main.Tr("bridge not running", "蓝牙桥未运行");
                if (!string.IsNullOrEmpty(HrBridgeHost.ScanMessage)) stat += "   [" + HrBridgeHost.ScanMessage + "]";
                if (!string.IsNullOrEmpty(HrBridgeHost.BridgeNote)) stat += "   [" + HrBridgeHost.BridgeNote + "]";
                GUILayout.Label(stat, Main.UiLabel);
                if (!string.IsNullOrEmpty(HrBridgeHost.ScanAdapter)) GUILayout.Label(HrBridgeHost.ScanAdapter, Main.UiLabel);

                Main.BeginUiRow();
                if (Main.UiRowButton(Main.Tr("Scan devices", "扫描设备"), 110f))
                {
                    HrBridgeHost.StartScan();
                }
                if (IsConnected)
                {
                    if (Main.UiRowButton(Main.Tr("Disconnect", "断开"), 90f))
                    {
                        DisconnectNow();
                    }
                }
                else
                {
                    if (Main.UiRowButton(Main.Tr("Connect", "连接"), 90f))
                    {
                        ConnectNow();
                    }
                }
                Main.EndUiRow();

                string picked = string.IsNullOrEmpty(S.DeviceMac)
                    ? Main.Tr("No device picked yet — scan and click one below.", "还没选设备——先点「扫描设备」，再在下面点一台。")
                    : Main.Tr("Picked: ", "已选设备：") + (string.IsNullOrEmpty(S.DeviceName) ? Main.Tr("(no name)", "(无名)") : S.DeviceName) + "  " + S.DeviceMac;
                GUILayout.Label(picked, Main.UiLabel);
                Main.BeginUiRow();
                if (Main.UiRowButton(Main.Tr("Clear picked device", "清除已选设备"), 140f))
                {
                    S.DeviceMac = "";
                    S.DeviceName = "";
                    Main.RequestSave();
                    DisconnectNow();
                }
                if (_liveAlive && !string.IsNullOrEmpty(_liveDeviceMac))
                {
                    string pinLabel = Main.Tr("Pick current device", "就用当前设备");
                    if (Main.UiRowButton(pinLabel, 130f))
                    {
                        S.DeviceMac = _liveDeviceMac;
                        S.DeviceName = _liveDevice ?? "";
                        Main.RequestSave();
                        ConnectNow();
                    }
                }
                Main.EndUiRow();

                S.AutoConnect = GUILayout.Toggle(S.AutoConnect, " " + Main.Tr("Auto connect to the picked device", "自动连接已选设备"), Main.UiToggle);
                if (!S.AutoConnect)
                {
                    GUILayout.Label(Main.Tr("Auto connect is off — click Connect each time.", "自动连接已关：每次要自己点「连接」。"), Main.UiLabel);
                }
                S.ScanAll = GUILayout.Toggle(S.ScanAll, " " + Main.Tr("Show all advertising devices (incl. unnamed)", "显示所有广播设备（含无名）"), Main.UiToggle);

                for (int i = 0; i < HrBridgeHost.ScanDevices.Count; i++)
                {
                    HrDevice d = HrBridgeHost.ScanDevices[i];
                    string name = string.IsNullOrEmpty(d.Name) ? Main.Tr("(no name)", "(无名)") : d.Name;
                    string marks = (d.HasHr ? " [HR]" : "")
                        + (d.Paired ? " [" + Main.Tr("paired", "已配对") + "]" : (d.Known ? " [" + Main.Tr("known", "已知") + "]" : ""))
                        + (d.HasData ? " [data]" : "");
                    string text = name + marks + (string.IsNullOrEmpty(d.Mac) ? "" : "   " + d.Mac);
                    bool sel = S.DeviceMac == d.Mac;
                    Color old = GUI.backgroundColor;
                    if (sel) GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
                    if (Main.UiRowButton(text, 200f))
                    {
                        S.DeviceMac = d.Mac;
                        S.DeviceName = d.Name ?? "";
                        Main.RequestSave();
                        ConnectNow();
                    }
                    GUI.backgroundColor = old;
                }

                _foldManualMac = Main.Foldout(Main.Tr("Type a MAC by hand", "手动输入 MAC"), _foldManualMac);
                if (_foldManualMac)
                {
                    Main.BeginUiRow();
                    Main.UiRowLabel(Main.Tr("Device MAC", "设备 MAC"), 90f);
                    S.DeviceMac = HrBridgeHost.FilterMacInput(Main.UiRowField(S.DeviceMac ?? "", 180f));
                    ulong enteredMac;
                    bool macComplete = HrBridgeHost.TryParseMacAddress(S.DeviceMac, out enteredMac);
                    bool oldEnabled = GUI.enabled;
                    GUI.enabled = oldEnabled && macComplete;
                    bool applyMac = Main.UiRowButton(Main.Tr("Apply & connect", "应用并连接"), 120f);
                    GUI.enabled = oldEnabled;
                    if (applyMac && macComplete)
                    {
                        S.DeviceName = "";
                        Main.RequestSave();
                        ConnectNow();
                    }
                    Main.EndUiRow();
                    GUILayout.Label(Main.Tr("Format: AA:BB:CC:DD:EE:FF (hex only; colons are added automatically)",
                        "格式：AA:BB:CC:DD:EE:FF（只接受十六进制，自动补冒号）"), Main.UiLabel);
                }
                GUILayout.EndVertical();
            }

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("Display", "显示"), Main.UiLabel);
            _foldBox = true;
            if (_foldBox)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(Main.Tr("Font size", "字号") + ": " + Mathf.RoundToInt(S.FontSize), Main.UiLabel);
                S.FontSize = GUILayout.HorizontalSlider(S.FontSize, 10f, 40f);
                GUILayout.Label(Main.Tr("Heartbeat strength", "心跳跳动幅度") + ": " + Mathf.RoundToInt(S.BeatPulse * 100f) + "%", Main.UiLabel);
                S.BeatPulse = GUILayout.HorizontalSlider(S.BeatPulse, 0f, 1f);
                S.ShowHearts = GUILayout.Toggle(S.ShowHearts, " " + Main.Tr("Show hearts", "显示心形"), Main.UiToggle);
                S.OnlyInGame = GUILayout.Toggle(S.OnlyInGame, " " + Main.Tr("Only show inside a level (hide in menus)", "只在游戏内显示（菜单里不显示）"), Main.UiToggle);
                Main.ColorSettingLine(Main.Tr("Heart color", "心形颜色"), ref S.HeartColor);
                Main.ColorSettingLine(Main.Tr("Number color", "数字颜色"), ref S.ValueColor);
                Main.BeginUiRow();
                if (Main.UiRowButton(Main.Tr("Reset position", "重置位置"), 130f))
                {
                    S.X = 24f;
                    S.Y = 760f;
                }
                Main.UiRowLabel(Main.Tr("Drag the box in game to move it.", "在游戏中拖动框来移动。"), 120f);
                Main.EndUiRow();
                GUILayout.EndVertical();
            }

        }

        internal static void DrawSaveSettings()
        {
            GUILayout.Label(Main.Tr("Saving", "保存"), Main.UiLabel);
            Main.BeginUiRow();
            S.SaveHotkeyCtrl = Main.UiRowToggle(S.SaveHotkeyCtrl, " Ctrl +");
            S.SaveHotkeyName = Main.UiRowField(S.SaveHotkeyName ?? "", 100f);
            Main.UiRowLabel(Main.Tr("save hotkey", "保存快捷键"), 60f);
            Main.EndUiRow();
            S.AutoSaveOnClear = GUILayout.Toggle(S.AutoSaveOnClear, " " + Main.Tr("Auto save on clear", "通关自动保存"), Main.UiToggle);
            S.AutoSaveOnDeath = GUILayout.Toggle(S.AutoSaveOnDeath, " " + Main.Tr("Auto save on death (wherever you die)", "死亡自动保存（死在哪都存）"), Main.UiToggle);
            GUILayout.Label(Main.Tr("Death always saves, no matter how far you got. Clearing and leaving a level mid-attempt are saved too.", "死亡一律保存，不看打到多少进度；通关和中途退出关卡也各存一份。"), Main.UiLabel);
            GUILayout.Label(Main.Tr("Recorded samples: ", "当前记录采样：") + _recT.Count, Main.UiLabel);
            if (!string.IsNullOrEmpty(_lastResultText) && Time.realtimeSinceStartup - _lastResultTime < 6f)
            {
                GUILayout.Label(_lastResultText, Main.UiLabel);
            }
            GUILayout.Label(Main.Tr("Records folder: ", "记录文件夹：") + RecordsDir, Main.UiLabel);
            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Save now", "立即保存"), 110f))
            {
                SaveRecord("manual", CurrentProgress());
            }
            if (Main.UiRowButton(Main.Tr("Open records folder", "打开记录文件夹"), 160f))
            {
                OpenRecordsFolder();
            }
            if (Main.UiRowButton(Main.Tr("Copy folder path", "复制文件夹路径"), 150f))
            {
                GUIUtility.systemCopyBuffer = RecordsDir;
                _lastResultText = Main.Tr("Path copied: ", "已复制路径：") + RecordsDir;
                _lastResultTime = Time.realtimeSinceStartup;
            }
            Main.EndUiRow();
        }

        /// <summary>设置页「回放心率与时间」里的「记录」部分——录制总开关 + 可以选择只记录某一样数据。</summary>
        internal static void DrawRecordSettings()
        {
            GUILayout.Label(Main.Tr("Recording", "记录"), Main.UiLabel);
            S.RecordEnabled = GUILayout.Toggle(S.RecordEnabled, " " + Main.Tr("Record while playing", "打谱时记录（总开关）"), Main.UiToggle);
            S.RecordBpm = GUILayout.Toggle(S.RecordBpm, " " + Main.Tr("Record heart rate", "记录心率"), Main.UiToggle);
            S.RecordWall = GUILayout.Toggle(S.RecordWall, " " + Main.Tr("Record time", "记录时间"), Main.UiToggle);
            if (!S.RecordBpm && !S.RecordWall)
            {
                GUILayout.Label(Main.Tr("Both are off - a recording would only keep the chart name.", "两样都没开——这样存下来的文件里除了谱面名字什么都没有。"), Main.UiLabel);
            }
        }

        /// <summary>设置页「回放心率与时间」里的「回放」部分——挑文件 / 卸载 / 状态。</summary>
        internal static void DrawReplayFileSettings()
        {
            GUILayout.Label(Main.Tr("Replay", "回放"), Main.UiLabel);
            bool loaded = _replayLoaded && S.ReplayEnabled;
            Main.BeginUiRow();
            bool waiting = ReplayPickerBusy;
            string btnLabel = waiting
                ? Main.Tr("Waiting for the dialog...", "等待选择…")
                : (loaded ? Main.Tr("Unload", "卸载") : Main.Tr("Choose replay file...", "选择回放文件…"));
            if (Main.UiRowButton(btnLabel, 170f))
            {
                if (waiting) { /* 已经在选了，忽略 */ }
                else if (loaded) UnloadReplay();
                else BeginPickReplayFile();
            }
            Main.UiRowLabel(loaded
                ? Main.Tr("replay loaded", "回放已加载")
                : Main.Tr("no replay loaded", "未加载回放"), 90f);
            Main.EndUiRow();
            if (loaded)
            {
                string songLabel = _replaySong.Length > 0 ? _replaySong : Main.Tr("(unknown chart)", "(未知谱面)");
                GUILayout.Label(Main.Tr("Chart: ", "对应谱面：") + songLabel, Main.UiLabel);
                GUILayout.Label(Main.Tr("Play that chart and the recorded heart rate is replayed.", "打这首谱子就会回放当时记录的实时心率。"), Main.UiLabel);
            }
            if (!string.IsNullOrEmpty(_replayInfo))
            {
                GUILayout.Label(_replayInfo, Main.UiLabel);
            }
            GUILayout.Label(Main.Tr("Replay files are plain, unencrypted JSON.", "回放文件是明文 JSON，没有加密。"), Main.UiLabel);
        }

        /// <summary>用资源管理器打开记录文件夹。</summary>
        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);
        private const int ASFW_ANY = -1;

        private static void OpenRecordsFolder()
        {
            string dir = RecordsDir;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch (Exception e)
            {
                if (_entry != null) Main.LogException("Hr.OpenRecordsFolder.MkDir", e);
            }

            if (_entry != null && Main.DetailedLogEnabled)
            {
                try
                {
                    string sr = Environment.GetEnvironmentVariable("SystemRoot");
                    string wd = Environment.GetEnvironmentVariable("windir");
                    string cl = Environment.GetEnvironmentVariable("__COMPAT_LAYER");
                    string pv = Environment.GetEnvironmentVariable("PATH");
                    _entry.Logger.Log("Hr.OpenRecordsFolder dir=" + dir
                        + " SystemRoot=" + (sr == null ? "<null>" : sr)
                        + " windir=" + (wd == null ? "<null>" : wd)
                        + " COMPAT_LAYER=" + (cl == null ? "<null>" : cl)
                        + " PATH=" + (pv == null ? "<null>" : pv.Length.ToString()));
                }
                catch { }
            }

            string explorer = "explorer.exe";
            try
            {
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrEmpty(windir))
                {
                    string full = Path.Combine(windir, "explorer.exe");
                    if (File.Exists(full)) explorer = full;
                }
            }
            catch { }

            bool started = false;
            try
            {
                try { AllowSetForegroundWindow(ASFW_ANY); } catch { }
                ProcessStartInfo psi = new ProcessStartInfo(explorer);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = ModPath;
                psi.Arguments = "\"" + dir + "\"";
                Process proc = Process.Start(psi);
                started = proc != null;
                if (_entry != null) _entry.Logger.Log("Hr.OpenRecordsFolder.explorer ok pid=" + (proc == null ? -1 : proc.Id));
            }
            catch (Exception e)
            {
                if (_entry != null) Main.LogException("Hr.OpenRecordsFolder.explorer", e);
            }

            if (!started)
            {
                try
                {
                    Application.OpenURL("file:///" + dir.Replace('\\', '/'));
                }
                catch (Exception e)
                {
                    if (_entry != null) Main.LogException("Hr.OpenRecordsFolder.OpenURL", e);
                }
            }

            GUIUtility.systemCopyBuffer = dir;
            _lastResultText = Main.Tr("Records folder: ", "记录文件夹：") + dir
                + Main.Tr("  (path copied; press Alt+Tab if no window showed up)", "（路径已复制到剪贴板；没看到窗口就按 Alt+Tab）");
            _lastResultTime = Time.realtimeSinceStartup;
        }

        // ---------- preset ----------

        internal static string ExportPreset()
        {
            string[] parts =
            {
                S.Enabled ? "1" : "0",
                S.X.ToString("R", CultureInfo.InvariantCulture),
                S.Y.ToString("R", CultureInfo.InvariantCulture),
                S.FontSize.ToString("R", CultureInfo.InvariantCulture),
                S.ShowHearts ? "1" : "0",
                S.HeartColor.r.ToString("R", CultureInfo.InvariantCulture),
                S.HeartColor.g.ToString("R", CultureInfo.InvariantCulture),
                S.HeartColor.b.ToString("R", CultureInfo.InvariantCulture),
                S.HeartColor.a.ToString("R", CultureInfo.InvariantCulture),
                S.ValueColor.r.ToString("R", CultureInfo.InvariantCulture),
                S.ValueColor.g.ToString("R", CultureInfo.InvariantCulture),
                S.ValueColor.b.ToString("R", CultureInfo.InvariantCulture),
                S.ValueColor.a.ToString("R", CultureInfo.InvariantCulture),
                S.RecordEnabled ? "1" : "0",
                S.AutoSaveOnClear ? "1" : "0",
                S.AutoSaveOnDeath ? "1" : "0",
                S.AutoSaveDeathPercent.ToString("R", CultureInfo.InvariantCulture),
                S.SaveHotkeyCtrl ? "1" : "0",
                (S.SaveHotkeyName ?? "F7").Replace("\t", " "),
                S.ReplayEnabled ? "1" : "0",
                "",
                S.OnlyInGame ? "1" : "0",
                S.BeatPulse.ToString("R", CultureInfo.InvariantCulture),
                S.RecordBpm ? "1" : "0",
                S.RecordWall ? "1" : "0",
                S.AutoConnect ? "1" : "0"
            };
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\t", parts)));
        }

        internal static void ImportPreset(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return;
            try
            {
                string[] p = Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Split('\t');
                if (p.Length < 4) return;
                S.BridgeName = "HrBridge.exe";
                S.Enabled = p[0] == "1";
                S.X = float.Parse(p[1], CultureInfo.InvariantCulture);
                S.Y = float.Parse(p[2], CultureInfo.InvariantCulture);
                S.FontSize = float.Parse(p[3], CultureInfo.InvariantCulture);
                if (p.Length > 4) S.ShowHearts = p[4] == "1";
                if (p.Length > 8) S.HeartColor = new Color(Mathf.Clamp01(float.Parse(p[5], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[6], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[7], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[8], CultureInfo.InvariantCulture)));
                if (p.Length > 12) S.ValueColor = new Color(Mathf.Clamp01(float.Parse(p[9], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[10], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[11], CultureInfo.InvariantCulture)), Mathf.Clamp01(float.Parse(p[12], CultureInfo.InvariantCulture)));
                if (p.Length > 13) S.RecordEnabled = p[13] == "1";
                if (p.Length > 14) S.AutoSaveOnClear = p[14] == "1";
                if (p.Length > 15) S.AutoSaveOnDeath = p[15] == "1";
                if (p.Length > 16) S.AutoSaveDeathPercent = float.Parse(p[16], CultureInfo.InvariantCulture);
                if (p.Length > 17) S.SaveHotkeyCtrl = p[17] == "1";
                if (p.Length > 18) S.SaveHotkeyName = p[18];
                if (p.Length > 19) S.ReplayEnabled = p[19] == "1";
                if (p.Length > 21) S.OnlyInGame = p[21] == "1";
                if (p.Length > 22) S.BeatPulse = Mathf.Clamp01(float.Parse(p[22], CultureInfo.InvariantCulture));
                if (p.Length > 23) S.RecordBpm = p[23] == "1";
                if (p.Length > 24) S.RecordWall = p[24] == "1";
                if (p.Length > 25) S.AutoConnect = p[25] == "1";
            }
            catch (Exception e)
            {
                if (_entry != null) Main.LogException("Hr.ImportPreset", e);
            }
        }
    }
}
