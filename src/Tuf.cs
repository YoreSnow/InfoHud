using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityModManagerNet;

namespace InfoHud
{
    public class TufSettings
    {
        public bool Enabled;
        public float X = 24f;
        public float Y = 640f;
        public float W = 380f;
        public float H = 150f;
        public float IconScale = 1f;
        public int CacheDays = 7;
        public bool ManualOnly;
        public bool HideWhenUnmatched = true;
        public int NoHoldTapMode;
        public bool NoHoldTapRequireHolds;
        public bool IgnoreScoreConditions;
        public bool ShowXacc;
        public string ManualId = "";
        public bool HotkeyCtrl = true;
        public string HotkeyKeyName = "Home";
        public bool DebugLog;
        public bool UseScoreLabel;
        public bool ShowVersionHint = true;
        public bool InLevelPicker = true;
    }

    public static partial class Tuf
    {

        private const string ApiBase = "https://api.tuforums.com";

        private const double Cutoff = 0.95;

        private const double DefaultTopMultiplier = 5.51289781;

        private const double DefaultPoleOffset = 0.0054017154;

        private class Entry
        {
            public string Fp;
            public long Id;
            public string Song;
            public string Artist;
            public string DiffName;
            public int DiffId;
            public double BaseScore;
            public double PpBaseScore;
            public double DiffBaseScore;
            public string XaccCurveMeta;
            public long CheckedAt;
            public int Tiles;
            public long SongId;
            public bool NoHoldTap;
            public bool CurveParsed;
            public double CurveTop;
            public double CurvePole;
            public string Path;
            public string Url;
            public string Suffix;
            public string Specials;
            public bool AltBound;
        }

        /// <summary>TUF 上「同一张谱的另一个版本」：有限制 / 无限制、开长按 / 关长按、有血条 / 无血条 … 这些版本的曲名只差一个尾后缀，方块数/BPM 常常一模一样（例如 8974 与 9663、2467 与 8225）。</summary>
        private class AltEntry
        {
            public long Id;
            public string Name;
            public string Suffix;
            public string Specials;
        }

        // ---------- 状态 ----------

        /// <summary>这次关卡找到的同一张谱的版本列表（含自动匹配到的那个），按 id 去重、最多 8 个。</summary>
        private static readonly List<AltEntry> _alts = new List<AltEntry>();

        /// <summary>版本列表按指纹持久化。</summary>
        private static readonly Dictionary<string, List<AltEntry>> _altCache = new Dictionary<string, List<AltEntry>>();

        /// <summary>是否检测到多个版本（= 需要提示用户去设置里选）。</summary>
        private static bool _ambiguous;

        private static readonly Main.BoxCache _boxCache = new Main.BoxCache();

        private static readonly Dictionary<string, Entry> _cache = new Dictionary<string, Entry>();

        private static bool _cacheLoaded;

        private static int _controllerId = -1;

        private static string _fingerprint = "";

        private static Entry _entry;

        private static bool _hasEntry;

        private static bool _searching;

        private static UnityWebRequest _req;

        private static string _status = "";

        private static float _lastRequestTime = -100f;

        private static readonly Queue<float> _requestTimes = new Queue<float>();

        private static readonly List<string> _queryQueue = new List<string>();

        private static int _queryIndex;

        private static readonly Dictionary<string, Texture2D> _icons = new Dictionary<string, Texture2D>();

        private static readonly HashSet<string> _iconsTried = new HashSet<string>();

        /// <summary>Last successfully loaded difficulty icon; used only while the box slides out.</summary>
        private static Texture2D _lastIcon;

        private static MethodInfo _loadImageMethod;

        private static UnityModManager.ModEntry _entryMod;

        private static bool _searchDone;

        private static readonly string[] _lines = new string[5];

        private static int _reqKind;

        private static string _currentQuery;

        private static int _queryPage;

        private static bool _lastHasMore;

        private static int _searchBudget;

        // ---------- 失败重试 1 次 + 框内可见提示 ----------

        /// <summary>待重发的 URL（空 = 没有待重发）。</summary>
        private static string _retryUrl = "";

        /// <summary>什么时候可以重发（realtime；-1 = 空闲）。</summary>
        private static float _retryAt = -1f;

        /// <summary>重发时用哪个 _reqKind。</summary>
        private static int _retryKind;

        /// <summary>这一次请求是否已经重试过（只重试一次，不然断网时每 1 秒一个请求）。</summary>
        private static bool _retriedOnce;

        /// <summary>true = 重试也失败了，框里显示「点这里重试」并且可以点。</summary>
        private static bool _retryClickable;

        /// <summary>上次 RefreshLines 时的 _retryClickable。</summary>
        private static bool _lastRetryHint;

        private static long _songReqId;

        private static long _pendingSongId;

        private static int _curTiles;

        private static int _curTilesNew;

        private static double _curBpm;

        private static int _curAuto;

        private static int _curMid;

        private static double _curLenMs;

        private static string _curAuthor = "";

        private static readonly List<string> _diag = new List<string>();

        private static string _hotkeyCachedName;

        private static KeyCode _hotkeyCachedCode;

        private static bool _hotkeyCacheValid;

        private static bool _forceRequested;

        private static float _holdBehaviorCheckTime = -100f;

        private static bool _holdBehaviorNormal = true;

        private static int _hasHoldsOwner = -1;

        private static bool _hasHolds;

        private static bool _scoreDiagLogged;

        private static int _lastHitCount;

        private static float _scoreLogTime;

        private static float _lastLoggedXacc = -1f;

        private static Dictionary<string, int> _marginIndex;

        private static int _fullTilesOwner = -1;

        private static int _fullTiles;

        private static string _speedSource = "none 1";

        // ---------- draw ----------

        private static bool _drawLogged;

        private static GUIStyle _msgStyle;

        // ---------- 谱面内的 TUF 版本切换按钮 ----------

        private static GUIStyle _altRowStyle;

        private static readonly Dictionary<long, Texture2D> _altRowMasks = new Dictionary<long, Texture2D>();

        private static readonly Color _altRowBg = new Color(1f, 1f, 1f, 0.12f);

        private static readonly Color _altRowBgHover = new Color(1f, 1f, 1f, 0.21f);

        private static readonly Color _altRowText = new Color(1f, 1f, 1f, 0.95f);

        private static long _linesEntryId = -1;

        private static double _lastShownScore = double.NaN;

        private static double _lastShownXacc = double.NaN;

        private static int _lastShownAllowed = -1;

        private static bool _lastShownShowXacc;

        private static readonly string[] _lineLabels = { "TUF ID", "Difficulty", "Base PP", "PP", "" };

        private static readonly string[] _linesDraw = new string[5];

        private static bool _linesDrawDirty = true;

        private static bool _lastScoreLabel;

        private static string _lastNotice;

        private static bool _msgOnly;

        private static string _msgRaw = "";

        private static string _msgDraw = "";

        private static Color _linesDrawLabelColor;

        private static Color _linesDrawValueColor;

        private static void Log(string msg)
        {
            if (!Main.DetailedLogEnabled)
            {
                return;
            }
            try
            {
                _entryMod.Logger.Log(msg);
            }
            catch
            {
            }
            _diag.Add(msg);
            if (_diag.Count > 20)
            {
                _diag.RemoveAt(0);
            }
        }

        public static void Init(UnityModManager.ModEntry modEntry)
        {
            _entryMod = modEntry;
            EnsureIconsDir();
            LoadCache();
            Log("icons: " + IconCount() + " png in " + IconsDir);
        }

        private static string CachePath
        {
            get { return Path.Combine(_entryMod.Path, "tuf_cache.json"); }
        }

        private static string IconsDir
        {
            get { return Path.Combine(_entryMod.Path, "tuf-icons"); }
        }

        /// <summary>Creates the icon folder when missing. No files are written into it.</summary>
        private static void EnsureIconsDir()
        {
            try
            {
                if (_entryMod == null) return;
                string dir = IconsDir;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            catch (Exception e)
            {
                if (_entryMod != null) Main.LogException("Tuf.EnsureIconsDir", e);
            }
        }

        /// <summary>Number of PNGs in the icon folder (rescanned at most once per second).</summary>
        private static int _iconCountCache = -1;
        private static float _iconCountAt = -10f;

        internal static int IconCount()
        {
            if (_iconCountCache >= 0 && Time.realtimeSinceStartup - _iconCountAt < 1f)
            {
                return _iconCountCache;
            }
            _iconCountAt = Time.realtimeSinceStartup;
            try
            {
                string dir = _entryMod != null ? IconsDir : "";
                _iconCountCache = dir.Length > 0 && Directory.Exists(dir)
                    ? Directory.GetFiles(dir, "*.png").Length
                    : 0;
            }
            catch
            {
                _iconCountCache = 0;
            }
            return _iconCountCache;
        }

        /// <summary>Drops the icon cache so newly added PNGs are picked up on the next draw.</summary>
        internal static void ReloadIcons()
        {
            try
            {
                foreach (Texture2D icon in _icons.Values)
                {
                    if (icon != null) UnityEngine.Object.Destroy(icon);
                }
                _icons.Clear();
                _iconsTried.Clear();
                _lastIcon = null;
                _iconCountCache = -1;
            }
            catch (Exception e)
            {
                if (_entryMod != null) Main.LogException("Tuf.ReloadIcons", e);
            }
        }

        /// <summary>Opens the icon folder in Explorer (UseShellExecute must stay false).</summary>
        internal static void OpenIconsFolder()
        {
            if (_entryMod == null) return;
            string dir = IconsDir;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch (Exception e)
            {
                Main.LogException("Tuf.OpenIconsFolder.MkDir", e);
                return;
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
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(explorer);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = _entryMod.Path;
                psi.Arguments = "\"" + dir + "\"";
                Process.Start(psi);
            }
            catch (Exception e)
            {
                Main.LogException("Tuf.OpenIconsFolder", e);
            }
        }

        /// <summary>缓存的完整路径。</summary>
        internal static string CacheFile
        {
            get { return CachePath; }
        }

        private static bool InLevel
        {
            get
            {
                return scrController.instance != null
                    && scrController.instance.gameworld
                    && ADOBase.customLevel != null
                    && !(ADOBase.isLevelEditor && scrController.instance.paused);
            }
        }

        private static void CheckHotkey()
        {
            string name = Main.Conf.Tuf.HotkeyKeyName;
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            if (!_hotkeyCacheValid || name != _hotkeyCachedName)
            {
                KeyCode parsed;
                _hotkeyCachedCode = Enum.TryParse(name, true, out parsed) ? parsed : KeyCode.None;
                _hotkeyCachedName = name;
                _hotkeyCacheValid = true;
            }
            KeyCode code = _hotkeyCachedCode;
            if (code == KeyCode.None)
            {
                return;
            }
            bool ctrlOk = !Main.Conf.Tuf.HotkeyCtrl
                || Input.GetKey(KeyCode.LeftControl)
                || Input.GetKey(KeyCode.RightControl);
            if (ctrlOk && Input.GetKeyDown(code))
            {
                if (InLevel)
                {
                    ForceSearch();
                }
                else
                {
                    _status = Main.Tr("Not in a chart", "当前不在谱面中");
                }
            }
        }

        public static void Tick()
        {
            if (!_cacheLoaded)
            {
                LoadCache();
            }
            ProcessRequest();
            ServiceRetry();
            if (_pendingSongId > 0 && _req == null)
            {
                long sid = _pendingSongId;
                _pendingSongId = 0;
                StartSongQuery(sid);
            }
            if (_entryMod == null)
            {
                return;
            }
            if (Main.Conf.Tuf.Enabled)
            {
                CheckHotkey();
            }
            if (!Main.Conf.Tuf.Enabled)
            {
                _forceRequested = false;
                ResetLevel();
                return;
            }
            if (!InLevel)
            {
                _forceRequested = false;
                ResetLevel();
                return;
            }
            if (_forceRequested)
            {
                _forceRequested = false;
                _controllerId = -1;
                _cache.Remove(_fingerprint);
                _status = "";
                ClearRetryState();
            }
            RefreshLines();
            int cid = scrController.instance.GetInstanceID();
            if (cid != _controllerId)
            {
                _controllerId = cid;
                _searchDone = false;
                double bpm;
                int tiles;
                long lenMs;
                int auto;
                int midspin;
                string song;
                string artist;
                string author;
                string audio;
                _fingerprint = BuildFingerprint(out bpm, out tiles, out lenMs, out auto, out midspin, out song, out artist, out author, out audio);
                _curAuthor = Norm(author);
                _entry = null;
                _hasEntry = false;
                _currentQuery = null;
                _queryPage = 0;
                _lastHasMore = false;
                _searchBudget = 0;
                _queryQueue.Clear();
                _queryIndex = 0;
                _status = "";
                Log(ScoreSpeedSummary());
                Log(NoHoldTapSummary());
                if (string.IsNullOrEmpty(_fingerprint))
                {
                    return;
                }
                Entry cached;
                if (_cache.TryGetValue(_fingerprint, out cached) && CacheValid(cached))
                {
                    string levelPath = CurrentLevelPath();
                    if (!string.IsNullOrEmpty(levelPath) && cached.Path != levelPath)
                    {
                        cached.Path = levelPath;
                        SaveCache();
                    }
                    _entry = cached;
                    _hasEntry = cached.Id > 0;
                    _status = cached.Id > 0 ? "" : Main.Tr("Not on TUF", "TUF 未收录");
                    RestoreAlts(_fingerprint);
                    return;
                }
                if (Main.Conf.Tuf.ManualOnly)
                {
                    _status = Main.Tr("Press Search to query", "点“立即查询”");
                    return;
                }
                if (song.Length >= 2)
                {
                    foreach (string variant in SongVariants(song))
                    {
                        if (variant.Length >= 2 && !_queryQueue.Contains(variant)) _queryQueue.Add(variant);
                    }
                }
                else
                {
                    foreach (string name in SplitNames(author))
                    {
                        if (name.Length >= 2 && !_queryQueue.Contains(name)) _queryQueue.Add(name);
                    }
                    if (_queryQueue.Count > 0)
                    {
                        _status = Main.Tr("Song too short, searching charter", "曲名太短，改用谱师搜索");
                    }
                }
                if (_queryQueue.Count == 0)
                {
                    if (song.Length == 0 && string.IsNullOrEmpty(author))
                    {
                        _status = Main.Tr("No song name, skipped", "谱面没填曲名，已跳过");
                    }
                    else
                    {
                        _status = Main.Tr("Bind manually", "无法搜索，请手动绑定");
                    }
                    _searchDone = true;
                    return;
                }
                _searchBudget = 6;
                StartNextQuery();
            }
            if (!_searchDone && !_searching && _req == null && _queryQueue.Count > 0)
            {
                StartNextQuery();
            }
        }

        public static void ForceSearch()
        {
            if (!InLevel) return;
            _forceRequested = true;
        }

        private static bool ThrottleOk()
        {
            float now = Time.realtimeSinceStartup;
            while (_requestTimes.Count > 0 && now - _requestTimes.Peek() > 600f)
            {
                _requestTimes.Dequeue();
            }
            if (_requestTimes.Count >= 20)
            {
                _status = Main.Tr("Rate limited, wait a bit", "请求过多，稍后再试");
                return false;
            }
            if (now - _lastRequestTime < 2f)
            {
                _status = Main.Tr("Waiting...", "等待中...");
                return false;
            }
            return true;
        }

        private static void StartNextQuery()
        {
            if (_searchDone)
            {
                return;
            }
            if (_searching || _req != null)
            {
                return;
            }
            if (_searchBudget <= 0)
            {
                _status = Main.Tr("Not found on TUF", "未找到对应的 TUF 谱面");
                _entry = new Entry { Fp = _fingerprint, Id = 0, Path = CurrentLevelPath(), CheckedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                _cache[_fingerprint] = _entry;
                _searchDone = true;
                SaveCache();
                return;
            }
            if (string.IsNullOrEmpty(_currentQuery) || _queryPage >= 2 || (_queryPage > 0 && !_lastHasMore))
            {
                if (_queryIndex >= _queryQueue.Count || _queryIndex >= 4)
                {
                    _status = Main.Tr("Not found on TUF", "未找到对应的 TUF 谱面");
                    _entry = new Entry { Fp = _fingerprint, Id = 0, Path = CurrentLevelPath(), CheckedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                    _cache[_fingerprint] = _entry;
                    _searchDone = true;
                    SaveCache();
                    return;
                }
                _currentQuery = _queryQueue[_queryIndex];
                _queryIndex++;
                _queryPage = 0;
                _lastHasMore = true;
            }
            if (!ThrottleOk())
            {
                return;
            }
            string q = _currentQuery;
            int offset = _queryPage * 50;
            _queryPage++;
            _searchBudget--;
            string url = ApiBase + "/v2/database/levels?query=" + Uri.EscapeDataString(q) + "&limit=50";
            if (offset > 0)
            {
                url += "&offset=" + offset;
            }
            _reqKind = 1;
            _req = UnityWebRequest.Get(url);
            _req.SetRequestHeader("Accept", "application/json");
            _req.SetRequestHeader("User-Agent", Main.UserAgent);
            _req.timeout = 15;
            _lastRequestTime = Time.realtimeSinceStartup;
            _requestTimes.Enqueue(_lastRequestTime);
            _searching = true;
            _status = Main.Tr("Searching TUF...", "正在查询 TUF...");
            Log("TUF search: " + url);
            _req.SendWebRequest();
        }

        /// <summary>框里那一行失败提示（没有数据时是整框唯一一行，有数据时占第 4 行）。</summary>
        private static string RetryHintText()
        {
            return Main.Tr("TUF fetch failed - click here to retry", "TUF 获取失败（点这里重试）");
        }

        /// <summary>请求失败 → 1 秒后自动重试一次；重试还失败才把「点这里重试」显示出来。</summary>
        private static void ScheduleRetry(int kind, string url, string why)
        {
            if (kind != 1 && kind != 3)
            {
                return;
            }
            if (string.IsNullOrEmpty(url))
            {
                return;
            }
            if (!_retriedOnce)
            {
                _retriedOnce = true;
                _retryUrl = url;
                _retryKind = kind;
                _retryAt = Time.realtimeSinceStartup + 1f;
                _status = Main.Tr("TUF request failed, retrying...", "TUF 请求失败，正在重试…");
                Log("TUF retry scheduled in 1s (" + why + "): " + url);
                return;
            }
            _retryUrl = "";
            _retryAt = -1f;
            _retryClickable = true;
            _status = RetryHintText();
            Log("TUF failed after retry (" + why + "): " + url);
        }

        /// <summary>到点了就把上次失败的请求重发一次。</summary>
        private static void ServiceRetry()
        {
            if (_retryUrl.Length == 0 || _retryAt < 0f) return;
            if (_req != null) return;
            if (Time.realtimeSinceStartup < _retryAt) return;
            string url = _retryUrl;
            int kind = _retryKind;
            _retryUrl = "";
            _retryAt = -1f;
            try
            {
                _reqKind = kind;
                _req = UnityWebRequest.Get(url);
                _req.SetRequestHeader("Accept", "application/json");
                    _req.SetRequestHeader("User-Agent", Main.UserAgent);
                _req.timeout = 15;
                _lastRequestTime = Time.realtimeSinceStartup;
                _requestTimes.Enqueue(_lastRequestTime);
                _searching = true;
                _status = Main.Tr("Retrying TUF...", "正在重试 TUF…");
                Log("TUF retry: " + url);
                _req.SendWebRequest();
            }
            catch (Exception ex)
            {
                _searching = false;
                _retryClickable = true;
                _status = RetryHintText();
                Log("TUF retry failed: " + ex.Message);
            }
        }

        /// <summary>请求成功 / 用户主动重查时清掉「失败」状态。</summary>
        private static void ClearRetryState()
        {
            _retryUrl = "";
            _retryAt = -1f;
            _retriedOnce = false;
            _retryClickable = false;
            _lastRetryHint = false;
        }

        /// <summary>按 TUF 的 songId 拉「同一首曲子的全部版本」——就是关卡主页上的「关联关卡」。</summary>
        private static void StartSongQuery(long songId)
        {
            if (songId <= 0)
            {
                return;
            }
            if (_req != null || Time.realtimeSinceStartup - _lastRequestTime < 2f)
            {
                _pendingSongId = songId;
                return;
            }
            _songReqId = songId;
            _pendingSongId = 0;
            _reqKind = 3;
            _req = UnityWebRequest.Get(ApiBase + "/v2/database/songs/" + songId);
            _req.SetRequestHeader("Accept", "application/json");
            _req.SetRequestHeader("User-Agent", Main.UserAgent);
            _req.timeout = 15;
            _lastRequestTime = Time.realtimeSinceStartup;
            _requestTimes.Enqueue(_lastRequestTime);
            Log("TUF song: " + _req.url);
            _req.SendWebRequest();
        }

        private static void ProcessRequest()
        {
            if (_req == null)
            {
                return;
            }
            if (!_req.isDone)
            {
                return;
            }
            UnityWebRequest req = _req;
            _req = null;
            _searching = false;
            int kind = _reqKind;
            _reqKind = 0;
            try
            {
                if (req.responseCode == 200 && !req.isNetworkError && !req.isHttpError)
                {
                    ClearRetryState();
                    if (kind == 2)
                    {
                        HandleBindResponse(req);
                        req.Dispose();
                        return;
                    }
                    if (kind == 3)
                    {
                        HandleSongResponse(req);
                        req.Dispose();
                        return;
                    }
                    JObject root = JObject.Parse(req.downloadHandler.text);
                    JArray results = root["results"] as JArray;
                    _lastHasMore = root["hasMore"] != null && root["hasMore"].Type == JTokenType.Boolean && (bool)root["hasMore"];
                    Log("TUF results: " + (results != null ? results.Count : 0) + " hasMore=" + _lastHasMore + " q=" + _currentQuery + " page=" + _queryPage);
                    if (results != null && Match(results))
                    {
                        SaveCache();
                    }
                    else
                    {
                        req.Dispose();
                        StartNextQuery();
                        return;
                    }
                }
                else
                {
                    string body = req.downloadHandler != null ? req.downloadHandler.text : "";
                    if (body != null && body.Length > 300) body = body.Substring(0, 300);
                    Log("TUF http " + req.responseCode + " url=" + req.url + " body=" + body);
                    _status = Main.Tr("TUF error ", "TUF 请求失败 ") + req.responseCode;
                    ScheduleRetry(kind, req.url, "http " + req.responseCode);
                }
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.ProcessRequest", ex);
                _status = Main.Tr("TUF parse error", "TUF 解析失败");
                ScheduleRetry(kind, req.url, "parse: " + ex.Message);
            }
            req.Dispose();
        }

        private static void StartBind(long id)
        {
            if (_req != null || id <= 0) return;
            if (!ThrottleOk()) return;
            _reqKind = 2;
            _req = UnityWebRequest.Get(ApiBase + "/v2/database/levels/" + id);
            _req.SetRequestHeader("Accept", "application/json");
            _req.SetRequestHeader("User-Agent", Main.UserAgent);
            _req.timeout = 15;
            _lastRequestTime = Time.realtimeSinceStartup;
            _requestTimes.Enqueue(_lastRequestTime);
            _status = Main.Tr("Binding...", "绑定中...");
            Log("TUF bind id=" + id);
            _req.SendWebRequest();
        }

        /// <summary>当前匹配到的 TUF 条目 id（0 = 没匹配到）。</summary>
        internal static long MatchedId
        {
            get
            {
                Entry e = _entry;
                return e != null ? e.Id : 0;
            }
        }

        /// <summary>匹配到的曲名 / 曲师。</summary>
        internal static bool TryGetMatchedSong(out string song, out string artist)
        {
            song = "";
            artist = "";
            Entry e = _entry;
            if (e == null || e.Id <= 0) return false;
            song = (e.Song ?? "").Trim();
            artist = (e.Artist ?? "").Trim();
            return song.Length > 0;
        }

        private static void ResetLevel()
        {
            if (_controllerId != -1)
            {
                _controllerId = -1;
                _fingerprint = "";
                _entry = null;
                _hasEntry = false;
                _currentQuery = null;
                _queryPage = 0;
                _lastHasMore = false;
                _searchBudget = 0;
                _queryQueue.Clear();
                _queryIndex = 0;
                _status = "";
                _alts.Clear();
                _ambiguous = false;
                _pendingSongId = 0;
                SetMessage("");
            }
        }

        // ---------- score ----------

        private static double ResolveBase(double xacc, double baseScore, double ppBaseScore, double diffBaseScore)
        {
            if (xacc >= 1.0 - 1e-7 && ppBaseScore > 0) return ppBaseScore;
            if (baseScore > 0) return baseScore;
            if (diffBaseScore > 0) return diffBaseScore;
            return 0;
        }

        // ---------- icon ----------

        private static Texture2D GetIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Texture2D tex;
            if (_icons.TryGetValue(name, out tex)) return tex;
            if (_iconsTried.Contains(name)) return null;
            _iconsTried.Add(name);
            try
            {
                string dir = IconsDir;
                if (string.IsNullOrEmpty(dir)) return null;
                string path = Path.Combine(dir, name + ".png");
                if (!File.Exists(path)) return null;
                byte[] data = File.ReadAllBytes(path);
                Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (_loadImageMethod == null)
                {
                    _loadImageMethod = typeof(ImageConversion).GetMethod("LoadImage", new Type[] { typeof(Texture2D), typeof(byte[]) });
                }
                if (_loadImageMethod == null)
                {
                    UnityEngine.Object.Destroy(t);
                    return null;
                }
                object result = _loadImageMethod.Invoke(null, new object[] { t, data });
                if (!(result is bool) || !(bool)result)
                {
                    UnityEngine.Object.Destroy(t);
                    return null;
                }
                t.hideFlags = HideFlags.HideAndDontSave;
                t.wrapMode = TextureWrapMode.Clamp;
                _icons[name] = t;
                return t;
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.GetIcon", ex);
                return null;
            }
        }

        // ---------- settings ----------

        public static void DrawSettings()
        {
            TufSettings s = Main.Conf.Tuf;
            s.Enabled = GUILayout.Toggle(s.Enabled, " " + Main.Tr("Enable TUF info box", "启用 TUF 信息框"), Main.UiToggle);
            if (!s.Enabled)
            {
                return;
            }
            s.ManualOnly = GUILayout.Toggle(s.ManualOnly, " " + Main.Tr("Only search when I click", "仅手动查询"), Main.UiToggle);
            s.HideWhenUnmatched = GUILayout.Toggle(s.HideWhenUnmatched, " " + Main.Tr("Hide box when no TUF match", "没匹配到就隐藏框"), Main.UiToggle);
            Main.BeginUiRow();
            s.HotkeyCtrl = Main.UiRowToggle(s.HotkeyCtrl, " Ctrl +");
            s.HotkeyKeyName = Main.UiRowField(s.HotkeyKeyName ?? "", 120f);
            Main.UiRowLabel(Main.Tr("re-query hotkey", "重查快捷键"), 80f);
            Main.EndUiRow();
            GUILayout.Label(Main.Tr("Box size", "框大小") + ": " + Mathf.RoundToInt(s.W) + " x " + Mathf.RoundToInt(s.H), Main.UiLabel);
            s.W = GUILayout.HorizontalSlider(s.W, 120f, 900f);
            s.H = GUILayout.HorizontalSlider(s.H, 50f, 400f);
            GUILayout.Label(Main.Tr("Icon size", "图标大小") + ": " + s.IconScale.ToString("0.00"), Main.UiLabel);
            s.IconScale = GUILayout.HorizontalSlider(s.IconScale, 0.2f, 3f);
            Main.BeginUiRow();
            Main.UiRowLabel(Main.Tr("Difficulty icons: ", "难度图标：") + IconCount() + Main.Tr(" png", " 张"), 90f);
            if (Main.UiRowButton(Main.Tr("Open folder", "打开图标文件夹"), 140f))
            {
                OpenIconsFolder();
            }
            if (Main.UiRowButton(Main.Tr("Reload", "重新加载"), 90f))
            {
                ReloadIcons();
            }
            Main.EndUiRow();
            GUILayout.Label(Main.Tr(
                "To show icons, download the relevant files from the TUF website and put them in the icons folder.",
                "显示图标需前往TUF网站下载相关文件并放入图标文件夹"), Main.UiLabel);
            GUILayout.Label(Main.Tr("Cache days", "缓存天数") + ": " + s.CacheDays, Main.UiLabel);
            s.CacheDays = Mathf.RoundToInt(GUILayout.HorizontalSlider(s.CacheDays, 1f, 60f));
            GUILayout.Label(Main.Tr("When holds are off, the score is multiplied by 0.95.", "长按关闭时，分数将自动乘以 0.95。"), Main.UiLabel);
            s.IgnoreScoreConditions = GUILayout.Toggle(s.IgnoreScoreConditions, " " + Main.Tr("Compute PP even if not Strict / NoFail death (show number instead of x)", "非严判 / 不死死亡时也计算 PP（显示数字而不是 ×）"), Main.UiToggle);
            s.ShowXacc = GUILayout.Toggle(s.ShowXacc, " " + Main.Tr("Show current XACC in PP line", "在 PP 行显示当前 XACC"), Main.UiToggle);
            s.ShowVersionHint = GUILayout.Toggle(s.ShowVersionHint, " " + Main.Tr("Show a Multi-version hint line when this chart has several TUF versions", "显示「多版本」提示行（这张谱在 TUF 上有多个版本时）"), Main.UiToggle);
            s.InLevelPicker = GUILayout.Toggle(s.InLevelPicker, " " + Main.Tr("Also list the versions inside the box so you can switch without leaving the level", "同时在信息框里列出各版本，可以直接在谱面里切换"), Main.UiToggle);
            s.UseScoreLabel = GUILayout.Toggle(s.UseScoreLabel, " " + Main.Tr("Call it Score instead of PP (Base PP -> Base Score)", "分数标签用 Score 而非 PP（Base PP → Base Score）"), Main.UiToggle);
            s.DebugLog = GUILayout.Toggle(s.DebugLog, " " + Main.Tr("Verbose TUF debug log (also needs Detailed logging)", "输出详细 TUF 调试日志（还需开启采样模式里的详细日志）"), Main.UiToggle);
            GUILayout.Space(2f);
            GUILayout.Label(Main.Tr("Manual bind (TUF id or link) for current chart", "手动绑定（TUF ID 或链接）到当前谱面"), Main.UiLabel);
            Main.BeginUiRow();
            s.ManualId = Main.UiRowField(s.ManualId ?? "", 200f);
            if (Main.UiRowButton(Main.Tr("Bind", "绑定"), 80f))
            {
                long id = ExtractId(s.ManualId);
                if (id > 0)
                {
                    StartBind(id);
                }
                else
                {
                    _status = Main.Tr("Invalid id/link", "ID/链接无效");
                }
            }
            Main.EndUiRow();
            if (_diag.Count > 0)
            {
                GUILayout.Label(Main.Tr("Recent log:", "最近日志："), Main.UiLabel);
                int start = Mathf.Max(0, _diag.Count - 8);
                for (int i = start; i < _diag.Count; i++)
                {
                    GUILayout.Label(_diag[i], Main.UiLabel);
                }
            }
            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Search now", "立即查询"), 110f))
            {
                ForceSearch();
            }
            if (Main.UiRowButton(Main.Tr("Clear cache", "清空缓存"), 110f))
            {
                ReloadIcons();
                _cache.Clear();
                SaveCache();
                ForceSearch();
            }
            Main.EndUiRow();
            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Label(_status, Main.UiLabel);
            }
            if (_alts.Count > 1)
            {
                GUILayout.Label(Main.Tr("This chart has " + _alts.Count + " related TUF versions (limited / unlimited, hold on / off, HP bar ...). Pick the one you are playing:", "这张谱在 TUF 上有 " + _alts.Count + " 个关联版本（有限制 / 无限制、开长按 / 关长按、有血条 …）。请选出你在玩的这个："), Main.UiLabel);
                int altEnd = Mathf.Min(_alts.Count, 8);
                for (int i = 0; i < altEnd; i++)
                {
                    AltEntry a = _alts[i];
                    bool isAuto = _entry != null && _entry.Id == a.Id;
                    bool chosen = isAuto && _entry.AltBound;
                    Main.BeginUiRow();
                    Main.UiRowLabel((isAuto ? "▶ " : "   ") + AltRowLabel(a), 120f);
                    if (chosen)
                    {
                        Main.UiRowLabel(Main.Tr("selected", "已选择"), 64f);
                    }
                    else if (Main.UiRowButton(Main.Tr("Select", "选这个"), 70f))
                    {
                        StartBind(a.Id);
                    }
                    Main.EndUiRow();
                }
            }
            if (_entry != null)
            {
                if (_entry.Id > 0)
                {
                    GUILayout.Label("TUF #" + _entry.Id + "  " + _entry.Song + " - " + _entry.Artist + "  [" + _entry.DiffName + "]", Main.UiLabel);
                }
                if (!string.IsNullOrEmpty(_entry.Suffix))
                {
                    GUILayout.Label(Main.Tr("Version: ", "版本：") + _entry.Suffix, Main.UiLabel);
                }
                if (!string.IsNullOrEmpty(_entry.Specials))
                {
                    GUILayout.Label(Main.Tr("Special: ", "特殊：") + _entry.Specials, Main.UiLabel);
                }
                if (!string.IsNullOrEmpty(_entry.Url))
                {
                    GUILayout.Label(Main.Tr("TUF link: ", "TUF 链接：") + _entry.Url, Main.UiLabel);
                }
                if (!string.IsNullOrEmpty(_entry.Path))
                {
                    GUILayout.Label(Main.Tr("Chart file: ", "谱面文件：") + _entry.Path, Main.UiLabel);
                }
                Main.BeginUiRow();
                if (!string.IsNullOrEmpty(_entry.Url))
                {
                    if (Main.UiRowButton(Main.Tr("Open TUF page", "打开 TUF 页面"), 130f))
                    {
                        Application.OpenURL(_entry.Url);
                    }
                    if (Main.UiRowButton(Main.Tr("Copy link", "复制链接"), 90f))
                    {
                        GUIUtility.systemCopyBuffer = _entry.Url;
                    }
                }
                if (!string.IsNullOrEmpty(_entry.Path))
                {
                    if (Main.UiRowButton(Main.Tr("Copy path", "复制路径"), 90f))
                    {
                        GUIUtility.systemCopyBuffer = _entry.Path;
                    }
                }
                Main.EndUiRow();
            }
        }

        // ---------- preset ----------

        public static string ExportPreset()
        {
            TufSettings s = Main.Conf.Tuf;
            string raw = string.Join("\t", new string[]
            {
                s.Enabled ? "1" : "0",
                s.X.ToString("R", CultureInfo.InvariantCulture),
                s.Y.ToString("R", CultureInfo.InvariantCulture),
                s.W.ToString("R", CultureInfo.InvariantCulture),
                s.H.ToString("R", CultureInfo.InvariantCulture),
                s.IconScale.ToString("R", CultureInfo.InvariantCulture),
                s.CacheDays.ToString(CultureInfo.InvariantCulture),
                s.ManualOnly ? "1" : "0",
                s.NoHoldTapMode.ToString(CultureInfo.InvariantCulture),
                // Slot 9 used to be IconsFolder (removed). Keep the slot empty so old codes still line up.
                "",
                s.HideWhenUnmatched ? "1" : "0",
                s.HotkeyCtrl ? "1" : "0",
                (s.HotkeyKeyName ?? "Home").Replace("\t", " "),
                s.NoHoldTapRequireHolds ? "1" : "0",
                "0",
                s.IgnoreScoreConditions ? "1" : "0",
                s.ShowXacc ? "1" : "0",
                s.DebugLog ? "1" : "0",
                s.UseScoreLabel ? "1" : "0",
                s.ShowVersionHint ? "1" : "0",
                s.InLevelPicker ? "1" : "0",
                Main.Conf.TileCountExcludeAuto ? "1" : "0"
            });
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
        }

    }
}
