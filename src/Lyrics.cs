using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace InfoHud
{
    /// <summary>歌词框的设置。</summary>
    public class LyricsSettings
    {
        public bool Enabled;
        public float X = 24f;
        public float Y = 300f;
        /// <summary>只在真正进关卡时显示（主菜单里不挂一块歌词）。</summary>
        public bool OnlyInGame = true;

        /// <summary>正文（原文）字号。</summary>
        public int FontSize = 30;
        /// <summary>翻译小字的字号。</summary>
        public int TransFontSize = 17;
        /// <summary>歌词专用字体（空 = 跟随全局 HUD 字体）。</summary>
        public string FontName = "";

        /// <summary>画不画那个半透明框。</summary>
        public bool ShowBox = true;
        /// <summary>水平居中，只允许上下拖。</summary>
        public bool CenterX;

        public float W;
        public float H;

        /// <summary>显示翻译小字。</summary>
        public bool ShowTranslation = true;
        /// <summary>翻译文件后缀，例如 zh / trans / cn。</summary>
        public string TransSuffix = "";

        public bool ShowShadow = true;
        public Color TextColor = Color.white;
        public Color TransColor = new Color(0.78f, 0.84f, 0.92f, 0.95f);

        /// <summary>一句歌词最多挂多少秒。</summary>
        public float HoldSeconds = 6f;

        /// <summary>本地没有 .lrc 时联网取词。</summary>
        public bool FetchOnline;

        /// <summary>歌词来源：0 = 自动（网易云优先，带翻译；失败退 LRCLIB） 1 = 只用 LRCLIB 2 = 只用网易云。</summary>
        public int Source;

        /// <summary>对齐窗口的缩放（0.6~2.0，1 = 660x512）。</summary>
        public float WindowScale = 1f;

        /// <summary>新谱面的默认偏移（每张谱实际用的存在 lyrics_offsets.json 里）。</summary>
        public float Offset;
    }

    /// <summary>歌词：解析 LRC、按歌曲线对齐、画那个框，以及「歌词对齐」工作窗口。</summary>
    internal static class Lyrics
    {
        private sealed class LrcLine
        {
            public float T;
            public string Text = "";
            public string Trans = "";
        }

        private static LyricsSettings S
        {
            get { return Main.Conf != null ? Main.Conf.Lyrics : null; }
        }

        // ---------- 状态 ----------

        private static readonly List<LrcLine> _lines = new List<LrcLine>();
        private static string _key = "";
        private static string _audioPath = "";
        private static string _lrcPath = "";
        private static string _transPath = "";
        private static string _status = "";
        private static float _offset;
        private static int _curIndex = -1;
        private static float _lastScan = -10f;
        private static int _scanCtl = -1;
        /// <summary>上次看到的 TUF 匹配 id（-1 = 还没看过）。</summary>
        private static long _lastTufId = -1;

        private static GUIStyle _mainStyle;
        private static GUIStyle _transStyle;
        private static int _mainSize = -1;
        private static int _transSize = -1;
        private static Font _customFont;
        private static readonly Main.BoxCache _boxCache = new Main.BoxCache();
        private static string _metricsKey = "";
        private static float _maxTextW = 100f;
        private static readonly Dictionary<char, float> _charWMain = new Dictionary<char, float>();
        private static readonly Dictionary<char, float> _charWTrans = new Dictionary<char, float>();

        private static readonly Dictionary<string, float> _offsets = new Dictionary<string, float>();
        /// <summary>被用户单独隐藏的歌词行（按谱存，键同 _offsets）。</summary>
        private static readonly Dictionary<string, HashSet<int>> _hidden = new Dictionary<string, HashSet<int>>();
        /// <summary>「本句常驻」—— 不做间奏自动收起（长音、拖得很长的那种句子用它）。</summary>
        private static readonly Dictionary<string, HashSet<int>> _keep = new Dictionary<string, HashSet<int>>();
        private static bool _offsetsLoaded;
        /// <summary>可以显示的行下标（= _lines 里没被隐藏的那些），升序。</summary>
        private static readonly List<int> _vis = new List<int>();

        private static bool _windowOpen;
        private static float _winX = 260f;
        private static float _winY = 140f;

        private static AudioSource _preview;
        private static AudioClip _clip;
        private static string _clipPath = "";
        private static UnityWebRequest _clipReq;
        private static float _clipRequestedAt = -1f;
        private static string _clipError = "";
        private static float _rate = 1f;
        /// <summary>还没落地的定位（AudioSource 没在播时直接设 time 有时不生效，等 Play 后再补一次）。</summary>
        private static float _seekTo = -1f;

        internal static bool WindowOpen
        {
            get { return _windowOpen; }
        }

        internal static void OpenWindow()
        {
            if (_windowOpen) return;

            if (Main.InGameForBoxes())
            {
                _status = Main.Tr("Close the level first — this window only opens outside gameplay.",
                                  "先退出关卡：这个窗口只能在非游玩状态下打开。");
                return;
            }

            _windowOpen = true;

            // Block the game's own mouse / keyboard while the window is open (see InputBlock.cs).
            InputBlock.SetActive(true);

            if (S != null)
            {
                float sc = Mathf.Clamp(S.WindowScale > 0f ? S.WindowScale : 1f, 0.6f, 2f);
                _winX = Mathf.Clamp(_winX, 0f, Mathf.Max(0f, Screen.width - TotalW * sc - 8f));
                _winY = Mathf.Clamp(_winY, 0f, Mathf.Max(0f, Screen.height - DesignH * sc - 8f));
            }
            if (_clip != null) SeekPreview(GameSongTime());
        }

        internal static void CloseWindow()
        {
            _windowOpen = false;
            if (_preview != null) _preview.Pause();
            InputBlock.SetActive(false);
        }

        // ---------- 生命周期 ----------

        /// <summary>每帧调一次（从 Main.OnUpdate 里）。</summary>
        internal static void Tick()
        {
            float t0 = Time.realtimeSinceStartup;
            try
            {
                TickBody();
            }
            finally
            {
                _perfTick += (Time.realtimeSinceStartup - t0) * 1000f;
                PerfSample();
            }
        }

        private static void TickBody()
        {
            if (Main.Conf == null) return;
            PollClipRequest();
            PollLrcRequest();

            LyricsSettings s = S;
            if (s == null) return;

            // Keep the input gate in sync with the window every frame.
            InputBlock.Enforce(_windowOpen);

            // Shift + F6 toggles the window. Read through the bypass so it still works while blocked.
            try
            {
                bool shift = InputBlock.GetKey(KeyCode.LeftShift) || InputBlock.GetKey(KeyCode.RightShift);
                if (shift && InputBlock.GetKeyDown(KeyCode.F6))
                {
                    if (_windowOpen) CloseWindow(); else OpenWindow();
                }
            }
            catch { }

            if (!s.Enabled)
            {
                if (_key.Length > 0)
                {
                    _key = "";
                    _lines.Clear();
                    _status = "";
                    _curIndex = -1;
                }
                return;
            }

            int ctl = CurrentControllerId();
            if (ctl == _scanCtl && Time.realtimeSinceStartup - _lastScan < 0.5f) return;
            _lastScan = Time.realtimeSinceStartup;
            _scanCtl = ctl;

            long tufId = Tuf.MatchedId;
            if (tufId != _lastTufId)
            {
                _lastTufId = tufId;
                if (_lines.Count == 0 && _lrcReq == null && tufId > 0 && _tufReloads < 3)
                {
                    _tufReloads++;
                    _deadKeys.Remove(_key);
                    _key = "";
                }
            }

            string audio = CurrentAudioPath();
            string key = audio.Length > 0 ? audio.ToLowerInvariant() : "";
            if (key == _key) return;

            _key = key;
            _lines.Clear();
            _curIndex = -1;
            _lrcPath = "";
            _transPath = "";
            _status = "";
            _offset = 0f;
            _metricsKey = "";
            if (audio.Length == 0)
            {
                _status = Main.Tr("no chart audio found", "没找到这首谱的音频文件");
                return;
            }
            if (!string.Equals(audio, _audioPath, StringComparison.OrdinalIgnoreCase)) _tufReloads = 0;
            _audioPath = audio;
            LoadOffsets();
            LoadFor(audio);
        }

        private static int CurrentControllerId()
        {
            try
            {
                return scrController.instance != null ? scrController.instance.GetInstanceID() : -1;
            }
            catch { return -1; }
        }

        private static string CurrentAudioPath()
        {
            try
            {
                scnGame game = scnGame.instance;
                if (game == null || game.levelData == null) return "";
                string lp = ADOBase.levelPath;
                if (string.IsNullOrEmpty(lp)) return "";
                string fn = game.levelData.songFilename;
                if (string.IsNullOrEmpty(fn)) return "";
                string dir = Path.GetDirectoryName(lp);
                if (string.IsNullOrEmpty(dir)) return "";
                string p = Path.Combine(dir, fn);
                return File.Exists(p) ? p : "";
            }
            catch
            {
                return "";
            }
        }

        private static void LoadFor(string audio)
        {
            string dir = Path.GetDirectoryName(audio);
            string baseName = Path.GetFileNameWithoutExtension(audio);
            _fetchDone = false;
            _fetchStage = 0;
            _page = 0;
            _hasNext = false;
            _lastQuery = "";
            _lastQuerySource = "";
            _cands.Clear();
            _lrclibPool.Clear();
            _lrclibPoolQuery = "";
            _pendingName = "";
            ResetFetchBudget();

            // ---- 1) 本地 .lrc（用户放的永远最可信，优先）----
            string lrc = PickExisting(
                Path.Combine(dir, baseName + ".lrc"),
                Path.Combine(dir, Path.GetFileName(audio) + ".lrc"),
                Path.Combine(dir, "lyrics.lrc"));
            if (lrc.Length == 0)
            {
                string song, artist;
                if (Main.TryGetSongInfo(out song, out artist))
                {
                    string safeSong = SafeFileName(song);
                    string safeArtist = SafeFileName(artist);
                    lrc = PickExisting(
                        Path.Combine(dir, safeArtist + " - " + safeSong + ".lrc"),
                        Path.Combine(dir, safeArtist + "-" + safeSong + ".lrc"),
                        Path.Combine(dir, safeSong + ".lrc"));
                }
            }
            if (lrc.Length == 0)
            {
                string[] all = SafeGetFiles(dir, "*.lrc");
                if (all.Length == 1) lrc = all[0];
            }
            if (lrc.Length > 0)
            {
                _lrcPath = lrc;
                List<LrcLine> parsed = ParseLrc(ReadText(lrc));
                ApplyTranslation(parsed, dir, baseName);
                ApplyLines(parsed, "");
                return;
            }

            // ---- 2) 联网取回来、存在 Mods\InfoHud\lyrics\ 的缓存 ----
            string cached = CachedLrcPath();
            if (cached.Length > 0 && File.Exists(cached))
            {
                _lrcPath = cached;
                List<LrcLine> parsed = ParseLrc(ReadText(cached));
                ApplyTranslation(parsed, dir, baseName);
                ApplyLines(parsed, Main.Tr(" (cached)", "（缓存）"));
                return;
            }

            // ---- 3) 联网取（谱面没填曲名时，用 TUF 认出来的那个名字）----
            if (S != null && S.FetchOnline)
            {
                if (_deadKeys.Contains(_key))
                {
                    _status = Main.Tr("already checked, no lyrics - click search to retry",
                                      "这次游戏里已经查过、没找到歌词（可点「搜索候选」手动重试）");
                    return;
                }
                StartFetch();
                return;
            }
            _status = Main.Tr("no .lrc next to the audio", "音频旁边没有 .lrc，而且关掉了联网取词");
        }

        /// <summary>主体行 + 翻译行收尾（排序 / 填进去 / 算状态）。</summary>
        private static void ApplyLines(List<LrcLine> parsed, string note)
        {
            parsed.Sort(delegate (LrcLine a, LrcLine b) { return a.T.CompareTo(b.T); });
            _lines.AddRange(parsed);
            RebuildVisible();
            _offset = OffsetFor(_key);

            int withTrans = 0;
            for (int i = 0; i < _lines.Count; i++) if (_lines[i].Trans.Length > 0) withTrans++;
            _status = _lines.Count + Main.Tr(" lines", " 行")
                      + (withTrans > 0 ? Main.Tr(", translation on ", "，带翻译 ") + withTrans + Main.Tr(" lines", " 行") : "")
                      + (_offset != 0f ? Main.Tr(", offset ", "，偏移 ") + _offset.ToString("+0.00;-0.00", CultureInfo.InvariantCulture) : "")
                      + note;
            _metricsKey = "";
            try
            {
                EnsureStyles();
                EnsureMetrics();
            }
            catch { }
        }

        /// <summary>翻译：&lt;音频&gt;.&lt;后缀&gt;.lrc → &lt;音频&gt;.trans.lrc → 双语 LRC 拆行。</summary>
        private static void ApplyTranslation(List<LrcLine> parsed, string dir, string baseName)
        {
            string suffix = (S != null ? S.TransSuffix : "" ?? "").Trim().TrimStart('.');
            string trans = "";
            if (suffix.Length > 0)
            {
                trans = PickExisting(Path.Combine(dir, baseName + "." + suffix + ".lrc"));
            }
            if (trans.Length == 0)
            {
                trans = PickExisting(Path.Combine(dir, baseName + ".trans.lrc"));
            }
            if (trans.Length > 0)
            {
                _transPath = trans;
                MergeTranslation(parsed, ParseLrc(ReadText(trans)));
            }
            else
            {
                SplitBilingual(parsed);
            }
        }

        // ---------- 联网取词（LRCLIB + 网易云） ----------

        private sealed class Cand
        {
            public int Source;
            public long Ref;
            public string Track = "";
            public string Artist = "";
            public double Dur;
            public bool Instrumental;
            public string Synced = "";
        }

        // ---- 搜索结果（右侧面板）----
        private const int PageSize = 10;
        private static readonly List<Cand> _cands = new List<Cand>();
        private static readonly List<Cand> _lrclibPool = new List<Cand>();
        private static string _lrclibPoolQuery = "";
        private static int _page;
        private static bool _hasNext;
        private static string _lastQuery = "";
        private static int _searchSource = -1;
        private static UnityWebRequest _lrcReq;
        private static int _fetchStage;
        private static bool _fetchDone;
        private static bool _autoMatching = true;
        private static string _pendingName = "";
        /// <summary>当前查询词是不是从「音频文件名」凑出来的（不是谱面/TUF 的元数据）。</summary>
        private static bool _queryFromFile;
        /// <summary>查询词来自哪一路：谱面 / TUF / 文件名。</summary>
        private static string _querySource = "";
        /// <summary>当前列表用的查询词来源（跟着 _lastQuery 一起记）。</summary>
        private static string _lastQuerySource = "";

        private const int MaxFetchReqs = 6;
        private static int _fetchReqs;
        /// <summary>TUF 匹配结果变化引起的重载次数（防止它抖一下就连环重查）。</summary>
        private static int _tufReloads;

        /// <summary>这次游戏里已经查过、确实没有歌词的音频（键是小写完整路径）。</summary>
        private static readonly HashSet<string> _deadKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>领一个请求额度。</summary>
        private static bool SpendFetch()
        {
            if (_fetchReqs >= MaxFetchReqs)
            {
                _fetchStage = 0;
                _deadKeys.Add(_key);
                _status = Main.Tr("auto lookup stopped after " + MaxFetchReqs + " requests - search manually",
                                  "自动搜索已试过 " + MaxFetchReqs + " 次，不再自动联网（右边可以手动搜）");
                return false;
            }
            _fetchReqs++;
            return true;
        }

        /// <summary>用户手动重搜 / 点候选时，重新给一份额度。</summary>
        private static void ResetFetchBudget()
        {
            _fetchReqs = 0;
        }

        private static UnityWebRequest BuildLrcRequest(string url)
        {
            UnityWebRequest req = UnityWebRequest.Get(url);
            req.SetRequestHeader("Accept", "application/json");
            // Public API (LRCLIB): identify as this mod, no browser disguise.
            req.SetRequestHeader("User-Agent", Main.UserAgent);
            req.timeout = 12;
            return req;
        }

        private const string NetEaseUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";

        private static UnityWebRequest BuildNeRequest(string url)
        {
            UnityWebRequest req = BuildLrcRequest(url);
            req.SetRequestHeader("Referer", "https://music.163.com/");
            req.SetRequestHeader("Cookie", "appver=2.0.2");
            // NetEase is not a public API and expects a browser-shaped UA.
            req.SetRequestHeader("User-Agent", NetEaseUa);
            return req;
        }

        /// <summary>搜索渠道：窗口里没手动选过就跟随设置。</summary>
        private static int SearchSource()
        {
            if (_searchSource >= 0) return _searchSource;
            return (S != null && S.Source == 1) ? 1 : 0;
        }

        /// <summary>搜索用的查询词：谱面曲名 → TUF 认出来的 → **音频文件名**。</summary>
        private static bool TryGetQuery(out string song, out string artist)
        {
            song = "";
            artist = "";
            _querySource = "";

            try
            {
                scnGame game = scnGame.instance;
                if (game != null && game.levelData != null)
                {
                    song = (Main.StripTagsInternal(game.levelData.song ?? "") ?? "").Trim();
                    artist = (Main.StripTagsInternal(game.levelData.artist ?? "") ?? "").Trim();
                }
            }
            catch { }
            if (song.Length > 0)
            {
                _queryFromFile = false;
                _querySource = Main.Tr("chart", "谱面");
                return true;
            }

            string ts, ta;
            if (Tuf.TryGetMatchedSong(out ts, out ta))
            {
                song = (ts ?? "").Trim();
                artist = (ta ?? "").Trim();
                if (song.Length > 0)
                {
                    _queryFromFile = false;
                    _querySource = "TUF";
                    return true;
                }
            }

            string fn = "";
            try { fn = Path.GetFileNameWithoutExtension(_audioPath ?? ""); } catch { }
            fn = (fn ?? "").Replace('_', ' ').Trim();
            if (fn.Length == 0) return false;
            fn = Regex.Replace(fn, @"^\s*\d{1,3}\s*[\.\-]\s*(?=\D)", "");
            fn = Regex.Replace(fn, @"^\s*\d{1,3}\s+(?=\D)", "");
            song = fn.Trim();
            artist = "";
            _queryFromFile = true;
            _querySource = Main.Tr("file name", "文件名");
            return song.Length > 0;
        }

        /// <summary>搜索前把曲名洗干净（去掉括注），空串就退回原曲名。</summary>
        private static string CleanQuery(string song)
        {
            string q = StripBrackets(song ?? "");
            return string.IsNullOrEmpty(q) ? (song ?? "").Trim() : q;
        }

        private static void StartFetch()
        {
            if (_fetchDone) return;
            string song, artist;
            if (!TryGetQuery(out song, out artist) || string.IsNullOrEmpty(song))
            {
                _status = Main.Tr("no title and no usable file name - drop a .lrc next to the audio",
                                  "没有曲名，也没有能用的文件名 —— 放个 .lrc 到音频旁边吧");
                return;
            }
            _fetchDone = true;
            _autoMatching = true;
            _page = 0;
            int src = S != null ? S.Source : 0;
            if (src == 1) SendLrclibGet();
            else SendNeSearch(0);
        }

        /// <summary>窗口里的「搜索 / 上一页 / 下一页」都走这里：手动操作不受请求上限约束。</summary>
        private static void StartManualSearch(int page)
        {
            if (_lrcReq != null) return;
            _autoMatching = false;
            _deadKeys.Remove(_key);
            ResetFetchBudget();
            if (SearchSource() == 1) SendLrclibSearch(page);
            else SendNeSearch(page);
        }

        // ---- LRCLIB ----

        private static void SendLrclibGet()
        {
            if (_lrcReq != null) return;
            if (!SpendFetch()) return;
            string song, artist;
            TryGetQuery(out song, out artist);
            _fetchStage = 1;
            _lrcReq = BuildLrcRequest("https://lrclib.net/api/get?track_name=" + Uri.EscapeDataString(song ?? "")
                                      + "&artist_name=" + Uri.EscapeDataString(artist ?? ""));
            _lrcReq.SendWebRequest();
            _status = Main.Tr("looking up lyrics on LRCLIB...", "正在从 LRCLIB 取歌词…");
        }

        private static void SendLrclibSearch()
        {
            SendLrclibSearch(0);
        }

        private static void SendLrclibSearch(int page)
        {
            if (_lrcReq != null) return;
            string song, artist;
            TryGetQuery(out song, out artist);
            string q = CleanQuery(song);
            if (string.IsNullOrEmpty(q))
            {
                _status = Main.Tr("nothing to search with", "没有可用来搜索的词");
                return;
            }

            _page = page;
            _lastQuery = q;
            _lastQuerySource = _querySource;

            if (_lrclibPoolQuery == q && _lrclibPool.Count > 0)
            {
                SlicePool();
                _status = "LRCLIB · " + PageLabel();
                return;
            }

            if (!SpendFetch()) return;
            _fetchStage = 2;
            _cands.Clear();
            _hasNext = false;
            _lrcReq = BuildLrcRequest("https://lrclib.net/api/search?q=" + Uri.EscapeDataString(q));
            _lrcReq.SendWebRequest();
            _status = Main.Tr("searching LRCLIB...", "在 LRCLIB 上搜索…");
        }

        // ---- 网易云 ----

        private static void SendNeSearch()
        {
            SendNeSearch(0);
        }

        private static void SendNeSearch(int page)
        {
            if (_lrcReq != null) return;
            if (!SpendFetch()) return;
            string song, artist;
            if (!TryGetQuery(out song, out artist) || string.IsNullOrEmpty(song))
            {
                _status = Main.Tr("no title and no usable file name - cannot search",
                                  "没有曲名，也没有能用的文件名，搜不了");
                return;
            }
            string q = CleanQuery(song);
            _page = page;
            _lastQuery = q;
            _lastQuerySource = _querySource;
            _fetchStage = 3;
            _cands.Clear();
            _hasNext = false;
            _lrcReq = BuildNeRequest("https://music.163.com/api/search/get?s=" + Uri.EscapeDataString(q)
                                     + "&type=1&limit=" + PageSize + "&offset=" + (page * PageSize));
            _lrcReq.SendWebRequest();
            _status = Main.Tr("searching NetEase...", "正在网易云搜索…");
        }

        private static void SendNeLyric(long id)
        {
            if (_lrcReq != null) return;
            if (!SpendFetch()) return;
            _fetchStage = 4;
            _lrcReq = BuildNeRequest("https://music.163.com/api/song/lyric?id=" + id
                                     + "&lv=1&kv=0&tv=-1");
            _lrcReq.SendWebRequest();
            _status = Main.Tr("fetching lyrics + translation...", "正在取歌词与翻译…");
        }

        /// <summary>把 LRCLIB 的 pool 按当前页切进 _cands。</summary>
        private static void SlicePool()
        {
            _cands.Clear();
            int start = _page * PageSize;
            for (int i = start; i < _lrclibPool.Count && _cands.Count < PageSize; i++) _cands.Add(_lrclibPool[i]);
            _hasNext = _lrclibPool.Count > start + PageSize;
        }

        private static string PageLabel()
        {
            return Main.Tr("page ", "第 ") + (_page + 1) + Main.Tr(" · ", " 页 · ")
                   + _cands.Count + Main.Tr(" results", " 条")
                   + (_hasNext ? Main.Tr(" (more)", "（还有）") : "");
        }

        private static void PollLrcRequest()
        {
            if (_lrcReq == null) return;
            if (!_lrcReq.isDone) return;
            UnityWebRequest req = _lrcReq;
            _lrcReq = null;
            int stage = _fetchStage;
            try
            {
                if (req.responseCode == 404 || req.responseCode == 400)
                {
                    req.Dispose();
                    NextAfterFail(stage, "404");
                    return;
                }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    string why = req.responseCode > 0
                        ? req.responseCode.ToString(CultureInfo.InvariantCulture)
                        : (req.error ?? "?");
                    req.Dispose();
                    NextAfterFail(stage, why);
                    return;
                }
                string body = req.downloadHandler != null ? req.downloadHandler.text : "";
                req.Dispose();
                if (stage == 1) ApplyLrclibGet(body);
                else if (stage == 2) ApplyLrclibSearch(body);
                else if (stage == 3) ApplyNeSearch(body);
                else if (stage == 4) ApplyNeLyric(body);
            }
            catch (Exception e)
            {
                _status = Main.Tr("lyrics lookup error: ", "取词出错：") + e.Message;
                try { req.Dispose(); } catch { }
            }
        }

        /// <summary>失败后按来源决定下一步：自动模式两家里来回退，单来源模式就到头。</summary>
        private static void NextAfterFail(int stage, string why)
        {
            int src = S != null ? S.Source : 0;
            if (stage == 1) { SendLrclibSearch(); return; }
            if (stage == 2)
            {
                _status = _cands.Count > 0
                    ? (Main.Tr("no exact match - ", "没有严格匹配 —— ") + _cands.Count + Main.Tr(" candidates below", " 个候选在下面"))
                    : (Main.Tr("LRCLIB failed: ", "LRCLIB 失败：") + why);
                return;
            }
            if (stage == 3)
            {
                if (src == 0) { SendLrclibGet(); return; }
                _status = Main.Tr("NetEase failed: ", "网易云失败：") + why;
                return;
            }
            if (stage == 4)
            {
                _pendingName = "";
                if (src == 0) { SendLrclibGet(); return; }
                _status = Main.Tr("NetEase lyric failed: ", "网易云歌词获取失败：") + why;
            }
        }

        // ---- 各阶段解析 ----

        private static void ApplyLrclibGet(string body)
        {
            JObject o = JObject.Parse(body);
            if (o["instrumental"] != null && (bool)o["instrumental"])
            {
                _status = Main.Tr("platform marks this as instrumental", "平台把这首标成纯音乐（没有人声）");
                return;
            }
            string synced = (string)o["syncedLyrics"] ?? "";
            string hit = ((string)o["trackName"] ?? "") + " - " + ((string)o["artistName"] ?? "");
            if (synced.Length == 0)
            {
                _status = Main.Tr("no synced lyrics on LRCLIB", "这首歌在 LRCLIB 上没有同步歌词");
                return;
            }
            ApplySynced(synced, "", Main.Tr(" · LRCLIB: ", " · 来自 LRCLIB：") + hit);
        }

        private static void ApplyLrclibSearch(string body)
        {
            JArray arr = JArray.Parse(body);

            _lrclibPool.Clear();
            foreach (JToken t in arr)
            {
                JObject c = t as JObject;
                if (c == null) continue;
                string sy = (string)c["syncedLyrics"] ?? "";
                if (sy.Length == 0) continue;
                Cand cd = new Cand();
                cd.Source = 0;
                cd.Track = (string)c["trackName"] ?? "";
                cd.Artist = (string)c["artistName"] ?? "";
                cd.Dur = c["duration"] != null ? (double)c["duration"] : 0;
                cd.Instrumental = c["instrumental"] != null && (bool)c["instrumental"];
                cd.Synced = sy;
                _lrclibPool.Add(cd);
                if (_lrclibPool.Count >= 60) break;
            }
            _lrclibPoolQuery = _lastQuery;
            SlicePool();

            if (_lrclibPool.Count == 0)
            {
                _status = Main.Tr("not found on LRCLIB", "LRCLIB 上没有这首歌");
                return;
            }
            if (!_autoMatching)
            {
                _status = "LRCLIB · " + PageLabel();
                return;
            }

            string song, artist;
            if (Main.TryGetSongInfo(out song, out artist)) _queryFromFile = false;
            else TryGetQuery(out song, out artist);
            string na = NormForMatch(artist ?? "");
            if (_queryFromFile && na.Length == 0)
            {
                _status = Main.Tr("no exact match - pick one on the right", "没有严格匹配 —— 右边挑一条");
                return;
            }
            Cand best = null;
            for (int i = 0; i < _lrclibPool.Count; i++)
            {
                Cand cd = _lrclibPool[i];
                if (cd.Instrumental) continue;
                if (!TitleMatches(cd.Track, song)) continue;
                if (na.Length > 0)
                {
                    string ca = NormForMatch(cd.Artist);
                    if (ca.Length == 0 || !(ca.Contains(na) || na.Contains(ca))) continue;
                }
                best = cd;
                break;
            }
            if (best == null)
            {
                _status = Main.Tr("no exact match - pick one on the right", "没有严格匹配 —— 右边挑一条");
                return;
            }
            ApplySynced(best.Synced, "", Main.Tr(" · LRCLIB: ", " · 来自 LRCLIB：") + best.Track + " - " + best.Artist);
        }

        private static void ApplyNeSearch(string body)
        {
            JObject root = JObject.Parse(body);
            JToken result = root["result"];
            JArray songs = result != null ? result["songs"] as JArray : null;

            _cands.Clear();
            _hasNext = false;
            if (songs != null)
            {
                foreach (JToken t in songs)
                {
                    JObject s2 = t as JObject;
                    if (s2 == null) continue;
                    Cand cd = new Cand();
                    cd.Source = 1;
                    cd.Ref = s2["id"] != null ? (long)s2["id"] : 0;
                    cd.Track = (string)s2["name"] ?? "";
                    cd.Dur = s2["duration"] != null ? (double)(long)s2["duration"] / 1000.0 : 0;
                    StringBuilder ar = new StringBuilder();
                    JArray arr2 = s2["artists"] as JArray;
                    if (arr2 != null)
                    {
                        for (int i = 0; i < arr2.Count; i++)
                        {
                            if (i > 0) ar.Append("/");
                            ar.Append((string)arr2[i]["name"] ?? "");
                        }
                    }
                    cd.Artist = ar.ToString();
                    _cands.Add(cd);
                }
                _hasNext = _cands.Count >= PageSize;
            }

            if (_cands.Count == 0)
            {
                if (_autoMatching && (S != null ? S.Source : 0) == 0) { SendLrclibGet(); return; }
                _status = Main.Tr("not found on NetEase", "网易云上没找到");
                return;
            }

            if (!_autoMatching)
            {
                _status = "网易云 · " + PageLabel();
                return;
            }

            string song, artist;
            if (Main.TryGetSongInfo(out song, out artist)) _queryFromFile = false;
            else TryGetQuery(out song, out artist);
            string na = NormForMatch(artist ?? "");
            if (_queryFromFile && na.Length == 0)
            {
                _status = Main.Tr("no exact match - pick one on the right", "没有严格匹配 —— 右边挑一条");
                return;
            }
            Cand best = null;
            for (int i = 0; i < _cands.Count; i++)
            {
                Cand cd = _cands[i];
                if (!TitleMatches(cd.Track, song)) continue;
                if (na.Length > 0)
                {
                    string ca = NormForMatch(cd.Artist);
                    if (ca.Length == 0 || !(ca.Contains(na) || na.Contains(ca))) continue;
                }
                best = cd;
                break;
            }
            if (best != null)
            {
                _pendingName = best.Track + " - " + best.Artist;
                SendNeLyric(best.Ref);
                return;
            }
            if ((S != null ? S.Source : 0) == 0) { SendLrclibGet(); return; }
            _status = Main.Tr("no exact match - pick one on the right", "没有严格匹配 —— 右边挑一条");
        }

        private static void ApplyNeLyric(string body)
        {
            JObject o = JObject.Parse(body);
            string lrc = "";
            JToken lrcNode = o["lrc"];
            if (lrcNode != null) lrc = (string)lrcNode["lyric"] ?? "";
            string trans = "";
            JToken tv = o["tlyric"];
            if (tv != null) trans = (string)tv["lyric"] ?? "";

            List<LrcLine> parsed = ParseLrc(lrc);
            FilterCredits(parsed);
            if (parsed.Count == 0)
            {
                if ((S != null ? S.Source : 0) == 0) { SendLrclibGet(); return; }
                _status = Main.Tr("NetEase has no synced lyrics for this one", "网易云这首没有同步歌词");
                return;
            }
            string hit = "";
            if (_pendingName.Length > 0)
            {
                hit = _pendingName;
                _pendingName = "";
            }
            else
            {
                string song, artist;
                Main.TryGetSongInfo(out song, out artist);
                hit = song;
            }
            ApplyParsed(parsed, trans, Main.Tr(" · NetEase: ", " · 来自网易云：") + hit);
        }

        /// <summary>网易云的歌词开头常有「作词 : xxx」这类制作信息，按行滤掉。</summary>
        private static void FilterCredits(List<LrcLine> parsed)
        {
            if (parsed == null || parsed.Count == 0) return;
            parsed.RemoveAll(delegate (LrcLine l)
            {
                string t = (l.Text ?? "").Trim();
                if (t.Length == 0) return false;
                return Regex.IsMatch(t, "^(作词|作曲|编曲|混音|母带|制作人|监制|出品|词|曲|演唱|原唱|翻唱|和声|吉他|贝斯|鼓|Keyboard|Guitar|Bass|Drum)\\s*[:：]");
            });
        }

        /// <summary>已经有 LRC 文本时统一走这里：存缓存 → 解析 → 合翻译 → 显示。</summary>
        private static void ApplySynced(string synced, string transLrc, string note)
        {
            ApplyParsed(ParseLrc(synced), transLrc, note);
        }

        private static void ApplyParsed(List<LrcLine> parsed, string transLrc, string note)
        {
            if (parsed == null || parsed.Count == 0)
            {
                _status = Main.Tr("no synced lyrics", "没有同步歌词");
                return;
            }
            _deadKeys.Remove(_key);
            string dir = Path.GetDirectoryName(_audioPath);
            string baseName = Path.GetFileNameWithoutExtension(_audioPath);

            string suffix = (S != null ? S.TransSuffix : "" ?? "").Trim().TrimStart('.');
            string local = "";
            if (suffix.Length > 0) local = PickExisting(Path.Combine(dir, baseName + "." + suffix + ".lrc"));
            if (local.Length == 0) local = PickExisting(Path.Combine(dir, baseName + ".trans.lrc"));
            if (local.Length > 0)
            {
                _transPath = local;
                MergeTranslation(parsed, ParseLrc(ReadText(local)));
            }
            else if (!string.IsNullOrEmpty(transLrc))
            {
                List<LrcLine> tv = ParseLrc(transLrc);
                FilterCredits(tv);
                MergeTranslation(parsed, tv);
            }
            else
            {
                SplitBilingual(parsed);
            }

            string cachePath = CachedLrcPath();
            if (cachePath.Length > 0)
            {
                try
                {
                    SafeIo.WriteAllText(cachePath, RebuildLrc(parsed));
                    _lrcPath = cachePath;
                }
                catch { }
            }
            _lines.Clear();
            ApplyLines(parsed, note);
        }

        /// <summary>把合并后的行写回标准 LRC（正文一行，翻译紧跟同一时间戳的第二行）。</summary>
        private static string RebuildLrc(List<LrcLine> parsed)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parsed.Count; i++)
            {
                int m = (int)(parsed[i].T / 60f);
                float s2 = parsed[i].T - m * 60f;
                string tag = "[" + m.ToString("00", CultureInfo.InvariantCulture) + ":"
                             + s2.ToString("00.00", CultureInfo.InvariantCulture) + "]";
                sb.Append(tag).Append(parsed[i].Text).Append('\n');
                if (parsed[i].Trans.Length > 0) sb.Append(tag).Append(parsed[i].Trans).Append('\n');
            }
            return sb.ToString();
        }


        /// <summary>用户点了某个候选：套用它、存进缓存，下次这张谱直接命中。</summary>
        private static void ApplyCand(int i)
        {
            if (i < 0 || i >= _cands.Count) return;
            Cand c = _cands[i];
            if (c.Source == 1)
            {
                if (_lrcReq != null) return;
                _deadKeys.Remove(_key);
                ResetFetchBudget();
                _pendingName = c.Track + " - " + c.Artist;
                SendNeLyric(c.Ref);
                return;
            }
            ApplySynced(c.Synced, "", Main.Tr(" · picked: ", " · 手动选择：") + c.Track + " - " + c.Artist);
        }

        /// <summary>取回来的缓存位置：Mods\InfoHud\lyrics\&lt;曲师 - 曲名&gt;.lrc。</summary>
        private static string CachedLrcPath()
        {
            try
            {
                string dir = Path.Combine(Main.ModDir, "lyrics");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string song, artist;
                Main.TryGetSongInfo(out song, out artist);
                string name = SafeFileName(string.IsNullOrEmpty(artist) ? song : artist + " - " + song);
                if (name.Length == 0) name = SafeFileName(Path.GetFileNameWithoutExtension(_audioPath));
                if (name.Length == 0) name = "lyrics";
                if (name.Length > 80) name = name.Substring(0, 80);
                return Path.Combine(dir, name + ".lrc");
            }
            catch
            {
                return "";
            }
        }

        /// <summary>去掉 "(feat. …)" / "[EX]" / "（…）" 这类括注。</summary>
        private static string StripBrackets(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return System.Text.RegularExpressions.Regex.Replace(s, @"\s*[\(（\[\{【][^\)）\]\}】]*[\)）\]\}】]\s*", " ").Trim();
        }

        /// <summary>曲名是否算同一首：两边都取「原样」和「去括注」两种形式，四种组合里有一对相等就算。</summary>
        private static bool TitleMatches(string candTitle, string song)
        {
            string c1 = NormForMatch(candTitle);
            string c2 = NormForMatch(StripBrackets(candTitle));
            string w1 = NormForMatch(song);
            string w2 = NormForMatch(StripBrackets(song));
            if (c1.Length > 0)
            {
                if (c1 == w1) return true;
                if (w2.Length > 0 && c1 == w2) return true;
            }
            if (c2.Length > 0)
            {
                if (c2 == w1) return true;
                if (w2.Length > 0 && c2 == w2) return true;
            }
            return false;
        }

        /// <summary>只留字母数字与假名/汉字。</summary>
        private static string NormForMatch(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            char[] bad = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = true;
                for (int k = 0; k < bad.Length; k++) if (bad[k] == c) { ok = false; break; }
                sb.Append(ok ? c : '_');
            }
            return sb.ToString().Trim();
        }

        private static string PickExisting(params string[] paths)
        {
            for (int i = 0; i < paths.Length; i++)
            {
                try { if (File.Exists(paths[i])) return paths[i]; }
                catch { }
            }
            return "";
        }

        private static string[] SafeGetFiles(string dir, string pattern)
        {
            try { return Directory.GetFiles(dir, pattern); }
            catch { return new string[0]; }
        }

        private static string ReadText(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            }
            try { return new UTF8Encoding(false).GetString(raw); }
            catch { return Encoding.Default.GetString(raw); }
        }

        // ---------- 解析 ----------

        private static readonly Regex TimeTag =
            new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[\.:](\d{1,3}))?\]", RegexOptions.Compiled);

        private static List<LrcLine> ParseLrc(string text)
        {
            List<LrcLine> list = new List<LrcLine>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\t');
                if (line.Length == 0) continue;
                MatchCollection ms = TimeTag.Matches(line);
                if (ms.Count == 0) continue;
                string content = TimeTag.Replace(line, "").Trim();
                foreach (Match m in ms)
                {
                    int mm = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int ss = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    double frac = 0;
                    if (m.Groups[3].Success)
                    {
                        string f = m.Groups[3].Value;
                        if (f.Length == 1) frac = int.Parse(f) / 10.0;
                        else if (f.Length == 2) frac = int.Parse(f) / 100.0;
                        else frac = int.Parse(f) / 1000.0;
                    }
                    LrcLine l = new LrcLine();
                    l.T = (float)(mm * 60.0 + ss + frac);
                    l.Text = content;
                    list.Add(l);
                }
            }
            return list;
        }

        /// <summary>把同时间戳的翻译行并到主行上。</summary>
        private static void MergeTranslation(List<LrcLine> main, List<LrcLine> trans)
        {
            if (main.Count == 0 || trans.Count == 0) return;
            for (int i = 0; i < main.Count; i++)
            {
                LrcLine best = null;
                float bestD = 0.35f;
                for (int j = 0; j < trans.Count; j++)
                {
                    float d = Mathf.Abs(trans[j].T - main[i].T);
                    if (d < bestD) { bestD = d; best = trans[j]; }
                }
                if (best != null) main[i].Trans = best.Text;
            }
        }

        /// <summary>双语 LRC：同一时间戳出现两行 → 第二行当翻译。</summary>
        private static void SplitBilingual(List<LrcLine> list)
        {
            if (list.Count < 2) return;
            List<LrcLine> extra = new List<LrcLine>();
            for (int i = 1; i < list.Count; i++)
            {
                if (Mathf.Abs(list[i].T - list[i - 1].T) > 0.02f) continue;
                if (list[i - 1].Trans.Length > 0) continue;
                list[i - 1].Trans = list[i].Text;
                extra.Add(list[i]);
            }
            for (int i = 0; i < extra.Count; i++) list.Remove(extra[i]);
        }

        // ---------- 偏移持久化 ----------

        private static string OffsetsPath
        {
            get { return Path.Combine(Main.ModDir, "lyrics_offsets.json"); }
        }

        private static void LoadOffsets()
        {
            if (_offsetsLoaded) return;
            _offsetsLoaded = true;
            try
            {
                string p = OffsetsPath;
                if (!File.Exists(p)) return;
                JObject root = JObject.Parse(File.ReadAllText(p, Encoding.UTF8));
                foreach (KeyValuePair<string, JToken> kv in root)
                {
                    try
                    {
                        if (kv.Value != null && kv.Value.Type == JTokenType.Object)
                        {
                            JObject o = (JObject)kv.Value;
                            if (o["offset"] != null) _offsets[kv.Key] = (float)o["offset"];
                            JArray arr = o["hidden"] as JArray;
                            if (arr != null && arr.Count > 0) _hidden[kv.Key] = ToIndexSet(arr);
                            JArray keep = o["keep"] as JArray;
                            if (keep != null && keep.Count > 0) _keep[kv.Key] = ToIndexSet(keep);
                        }
                        else
                        {
                            _offsets[kv.Key] = (float)kv.Value;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void SaveOffsets()
        {
            try
            {
                JObject root = new JObject();
                List<string> keys = new List<string>(_offsets.Keys);
                foreach (string k in _hidden.Keys) if (!keys.Contains(k)) keys.Add(k);
                foreach (string k in _keep.Keys) if (!keys.Contains(k)) keys.Add(k);
                keys.Sort(StringComparer.Ordinal);
                foreach (string k in keys)
                {
                    HashSet<int> hid;
                    bool hasHid = _hidden.TryGetValue(k, out hid) && hid.Count > 0;
                    HashSet<int> keep;
                    bool hasKeep = _keep.TryGetValue(k, out keep) && keep.Count > 0;
                    float off;
                    bool hasOff = _offsets.TryGetValue(k, out off);

                    if (!hasHid && !hasKeep)
                    {
                        if (hasOff) root[k] = Math.Round(off, 3);
                        continue;
                    }
                    JObject o = new JObject();
                    o["offset"] = Math.Round(hasOff ? off : 0f, 3);
                    if (hasHid) o["hidden"] = ToIndexArray(hid);
                    if (hasKeep) o["keep"] = ToIndexArray(keep);
                    root[k] = o;
                }
                SafeIo.WriteAllText(OffsetsPath, root.ToString());
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("Lyrics.SaveOffsets", e);
            }
        }

        private static float OffsetFor(string key)
        {
            float v;
            if (key.Length > 0 && _offsets.TryGetValue(key, out v)) return v;
            return S != null ? S.Offset : 0f;
        }

        private static void SetOffset(string key, float value)
        {
            if (key.Length == 0) return;
            if (Mathf.Abs(value) < 0.005f) _offsets.Remove(key);
            else _offsets[key] = value;
            _offset = value;
            SaveOffsets();
        }

        // ---------- 时钟 ----------

        /// <summary>游戏里这首歌**实际播到哪**（AudioSource 的采样位置），也就是 LRC 时间戳所在的那根轴。</summary>
        internal static float GameSongTime()
        {
            try
            {
                scrConductor con = scrConductor.instance;
                if (con == null) return 0f;
                AudioSource src = con.song;
                if (src != null && src.clip != null) return Mathf.Max(0f, src.time);
                float t = (float)(con.addoffset + con.songposition_minusi);
                return t < 0f ? 0f : t;
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>兼容旧调用点：歌词和窗口统一走 GameSongTime。</summary>
        internal static float SongTime()
        {
            return GameSongTime();
        }

        /// <summary>对齐窗口里的“当前时间”：有预览音频就用预览的，否则跟游戏音频。</summary>
        private static float ClockTime()
        {
            if (_preview != null && _preview.clip != null) return _preview.time;
            return GameSongTime();
        }

        private static bool InLevel
        {
            get
            {
                try
                {
                    return scnGame.instance != null && scrController.instance != null
                           && scrController.instance.gameworld;
                }
                catch { return false; }
            }
        }

        private static HashSet<int> ToIndexSet(JArray arr)
        {
            HashSet<int> set = new HashSet<int>();
            foreach (JToken t in arr)
            {
                try { set.Add((int)t); } catch { }
            }
            return set;
        }

        private static JArray ToIndexArray(HashSet<int> set)
        {
            List<int> idx = new List<int>(set);
            idx.Sort();
            JArray arr = new JArray();
            for (int i = 0; i < idx.Count; i++) arr.Add(idx[i]);
            return arr;
        }

        /// <summary>粗估一句「唱完」要多久：CJK 约 0.32 秒/字、拉丁 0.11 秒/字符，再加 1.5 秒收尾。</summary>
        private static float EstimateSingSeconds(LrcLine l)
        {
            string t = l.Text ?? "";
            float v = 1.5f;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (char.IsWhiteSpace(c)) continue;
                v += c >= 0x2E80 ? 0.32f : 0.11f;
            }
            return v;
        }

        /// <summary>这句现在该不该收起来（长间奏）。</summary>
        private static bool ShouldHoldOff(int idx, float time)
        {
            if (S == null || S.HoldSeconds <= 0f) return false;
            if (IsKept(idx)) return false;
            LrcLine cur = _lines[idx];
            float nextT = idx + 1 < _lines.Count ? _lines[idx + 1].T : float.MaxValue;
            float gap = nextT - cur.T;
            float minGap = Mathf.Max(S.HoldSeconds * 3f, 12f);
            if (gap < minGap) return false;
            float hold = Mathf.Max(S.HoldSeconds, EstimateSingSeconds(cur));
            return (time - _offset) > cur.T + hold;
        }

        // ---------- 预设码（B64 + 制表符，按位向前兼容） ----------

        /// <summary>歌词框设置导出成预设段；字体文件名不进分享码。</summary>
        public static string ExportPreset()
        {
            if (Main.Conf == null) return "";
            LyricsSettings s = Main.Conf.Lyrics;
            string raw = string.Join("\t", new string[]
            {
                s.Enabled ? "1" : "0",
                s.X.ToString("R", CultureInfo.InvariantCulture),
                s.Y.ToString("R", CultureInfo.InvariantCulture),
                s.W.ToString("R", CultureInfo.InvariantCulture),
                s.H.ToString("R", CultureInfo.InvariantCulture),
                s.OnlyInGame ? "1" : "0",
                s.FontSize.ToString(CultureInfo.InvariantCulture),
                s.TransFontSize.ToString(CultureInfo.InvariantCulture),
                s.ShowBox ? "1" : "0",
                s.CenterX ? "1" : "0",
                s.ShowTranslation ? "1" : "0",
                s.ShowShadow ? "1" : "0",
                s.HoldSeconds.ToString("R", CultureInfo.InvariantCulture),
                s.WindowScale.ToString("R", CultureInfo.InvariantCulture),
                Cl(s.TextColor.r), Cl(s.TextColor.g), Cl(s.TextColor.b), Cl(s.TextColor.a),
                Cl(s.TransColor.r), Cl(s.TransColor.g), Cl(s.TransColor.b), Cl(s.TransColor.a),
                "",
                "",
            });
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
        }

        private static string Cl(float v)
        {
            return Mathf.Clamp01(v).ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>应用预设里的歌词段。</summary>
        public static void ImportPreset(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return;
            try
            {
                string raw = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                string[] p = raw.Split('\t');
                if (p.Length < 14) return;
                LyricsSettings s = Main.Conf.Lyrics;
                s.Enabled = p[0] == "1";
                s.X = float.Parse(p[1], CultureInfo.InvariantCulture);
                s.Y = float.Parse(p[2], CultureInfo.InvariantCulture);
                s.W = float.Parse(p[3], CultureInfo.InvariantCulture);
                s.H = float.Parse(p[4], CultureInfo.InvariantCulture);
                s.OnlyInGame = p[5] == "1";
                s.FontSize = Mathf.Clamp((int)float.Parse(p[6], CultureInfo.InvariantCulture), 10, 80);
                s.TransFontSize = Mathf.Clamp((int)float.Parse(p[7], CultureInfo.InvariantCulture), 8, 60);
                if (p.Length > 8) s.ShowBox = p[8] == "1";
                if (p.Length > 9) s.CenterX = p[9] == "1";
                if (p.Length > 10) s.ShowTranslation = p[10] == "1";
                if (p.Length > 11) s.ShowShadow = p[11] == "1";
                if (p.Length > 12) s.HoldSeconds = Mathf.Clamp(float.Parse(p[12], CultureInfo.InvariantCulture), 0f, 20f);
                if (p.Length > 13) s.WindowScale = Mathf.Clamp(float.Parse(p[13], CultureInfo.InvariantCulture), 0.6f, 2f);
                if (p.Length > 21)
                {
                    s.TextColor = PresetColor(p[14], p[15], p[16], p[17], s.TextColor);
                    s.TransColor = PresetColor(p[18], p[19], p[20], p[21], s.TransColor);
                }
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("Lyrics.ImportPreset", e);
            }
        }

        private static Color PresetColor(string r, string g, string b, string a, Color fallback)
        {
            try
            {
                return new Color(
                    Mathf.Clamp01(float.Parse(r, CultureInfo.InvariantCulture)),
                    Mathf.Clamp01(float.Parse(g, CultureInfo.InvariantCulture)),
                    Mathf.Clamp01(float.Parse(b, CultureInfo.InvariantCulture)),
                    Mathf.Clamp01(float.Parse(a, CultureInfo.InvariantCulture)));
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>重建「可显示行」表（隐藏行不进这张表，于是 IndexAt 自然跳过它们）。</summary>
        private static void RebuildVisible()
        {
            _vis.Clear();
            HashSet<int> set = null;
            bool has = _key.Length > 0 && _hidden.TryGetValue(_key, out set) && set.Count > 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (has && set.Contains(i)) continue;
                _vis.Add(i);
            }
            _metricsKey = "";
        }

        private static bool IsHidden(int i)
        {
            if (i < 0 || _key.Length == 0) return false;
            HashSet<int> set;
            return _hidden.TryGetValue(_key, out set) && set.Contains(i);
        }

        /// <summary>当前时间应该高亮第几行（**跳过被隐藏的行**，没有就是 -1）。</summary>
        private static int IndexAt(float time)
        {
            if (_vis.Count == 0) return -1;
            float t = time - _offset;
            int lo = 0, hi = _vis.Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_lines[_vis[mid]].T <= t) { ans = _vis[mid]; lo = mid + 1; }
                else { hi = mid - 1; }
            }
            return ans;
        }

        /// <summary>同上，但**不跳过隐藏行**。</summary>
        private static int RawIndexAt(float time)
        {
            if (_lines.Count == 0) return -1;
            float t = time - _offset;
            int lo = 0, hi = _lines.Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (_lines[mid].T <= t) { ans = mid; lo = mid + 1; }
                else { hi = mid - 1; }
            }
            return ans;
        }

        /// <summary>这一句是不是「常驻」（不做间奏自动收起）。</summary>
        private static bool IsKept(int i)
        {
            if (i < 0 || _key.Length == 0) return false;
            HashSet<int> set;
            return _keep.TryGetValue(_key, out set) && set.Contains(i);
        }

        /// <summary>切换「本句常驻」。</summary>
        private static void ToggleKeep(int i)
        {
            if (i < 0 || i >= _lines.Count || _key.Length == 0) return;
            HashSet<int> set;
            if (!_keep.TryGetValue(_key, out set))
            {
                set = new HashSet<int>();
                _keep[_key] = set;
            }
            if (!set.Remove(i)) set.Add(i);
            if (set.Count == 0) _keep.Remove(_key);
            SaveOffsets();
        }

        /// <summary>隐藏 / 恢复某一行（按谱记住，写进 lyrics_offsets.json）。</summary>
        private static void ToggleHidden(int i)
        {
            if (i < 0 || i >= _lines.Count || _key.Length == 0) return;
            HashSet<int> set;
            if (!_hidden.TryGetValue(_key, out set))
            {
                set = new HashSet<int>();
                _hidden[_key] = set;
            }
            if (!set.Remove(i)) set.Add(i);
            if (set.Count == 0) _hidden.Remove(_key);
            RebuildVisible();
            SaveOffsets();
        }

        // ---------- 样式与尺寸 ----------

        private static void EnsureStyles()
        {
            GUIStyle hud = Main.HudStyle;
            if (hud == null || S == null) return;
            int fs = Mathf.Max(8, S.FontSize);
            int ts = Mathf.Max(6, S.TransFontSize);
            Font f = string.IsNullOrEmpty(S.FontName) ? null : Main.FontByFile(S.FontName);

            if (_mainStyle == null || _mainSize != fs || _customFont != f)
            {
                _mainStyle = new GUIStyle(Main.SmallBoxStyle(hud, fs));
                if (f != null) _mainStyle.font = f;
                _mainStyle.richText = false;
                _mainStyle.alignment = TextAnchor.MiddleCenter;
                _mainSize = fs;
                _metricsKey = "";
                _charWMain.Clear();
            }
            if (_transStyle == null || _transSize != ts || _customFont != f)
            {
                _transStyle = new GUIStyle(Main.SmallBoxStyle(hud, ts));
                if (f != null) _transStyle.font = f;
                _transStyle.richText = false;
                _transStyle.alignment = TextAnchor.MiddleCenter;
                _transSize = ts;
                _metricsKey = "";
                _charWTrans.Clear();
            }
            _customFont = f;
        }

        /// <summary>逐字量一行宽度（字宽按字符缓存）。</summary>
        private static float MeasureLine(string text, GUIStyle st, Dictionary<char, float> cache)
        {
            if (string.IsNullOrEmpty(text) || st == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\n') continue;
                float w;
                if (!cache.TryGetValue(c, out w))
                {
                    w = Hud.Measure(c.ToString(), st).x;
                    cache[c] = w;
                }
                sum += w;
            }
            return sum;
        }

        /// <summary>整首最宽的一行 —— 框宽固定成它，换行时框不会忽宽忽窄。</summary>
        private static void EnsureMetrics()
        {
            string key = _mainSize + "|" + _transSize + "|" + (S.FontName ?? "") + "|" + _lines.Count;
            if (key == _metricsKey) return;
            _metricsKey = key;
            _perfMetrics++;
            float max = 40f;
            for (int i = 0; i < _lines.Count; i++)
            {
                float m = MeasureLine(_lines[i].Text, _mainStyle, _charWMain);
                if (m > max) max = m;
                if (_lines[i].Trans.Length > 0)
                {
                    float t = MeasureLine(_lines[i].Trans, _transStyle, _charWTrans);
                    if (t > max) max = t;
                }
            }
            // max 是参考单位，上限也必须用 Hud.ScreenW；ViewWidth 是设备像素，混用会在 4K / 720p 夹错。
            _maxTextW = Mathf.Min(max, Mathf.Max(200f, Hud.ScreenW - 48f));
        }

        internal static void InvalidateTextMetricsForMeow()
        {
            _metricsKey = "";
            _charWMain.Clear();
            _charWTrans.Clear();
        }

        // ---------- 画框 ----------

        internal static void DrawBox(bool visible)
        {
            float t0 = Time.realtimeSinceStartup;
            try
            {
                DrawBoxCore(visible);
            }
            finally
            {
                _perfBox += (Time.realtimeSinceStartup - t0) * 1000f;
            }
        }

        private static void DrawBoxCore(bool visible)
        {
            if (S == null || Main.HudStyle == null) return;
            bool want = visible && S.Enabled && _lines.Count > 0 && (!S.OnlyInGame || InLevel);

            EnsureStyles();
            if (_mainStyle == null) return;

            float time = SongTime();
            int idx = IndexAt(time);
            _curIndex = idx;
            if (idx < 0 || idx >= _lines.Count) return;

            LrcLine cur = _lines[idx];

            if (string.IsNullOrEmpty((cur.Text ?? "").Trim()) || ShouldHoldOff(idx, time)) return;

            if (!want) return;

            EnsureMetrics();
            bool hasTrans = S.ShowTranslation && cur.Trans.Length > 0;

            float pad = Mathf.Round(Mathf.Max(10f, S.FontSize) * 0.5f);
            float mainH = Hud.LineHeight(_mainStyle);
            float transH = hasTrans ? Hud.LineHeight(_transStyle) : 0f;
            float gap = hasTrans ? Mathf.Round(S.FontSize * 0.18f) : 0f;

            float width = S.W > 0f ? Mathf.Max(40f, S.W) : Mathf.Ceil(_maxTextW + pad * 2f);
            float height = S.H > 0f
                ? Mathf.Max(16f, S.H)
                : Mathf.Ceil(mainH + (hasTrans ? gap + transH : 0f) + pad * 2f);

            float x = S.CenterX ? Mathf.Round((Hud.ViewWidth - width) * 0.5f) : S.X;
            float y = S.Y;
            Rect rect = new Rect(x, y, width, height);

            float nx = x, ny = y;
            Main.HandleDrag(12, rect, ref nx, ref ny);
            if (S.CenterX)
            {
                if (Mathf.Abs(ny - y) > 0.01f)
                {
                    S.Y = ny;
                    Main.RequestSave();
                }
            }
            else if (Mathf.Abs(nx - x) > 0.01f || Mathf.Abs(ny - y) > 0.01f)
            {
                S.X = nx;
                S.Y = ny;
                Main.RequestSave();
            }
            if (!Hud.CanPaint) return;

            if (S.ShowBox)
            {
                Hud.Texture(rect, _boxCache.Get(Hud.Px(width), Hud.Px(height),
                    Hud.Corner(width, height, Main.Conf.GlobalBox.Round),
                    Main.Conf.GlobalBox.Border, Main.Conf.GlobalBox.Fill),
                    Main.Conf.GlobalBox.BgColor);
            }

            float textW = Mathf.Max(1f, width - pad * 2f);
            Rect mainRect = new Rect(rect.x + pad, rect.y + pad, textW, mainH);
            if (S.ShowShadow)
            {
                Hud.Label(new Rect(mainRect.x + 1f, mainRect.y + 1f, textW, mainH), cur.Text, _mainStyle, new Color(0f, 0f, 0f, 0.55f));
            }
            Hud.Label(mainRect, cur.Text, _mainStyle, S.TextColor);

            if (hasTrans)
            {
                Rect transRect = new Rect(rect.x + pad, mainRect.yMax + gap, textW, transH);
                if (S.ShowShadow)
                {
                    Hud.Label(new Rect(transRect.x + 1f, transRect.y + 1f, textW, transH), cur.Trans, _transStyle, new Color(0f, 0f, 0f, 0.45f));
                }
                Hud.Label(transRect, cur.Trans, _transStyle, S.TransColor);
            }
        }

        // ---------- 对齐窗口（自绘，深色圆角面板 + 蓝色强调） ----------

        private static bool _winDragging;
        private static Vector2 _winDragOffset;
        private static bool _sliderDrag;
        private static Font _winFont;
        private static readonly Dictionary<long, Texture2D> _winTex = new Dictionary<long, Texture2D>();

        /// <summary>颜色压成 32 位（RGBA8）。</summary>
        private static uint ColorKey(Color c)
        {
            return ((uint)(byte)(Mathf.Clamp01(c.r) * 255f) << 24)
                 | ((uint)(byte)(Mathf.Clamp01(c.g) * 255f) << 16)
                 | ((uint)(byte)(Mathf.Clamp01(c.b) * 255f) << 8)
                 | (uint)(byte)(Mathf.Clamp01(c.a) * 255f);
        }
        private static readonly Dictionary<string, GUIStyle> _winStyles = new Dictionary<string, GUIStyle>();

        private static readonly Color ColPanel = new Color(0.10f, 0.12f, 0.16f, 0.95f);
        private static readonly Color ColPanel2 = new Color(1f, 1f, 1f, 0.045f);
        private static readonly Color ColBorder = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color ColTitle = new Color(1f, 1f, 1f, 0.97f);
        private static readonly Color ColHeader = new Color(0.72f, 0.83f, 1f, 1f);
        private static readonly Color ColText = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color ColSub = new Color(0.78f, 0.82f, 0.88f, 0.85f);
        private static readonly Color ColBtnBg = new Color(1f, 1f, 1f, 0.12f);
        private static readonly Color ColBtnHi = new Color(1f, 1f, 1f, 0.21f);
        private static readonly Color ColAccent = new Color(0.40f, 0.58f, 1f, 0.55f);
        private static readonly Color ColAccentHi = new Color(0.46f, 0.64f, 1f, 0.75f);
        private static readonly Color ColOn = new Color(0.45f, 0.80f, 0.55f, 0.50f);
        private static readonly Color ColTrack = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color ColLine = new Color(1f, 1f, 1f, 0.07f);

        private const float DesignW = 660f;
        private const float DesignH = 556f;
        private const float RightW = 300f;
        private const float GapW = 12f;
        private const float TotalW = DesignW + GapW + RightW;
        private static float _uiX, _uiY, _uiScale = 1f;

        private static Rect R(Rect local)
        {
            return new Rect(_uiX + local.x * _uiScale, _uiY + local.y * _uiScale,
                            local.width * _uiScale, local.height * _uiScale);
        }

        private static Vector2 MouseLocal()
        {
            Event e = Event.current;
            if (e == null) return new Vector2(-9999f, -9999f);
            return (e.mousePosition - new Vector2(_uiX, _uiY)) / _uiScale;
        }

        internal static void DrawWindow()
        {
            if (!_windowOpen || S == null) return;
            int prevDepth = GUI.depth;
            float _winT0 = Time.realtimeSinceStartup;
            GUI.depth = -100;
            try
            {
                DrawWindowBody();
            }
            finally
            {
                GUI.depth = prevDepth;
                float ms = (Time.realtimeSinceStartup - _winT0) * 1000f;
                _perfWin += ms;
                if (ms > 6f && Time.realtimeSinceStartup - _winSlowLog > 3f)
                {
                    _winSlowLog = Time.realtimeSinceStartup;
                    Main.Log("[lyrics] window draw " + ms.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
                }
            }
        }

        private static void DrawWindowBody()
        {
            EnsureWindowFont();
            EnsureClip();

            float scale = Mathf.Clamp(S.WindowScale <= 0f ? 1f : S.WindowScale, 0.6f, 2f);
            float pw = TotalW * scale;
            float ph = DesignH * scale;

            // ---- 标题栏拖动（用局部坐标判定） ----
            Event e = Event.current;
            bool onClose = false;
            if (e != null)
            {
                // Esc closes the window as well.
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                {
                    CloseWindow();
                    e.Use();
                    return;
                }
                Vector2 ml = (e.mousePosition - new Vector2(_winX, _winY)) / scale;
                onClose = ml.x >= DesignW - 34f && ml.x <= DesignW - 6f && ml.y >= 6f && ml.y <= 34f;
                if (onClose && e.type == EventType.MouseDown && e.button == 0)
                {
                    CloseWindow();
                    e.Use();
                    return;
                }
                bool onTitle = !onClose && ml.x >= 0f && ml.y >= 0f && ml.x <= TotalW && ml.y <= 34f;
                if (e.type == EventType.MouseDown && e.button == 0 && onTitle)
                {
                    _winDragging = true;
                    _winDragOffset = e.mousePosition - new Vector2(_winX, _winY);
                    e.Use();
                }
                else if (_winDragging && e.type == EventType.MouseDrag)
                {
                    float maxX = Mathf.Max(120f, Screen.width - 120f);
                    float maxY = Mathf.Max(120f, Screen.height - 80f);
                    _winX = Mathf.Clamp(e.mousePosition.x - _winDragOffset.x, 120f - pw, maxX);
                    _winY = Mathf.Clamp(e.mousePosition.y - _winDragOffset.y, 0f, maxY);
                    e.Use();
                }
                else if (_winDragging && e.type == EventType.MouseUp)
                {
                    _winDragging = false;
                }
            }

            _uiX = _winX;
            _uiY = _winY;
            _uiScale = scale;

            float designH = DesignH;
            Panel(new Rect(0f, 0f, DesignW, designH), ColPanel, ColBorder, 10);
            Panel(new Rect(DesignW + GapW, 0f, RightW, designH), ColPanel, ColBorder, 10);

            float x = 20f;
            float w = DesignW - 40f;
            float y = 14f;

            Text(new Rect(x, y, w - 220f, 24f), Main.Tr("Lyrics alignment", "歌词对齐"), 18, ColTitle, TextAnchor.MiddleLeft, true);
            Text(new Rect(DesignW - 226f, y, 176f, 24f), Main.Tr("Shift + F6 to toggle", "Shift + F6 开关"), 12, ColSub, TextAnchor.MiddleRight);
            Fill(new Rect(DesignW - 34f, 6f, 28f, 28f), onClose ? ColLine : ColBorder, 8);
            Text(new Rect(DesignW - 34f, 6f, 28f, 28f), "×", 20, ColTitle, TextAnchor.MiddleCenter, true);
            y += 30f;
            Fill(new Rect(1f, y, DesignW - 2f, 1f), ColLine, 0);
            y += 14f;

            // ---- 曲目 / 歌词来源 ----
            string title2 = "";
            string sName, sArtist;
            if (Main.TryGetSongInfo(out sName, out sArtist))
            {
                title2 = string.IsNullOrEmpty(sArtist) ? sName : sArtist + " - " + sName;
            }
            if (title2.Length > 0)
            {
                Text(new Rect(x, y, w, 24f), title2, 16, ColText, TextAnchor.MiddleLeft, true);
                y += 26f;
            }

            string src = _lrcPath.Length > 0
                ? Path.GetFileName(_lrcPath) + (_transPath.Length > 0 ? "   +   " + Path.GetFileName(_transPath) : "")
                : Main.Tr("No .lrc found", "未找到 .lrc");
            Text(new Rect(x, y, w, 16f), src, 12, ColSub, TextAnchor.MiddleLeft);
            y += 17f;
            if (_status.Length > 0)
            {
                Text(new Rect(x, y, w, 16f), _status, 12, ColSub, TextAnchor.MiddleLeft);
                y += 17f;
            }

            y += 8f;
            Text(new Rect(x, y, w, 15f), Main.Tr("Preview", "预览"), 12, ColHeader, TextAnchor.MiddleLeft);
            y += 18f;

            // ---- 播放 ----
            bool playing = _preview != null && _preview.isPlaying;
            if (Btn(new Rect(x, y, 92f, 32f), playing ? Main.Tr("Pause", "暂停") : Main.Tr("Play", "播放"), false)) TogglePlay();
            if (Btn(new Rect(x + 100f, y, 112f, 32f), Main.Tr("Back to this line", "回到本句"), false)) SeekToCurrentLine();
            float clk = ClockTime();
            string timeTxt = _clip != null
                ? TimeText(clk) + "  /  " + TimeText(_clip.length)
                : (_clipReq != null ? Main.Tr("Loading preview audio…", "预览音频加载中…") : Main.Tr("Preview not ready", "预览未就绪"));
            Text(new Rect(x + 224f, y, w - 224f, 32f), timeTxt, 13, ColSub, TextAnchor.MiddleRight);
            y += 38f;

            // ---- 速率 ----
            Text(new Rect(x, y, 40f, 28f), Main.Tr("Rate", "速率"), 12, ColSub, TextAnchor.MiddleLeft);
            float bx = x + 44f;
            RateBtn(new Rect(bx, y, 64f, 28f), "1x", 1f); bx += 70f;
            RateBtn(new Rect(bx, y, 64f, 28f), "0.75", 0.75f); bx += 70f;
            RateBtn(new Rect(bx, y, 64f, 28f), "0.5", 0.5f); bx += 70f;
            RateBtn(new Rect(bx, y, 64f, 28f), "0.25", 0.25f);
            y += 35f;

            if (_clipError.Length > 0)
            {
                Text(new Rect(x, y, w, 16f), Main.Tr("Preview failed to load: ", "预览加载失败：") + _clipError, 12, new Color(1f, 0.55f, 0.5f, 0.9f), TextAnchor.MiddleLeft);
                y += 16f;
            }

            // ---- 三行歌词 ----
            Rect list = new Rect(x, y, w, 126f);
            Panel(list, ColPanel2, ColLine, 6);
            int idx = RawIndexAt(clk);
            bool curHidden = IsHidden(idx);
            Text(new Rect(list.x + 14f, list.y + 12f, list.width - 28f, 26f), LineText(idx - 1, true), 12,
                new Color(0.72f, 0.76f, 0.82f, 0.55f), TextAnchor.MiddleLeft);
            Text(new Rect(list.x + 14f, list.y + 46f, list.width - 178f, 34f), LineText(idx, false), 17,
                curHidden ? new Color(0.60f, 0.62f, 0.66f, 0.8f) : new Color(1f, 0.87f, 0.55f, 1f),
                TextAnchor.MiddleLeft, true);
            Text(new Rect(list.x + 14f, list.y + 86f, list.width - 28f, 26f), LineText(idx + 1, true), 12,
                new Color(0.72f, 0.76f, 0.82f, 0.55f), TextAnchor.MiddleLeft);
            if (idx >= 0)
            {
                bool kept = IsKept(idx);
                if (Btn(new Rect(list.xMax - 160f, list.y + 50f, 72f, 26f), curHidden ? Main.Tr("Restore", "恢复") : Main.Tr("Hide", "隐藏"), false))
                {
                    ToggleHidden(idx);
                }
                if (Btn(new Rect(list.xMax - 82f, list.y + 50f, 72f, 26f), kept ? Main.Tr("Pinned", "常驻中") : Main.Tr("Pin", "常驻"), kept))
                {
                    ToggleKeep(idx);
                }
                string hint = curHidden ? Main.Tr("Don't show this line in game", "游戏里不显示这一句") : (kept ? Main.Tr("Don't auto-hide this line", "这句不做间奏收起") : "");
                if (hint.Length > 0)
                {
                    Text(new Rect(list.xMax - 160f, list.y + 80f, 150f, 16f), hint, 10,
                        new Color(0.95f, 0.68f, 0.55f, 0.95f), TextAnchor.MiddleRight);
                }
            }
            y += 132f;

            // ---- 音乐轴（可拖动定位）+ 歌词行标记 ----
            Text(new Rect(x, y, 200f, 15f), Main.Tr("Audio timeline (drag to seek)", "音乐轴（拖动定位）"), 12, ColHeader, TextAnchor.MiddleLeft);
            float gnow = GameSongTime();
            string clocks = _clip != null
                ? Main.Tr("Game ", "游戏 ") + TimeText(gnow) + Main.Tr("   ·   Preview ", "   ·   预览 ") + TimeText(clk)
                : TimeText(clk);
            bool drift = _clip != null && _preview != null && _preview.isPlaying
                         && Mathf.Abs(clk - gnow) > 0.6f;
            Text(new Rect(x + w - 300f, y, 300f, 15f), clocks, 12,
                 drift ? new Color(1f, 0.72f, 0.45f, 0.95f) : ColSub, TextAnchor.MiddleRight);
            y += 17f;
            Timeline(new Rect(x, y, w, 20f), clk);
            y += 30f;

            // ---- 偏移 ----
            Text(new Rect(x, y, w - 130f, 16f), Main.Tr("Offset", "偏移"), 12, ColHeader, TextAnchor.MiddleLeft);
            Text(new Rect(x + w - 130f, y, 130f, 16f),
                _offset.ToString("+0.00;-0.00", CultureInfo.InvariantCulture) + " s", 14,
                new Color(1f, 0.87f, 0.55f, 1f), TextAnchor.MiddleRight, true);
            y += 19f;
            float newOffset = Slider(new Rect(x, y, w, 20f), _offset, -5f, 5f);
            if (Mathf.Abs(newOffset - _offset) > 0.0005f) _offset = Mathf.Round(newOffset * 100f) / 100f;
            y += 30f;

            float nw = (w - 4f * 8f) / 5f;
            if (Btn(new Rect(x, y, nw, 30f), "-0.10", false)) NudgeBy(-0.10f);
            if (Btn(new Rect(x + (nw + 8f), y, nw, 30f), "-0.05", false)) NudgeBy(-0.05f);
            if (Btn(new Rect(x + (nw + 8f) * 2f, y, nw, 30f), Main.Tr("Reset", "归零"), false)) _offset = 0f;
            if (Btn(new Rect(x + (nw + 8f) * 3f, y, nw, 30f), "+0.05", false)) NudgeBy(0.05f);
            if (Btn(new Rect(x + (nw + 8f) * 4f, y, nw, 30f), "+0.10", false)) NudgeBy(0.10f);
            y += 38f;

            // ---- 底部 ----
            if (Btn(new Rect(DesignW - 120f, y, 100f, 32f), Main.Tr("Close", "关闭"), false)) CloseWindow();
            if (Btn(new Rect(DesignW - 290f, y, 160f, 32f), Main.Tr("Save the offset for this chart", "保存这张谱的偏移"), true))
            {
                SetOffset(_key, _offset);
            }
            if (Btn(new Rect(DesignW - 392f, y, 92f, 32f), Main.Tr("Search lyrics", "搜索歌词"), false)) StartManualSearch(0);

            DrawSearchPanel(DesignW + GapW);

            Event ev = Event.current;
            if (ev != null && (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp
                               || ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel))
            {
                Vector2 lm = (ev.mousePosition - new Vector2(_uiX, _uiY)) / _uiScale;
                if (lm.x >= 0f && lm.y >= 0f && lm.x <= TotalW && lm.y <= designH) ev.Use();
            }
        }

        /// <summary>右栏：搜索渠道 / 查询词 / 一页 10 条 / 上一页·下一页。</summary>
        private static void DrawSearchPanel(float ox)
        {
            float x = ox + 16f;
            float w = RightW - 32f;
            float y = 14f;

            Text(new Rect(x, y, w, 24f), Main.Tr("Search lyrics", "搜索歌词"), 16, ColTitle, TextAnchor.MiddleLeft, true);
            y += 28f;

            Text(new Rect(x, y, w, 14f), Main.Tr("Source", "渠道"), 11, ColHeader, TextAnchor.MiddleLeft);
            y += 16f;
            float half = (w - 8f) * 0.5f;
            if (SrcBtn(new Rect(x, y, half, 26f), Main.Tr("NetEase", "网易云"), 0)) StartManualSearch(0);
            if (SrcBtn(new Rect(x + half + 8f, y, half, 26f), "LRCLIB", 1)) StartManualSearch(0);
            y += 34f;

            string q = _lastQuery;
            string qsrc = _lastQuerySource;
            if (q.Length == 0)
            {
                string sName, sArtist;
                if (TryGetQuery(out sName, out sArtist)) { q = CleanQuery(sName); qsrc = _querySource; }
            }
                Text(new Rect(x, y, w, 14f),
                     Main.Tr("Search", "查询") + (qsrc.Length > 0 ? Main.Tr(" (", "（") + qsrc + Main.Tr(")", "）") : "")
                     + Main.Tr(": ", "：") + (q.Length > 0 ? q : Main.Tr("(no song name and no usable file name)", "（没有曲名，也没有能用的文件名）")), 11,
                     q.Length > 0 ? ColSub : new Color(1f, 0.6f, 0.55f, 0.9f), TextAnchor.MiddleLeft);
            y += 16f;

            if (Btn(new Rect(x, y, w, 28f), _lrcReq != null ? Main.Tr("Searching…", "搜索中…") : Main.Tr("Search (first page)", "搜索（第一页）"), false) && _lrcReq == null)
            {
                StartManualSearch(0);
            }
            y += 34f;

            Text(new Rect(x, y, w, 16f),
                 _cands.Count > 0 ? PageLabel() : Main.Tr("Hit Search above: by song name / TUF / file name", "点上面搜索：按曲名 / TUF / 文件名去查"),
                 11, ColSub, TextAnchor.MiddleLeft);
            y += 18f;

            for (int i = 0; i < _cands.Count; i++)
            {
                Rect row = new Rect(x, y, w, 32f);
                if (row.Contains(MouseLocal())) Fill(row, ColBtnHi, 4);
                if (GUI.Button(R(row), GUIContent.none, GUIStyle.none)) ApplyCand(i);

                Cand c = _cands[i];
                int no = _page * PageSize + i + 1;
                Text(new Rect(row.x + 8f, row.y + 2f, row.width - 16f, 18f), no + ". " + c.Track, 12,
                     c.Instrumental ? new Color(0.95f, 0.72f, 0.5f, 0.95f) : ColText, TextAnchor.MiddleLeft);

                string sub = (string.IsNullOrEmpty(c.Artist) ? "—" : c.Artist)
                             + (c.Dur > 1.0 ? "   " + TimeText((float)c.Dur) : "")
                             + (c.Instrumental ? Main.Tr("   [Instrumental]", "   [纯音乐]") : "")
                             + (c.Source == 1 ? Main.Tr("   · NetEase", "   · 网易云") : "   · LRCLIB");
                Text(new Rect(row.x + 20f, row.y + 17f, row.width - 28f, 14f), sub, 10, ColSub, TextAnchor.MiddleLeft);
                y += 34f;
            }

            float py = DesignH - 44f;
            if (Btn(new Rect(x, py, 84f, 30f), "上一页", false) && _page > 0) StartManualSearch(_page - 1);
            if (Btn(new Rect(x + 92f, py, 84f, 30f), "下一页", false) && _hasNext) StartManualSearch(_page + 1);
        }

        private static bool SrcBtn(Rect r, string label, int source)
        {
            bool on = SearchSource() == source;
            bool hover = r.Contains(MouseLocal());
            Fill(r, on ? ColOn : (hover ? ColBtnHi : ColBtnBg), 5);
            bool clicked = GUI.Button(R(r), GUIContent.none, GUIStyle.none);
            Text(r, label, 11, on ? Color.white : ColText, TextAnchor.MiddleCenter, false);
            if (clicked) _searchSource = source;
            return clicked;
        }

        // ---------- 自绘控件（局部坐标 = 设计画布，画的时候乘 _uiScale） ----------

        private static void EnsureWindowFont()
        {
            Font f = Main.HudStyle != null ? Main.HudStyle.font : null;
            if (f == _winFont) return;
            _winFont = f;
            _winStyles.Clear();
            _lastStyle = null;
        }

        private static GUIStyle WinStyle(int size, Color color, TextAnchor align, bool bold)
        {
            if (_lastStyle != null && size == _lastSize && bold == _lastBold
                && align == _lastAlign && color == _lastColor)
            {
                return _lastStyle;
            }
            string key = size + "|" + ColorUtility.ToHtmlStringRGBA(color) + "|" + (int)align + "|" + (bold ? 1 : 0);
            GUIStyle st;
            if (_winStyles.TryGetValue(key, out st) && st != null) return st;
            st = new GUIStyle(GUI.skin.label);
            if (_winFont != null) st.font = _winFont;
            st.fontSize = Mathf.Max(6, size);
            st.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            st.alignment = align;
            st.wordWrap = false;
            st.clipping = TextClipping.Clip;
            st.richText = false;
            st.padding = new RectOffset(0, 0, 0, 0);
            st.margin = new RectOffset(0, 0, 0, 0);
            st.normal.textColor = color;
            _winStyles[key] = st;
            _lastStyle = st;
            _lastSize = size;
            _lastColor = color;
            _lastAlign = align;
            _lastBold = bold;
            return st;
        }

        private static float _winSlowLog = -10f;

        // ---------- 性能采样 ----------
        private static float _perfStart = -1f;
        private static int _perfFrames;
        private static float _perfTick, _perfBox, _perfWin;
        private static int _perfMetrics;
        private static float _perfLastLog = -10f;

        /// <summary>每秒结算一次：帧时间超过 40ms（<25fps）才记一条，把 tick / box / window 三段耗时 和度量次数一起打出来。</summary>
        private static void PerfSample()
        {
            float now = Time.realtimeSinceStartup;
            if (_perfStart < 0f) _perfStart = now;
            _perfFrames++;
            float el = now - _perfStart;
            if (el < 1f) return;

            float frameMs = el * 1000f / Mathf.Max(1, _perfFrames);
            bool on = S != null && S.Enabled;
            if (on && frameMs > 40f && now - _perfLastLog > 4f)
            {
                _perfLastLog = now;
                int n = Mathf.Max(1, _perfFrames);
                Main.Log("[lyrics] fps=" + (1000f / frameMs).ToString("0.0", CultureInfo.InvariantCulture)
                    + " frame=" + frameMs.ToString("0.0", CultureInfo.InvariantCulture)
                    + " tick=" + (_perfTick / n).ToString("0.00", CultureInfo.InvariantCulture)
                    + " box=" + (_perfBox / n).ToString("0.00", CultureInfo.InvariantCulture)
                    + " win=" + (_perfWin / n).ToString("0.00", CultureInfo.InvariantCulture)
                    + " metrics=" + ((float)_perfMetrics / n).ToString("0.00", CultureInfo.InvariantCulture)
                    + " lines=" + _lines.Count
                    + " song=" + GameSongTime().ToString("0.00", CultureInfo.InvariantCulture)
                    + " prev=" + (_preview != null && _preview.clip != null
                        ? _preview.time.ToString("0.00", CultureInfo.InvariantCulture) : "-")
                    + " off=" + _offset.ToString("0.00", CultureInfo.InvariantCulture)
                    + " fs=" + (S != null ? S.FontSize : 0)
                    + " font=" + (S != null && !string.IsNullOrEmpty(S.FontName) ? S.FontName : "global")
                    + " backend=" + (Main.Conf != null ? Main.Conf.UiBackend.ToString() : "?")
                    + " scale=" + Hud.Scale.ToString("0.00", CultureInfo.InvariantCulture));
            }
            _perfStart = now;
            _perfFrames = 0;
            _perfTick = _perfBox = _perfWin = 0f;
            _perfMetrics = 0;
        }
        private static GUIStyle _lastStyle;
        private static int _lastSize = -1;
        private static Color _lastColor;
        private static TextAnchor _lastAlign;
        private static bool _lastBold;

        private static void Text(Rect local, string t, int size, Color c, TextAnchor align, bool bold = false)
        {
            if (string.IsNullOrEmpty(t)) return;
            if (!Painting) return;
            GUI.Label(R(local), Meow.Apply(t, false), WinStyle(Mathf.RoundToInt(size * _uiScale), c, align, bold));
        }

        /// <summary>只在 Repaint 那一趟真正落笔。</summary>
        private static bool Painting
        {
            get { return Event.current == null || Event.current.type == EventType.Repaint; }
        }

        /// <summary>圆角矩形（纹理按尺寸+颜色缓存）。</summary>
        private static void Fill(Rect local, Color color, int radius)
        {
            if (!Painting) return;
            Rect r = R(local);
            int pw = Mathf.Max(1, Mathf.RoundToInt(r.width));
            int ph = Mathf.Max(1, Mathf.RoundToInt(r.height));
            if (pw > 1600 || ph > 1100) return;
            int rad = Mathf.Max(0, Mathf.RoundToInt(radius * _uiScale));
            long key = ((long)(pw & 0xFFF) << 49) | ((long)(ph & 0xFFF) << 37)
                       | ((long)(rad & 0x1F) << 32) | ColorKey(color);
            Texture2D tex;
            if (!_winTex.TryGetValue(key, out tex) || tex == null)
            {
                tex = BuildRoundTex(pw, ph, rad, color);
                // 纹理是原生对象 + HideAndDontSave，清字典前要手动 Destroy。
                if (_winTex.Count > 128)
                {
                    foreach (Texture2D old in _winTex.Values)
                    {
                        if (old != null) UnityEngine.Object.Destroy(old);
                    }
                    _winTex.Clear();
                }
                _winTex[key] = tex;
            }
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
        }

        private static Texture2D _whiteTex;

        /// <summary>纯色矩形（1x1 纹理 + GUI.color）。</summary>
        private static void Solid(Rect local, Color color)
        {
            if (!Painting) return;
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _whiteTex.hideFlags = HideFlags.HideAndDontSave;
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(R(local), _whiteTex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        private static Texture2D BuildRoundTex(int w, int h, int radius, Color color)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            Color[] px = new Color[w * h];
            float cx = w * 0.5f, cy = h * 0.5f;
            float rr = Mathf.Min(radius, Mathf.Min(w, h) * 0.5f);
            float halfW = cx - rr, halfH = cy - rr;
            for (int yy = 0; yy < h; yy++)
            {
                for (int xx = 0; xx < w; xx++)
                {
                    float dx = Mathf.Max(Mathf.Abs(xx + 0.5f - cx) - halfW, 0f);
                    float dy = Mathf.Max(Mathf.Abs(yy + 0.5f - cy) - halfH, 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) - rr;
                    float a = Mathf.Clamp01(0.5f - d);
                    px[yy * w + xx] = new Color(color.r, color.g, color.b, color.a * a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>带 1px 边框的面板：先画边框色大一圈，再画填充。</summary>
        private static void Panel(Rect local, Color fill, Color border, int radius)
        {
            Fill(local, border, radius);
            float inset = 1f;
            Fill(new Rect(local.x + inset, local.y + inset,
                          Mathf.Max(1f, local.width - inset * 2f), Mathf.Max(1f, local.height - inset * 2f)),
                 fill, Mathf.Max(1, radius - 1));
        }

        private static bool Btn(Rect local, string label, bool accent)
        {
            bool hover = local.Contains(MouseLocal());
            Fill(local, accent ? (hover ? ColAccentHi : ColAccent) : (hover ? ColBtnHi : ColBtnBg), 5);
            bool clicked = GUI.Button(R(local), GUIContent.none, GUIStyle.none);
            Text(local, label, 12, accent ? Color.white : ColText, TextAnchor.MiddleCenter, false);
            return clicked;
        }

        private static void RateBtn(Rect local, string label, float rate)
        {
            bool on = Mathf.Abs(_rate - rate) < 0.001f;
            bool hover = local.Contains(MouseLocal());
            Fill(local, on ? ColOn : (hover ? ColBtnHi : ColBtnBg), 5);
            if (GUI.Button(R(local), GUIContent.none, GUIStyle.none))
            {
                _rate = rate;
                if (_preview != null) _preview.pitch = rate;
            }
            Text(local, label, 12, on ? Color.white : ColText, TextAnchor.MiddleCenter, false);
        }

        private static float Slider(Rect local, float v, float min, float max)
        {
            float t = Mathf.Clamp01((v - min) / (max - min));
            float ty = local.y + local.height * 0.5f;
            Solid(new Rect(local.x, ty - 2f, local.width, 4f), ColTrack);
            if (local.width * t > 1f) Solid(new Rect(local.x, ty - 2f, local.width * t, 4f), new Color(0.45f, 0.63f, 1f, 0.9f));
            float kx = local.x + local.width * t;
            Fill(new Rect(kx - 6f, ty - 6f, 12f, 12f), new Color(1f, 1f, 1f, 0.96f), 6);

            Event e = Event.current;
            if (e == null) return v;
            Vector2 m = MouseLocal();
            if (e.type == EventType.MouseDown && e.button == 0 && local.Contains(m))
            {
                _sliderDrag = true;
                e.Use();
            }
            if (_sliderDrag && e.button == 0 && (e.type == EventType.MouseDrag || e.type == EventType.MouseDown))
            {
                float nt = Mathf.Clamp01((m.x - local.x) / local.width);
                v = Mathf.Lerp(min, max, nt);
                e.Use();
            }
            if (e.type == EventType.MouseUp) _sliderDrag = false;
            return v;
        }

        private static bool _timelineDrag;

        /// <summary>音乐轴：一根可拖动的进度条，上面把每一行歌词的位置画成小竖线（已加上偏移）。</summary>
        private static void Timeline(Rect local, float cur)
        {
            float dur = _clip != null ? _clip.length : 0f;
            if (dur <= 0f)
            {
                dur = _lines.Count > 0 ? _lines[_lines.Count - 1].T + 20f : 60f;
            }
            if (dur <= 0.01f) dur = 60f;

            Fill(local, ColPanel2, 4);

            Rect bar = R(local);
            int pw = Mathf.Max(1, Mathf.RoundToInt(bar.width));
            int ph = Mathf.Max(1, Mathf.RoundToInt(bar.height));
            EnsureTimelineTex(pw, ph, dur);
            if (_tlTex != null)
            {
                Color oc = GUI.color;
                GUI.color = Color.white;
                GUI.DrawTexture(bar, _tlTex, ScaleMode.StretchToFill, true);
                GUI.color = oc;
            }

            float t = Mathf.Clamp01(cur / dur);
            float cx = local.x + local.width * t;
            Solid(new Rect(cx - 0.75f, local.y - 3f, 1.5f, local.height + 6f), new Color(1f, 1f, 1f, 0.92f));

            Event e = Event.current;
            if (e == null) return;
            Vector2 m = MouseLocal();
            Rect hit = new Rect(local.x, local.y - 5f, local.width, local.height + 10f);
            if (e.type == EventType.MouseDown && e.button == 0 && hit.Contains(m))
            {
                _timelineDrag = true;
                e.Use();
            }
            if (_timelineDrag && e.button == 0 && (e.type == EventType.MouseDrag || e.type == EventType.MouseDown))
            {
                float nt = Mathf.Clamp01((m.x - local.x) / local.width);
                if (_preview != null && _clip != null) SeekPreview(nt * dur);
                e.Use();
            }
            if (e.type == EventType.MouseUp) _timelineDrag = false;
        }

        private static Texture2D _tlTex;
        private static int _tlSig;
        private static float _tlDur = -1f;

        /// <summary>把「每行歌词在轴上的位置」烘成一张纹理，参数不变就不重建。</summary>
        private static void EnsureTimelineTex(int w, int h, float dur)
        {
            if (w <= 0 || h <= 0 || w > 2048 || h > 256) return;
            int sig = _lines.Count * 31 + _vis.Count * 17 + Mathf.RoundToInt(_offset * 100f) * 7 + (w << 8) + h;
            if (_tlTex != null && _tlSig == sig && Mathf.Abs(_tlDur - dur) < 0.001f) return;
            _tlSig = sig;
            _tlDur = dur;

            if (_tlTex != null)
            {
                UnityEngine.Object.Destroy(_tlTex);
                _tlTex = null;
            }
            _tlTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            _tlTex.hideFlags = HideFlags.HideAndDontSave;
            _tlTex.filterMode = FilterMode.Point;
            _tlTex.wrapMode = TextureWrapMode.Clamp;

            Color32[] px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 0);
            Color32 normal = new Color32(255, 222, 140, 110);
            Color32 hidden = new Color32(255, 120, 110, 95);
            for (int i = 0; i < _lines.Count; i++)
            {
                float p = (_lines[i].T + _offset) / dur;
                if (p < 0f || p > 1f) continue;
                int mx = Mathf.Clamp(Mathf.RoundToInt(p * (w - 1)), 0, w - 1);
                Color32 c = IsHidden(i) ? hidden : normal;
                for (int yy = 2; yy < h - 2; yy++) px[yy * w + mx] = c;
            }
            _tlTex.SetPixels32(px);
            _tlTex.Apply();
        }

        private static void NudgeBy(float delta)
        {
            _offset = Mathf.Round((_offset + delta) * 100f) / 100f;
        }

        private static string LineText(int i, bool dim)
        {
            if (_lines.Count == 0) return "—";
            if (i < 0 || i >= _lines.Count) return "—";
            LrcLine l = _lines[i];
            string t = (l.Text ?? "").Trim();
            if (t.Length == 0) t = Main.Tr("(instrumental / blank line)", "（间奏 / 空行）");
            else if (l.Trans.Length > 0 && S.ShowTranslation) t += "  /  " + l.Trans;
            if (dim) t = "(" + TimeText(l.T) + ")  " + t;
            return t;
        }

        private static string TimeText(float t)
        {
            if (t < 0f) t = 0f;
            int m = (int)(t / 60f);
            float s = t - m * 60f;
            return m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00.00", CultureInfo.InvariantCulture);
        }

        // ---------- 预览播放器 ----------

        private static AudioSource Preview
        {
            get
            {
                if (_preview == null)
                {
                    GameObject go = new GameObject("InfoHudLyricsPreview");
                    go.hideFlags = HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _preview = go.AddComponent<AudioSource>();
                    _preview.playOnAwake = false;
                    _preview.ignoreListenerPause = true;
                    _preview.loop = false;
                    _preview.volume = 0.9f;
                    _preview.pitch = _rate;
                }
                return _preview;
            }
        }

        /// <summary>窗口打开时才加载预览音频（不打开就不碰磁盘、不建 AudioSource）。</summary>
        private static void EnsureClip()
        {
            if (!_windowOpen) return;
            if (_audioPath.Length == 0) return;
            if (_clip != null && _clipPath == _audioPath) return;
            if (_clipReq != null) return;
            if (_clipError.Length > 0 && _clipPath == _audioPath) return;
            StartLoadClip(_audioPath);
        }

        private static void StartLoadClip(string path)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                AudioType type = AudioType.MPEG;
                if (ext == ".ogg") type = AudioType.OGGVORBIS;
                else if (ext == ".wav") type = AudioType.WAV;
                _clipPath = path;
                _clipError = "";
                _clipRequestedAt = Time.realtimeSinceStartup;
                _clipReq = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
                _clipReq.SendWebRequest();
            }
            catch (Exception e)
            {
                _clipError = e.Message;
            }
        }

        private static void PollClipRequest()
        {
            if (_clipReq == null) return;
            if (!_clipReq.isDone) return;
            UnityWebRequest req = _clipReq;
            _clipReq = null;
            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    _clipError = req.error ?? "load failed";
                    req.Dispose();
                    return;
                }
                AudioClip clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null)
                {
                    _clipError = "decoded to null";
                    req.Dispose();
                    return;
                }
                _clip = clip;
                Preview.clip = clip;
                Preview.pitch = _rate;
            if (_windowOpen) SeekPreview(GameSongTime());
                req.Dispose();
            }
            catch (Exception e)
            {
                _clipError = e.Message;
                try { req.Dispose(); } catch { }
            }
        }

        /// <summary>把预览定位到指定的音频位置（没加载好就记下来，等 Play 之后再补）。</summary>
        private static void SeekPreview(float t)
        {
            if (_preview == null || _preview.clip == null)
            {
                _seekTo = Mathf.Max(0f, t);
                return;
            }
            _seekTo = -1f;
            try { _preview.time = Mathf.Clamp(t, 0f, Mathf.Max(0f, _preview.clip.length - 0.1f)); } catch { }
        }

        private static void TogglePlay()
        {
            EnsureClip();
            if (_preview == null || _preview.clip == null) return;
            if (_preview.isPlaying)
            {
                _preview.Pause();
            }
            else
            {
                _preview.pitch = _rate;
                _preview.Play();
                if (_seekTo >= 0f)
                {
                    try { _preview.time = Mathf.Clamp(_seekTo, 0f, Mathf.Max(0f, _preview.clip.length - 0.1f)); } catch { }
                    _seekTo = -1f;
                }
            }
        }

        private static void SeekToCurrentLine()
        {
            EnsureClip();
            if (_preview == null || _preview.clip == null) return;
            int idx = RawIndexAt(ClockTime());
            if (idx < 0) idx = 0;
            if (idx >= _lines.Count) idx = _lines.Count - 1;
            SeekPreview(_lines[idx].T + _offset - 0.4f);
        }

        // ---------- 设置页 ----------

        /// <summary>歌词来源按钮。</summary>
        private static void SourceButton(string text, int source, float width)
        {
            if (S == null) return;
            bool on = S.Source == source;
            Color old = GUI.backgroundColor;
            if (on) GUI.backgroundColor = new Color(0.45f, 0.8f, 0.55f);
            if (Main.UiRowButton(text, width)) S.Source = source;
            GUI.backgroundColor = old;
        }

        internal static void DrawSettings()
        {
            if (S == null) return;

            S.Enabled = GUILayout.Toggle(S.Enabled, " " + Main.Tr("Enable lyrics box", "启用歌词框"), Main.UiToggle);
            if (!S.Enabled)
            {
                if (GUILayout.Button(Main.Tr("Open the alignment window (Shift+F6)", "打开歌词对齐窗口（Shift+F6）"), Main.UiButton))
                {
                    OpenWindow();
                }
                return;
            }


            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Open the alignment window (Shift+F6)", "打开歌词对齐窗口（Shift+F6）"), 220f))
            {
                OpenWindow();
            }
            if (Main.UiRowButton(Main.Tr("Reload", "重新加载"), 80f))
            {
                _key = "";
            }
            Main.EndUiRow();

            GUILayout.Label(Main.Tr("Alignment window size", "对齐窗口大小") + ": "
                            + Mathf.RoundToInt(S.WindowScale * 100f) + "%", Main.UiLabel);
            S.WindowScale = Mathf.Round(GUILayout.HorizontalSlider(S.WindowScale, 0.6f, 2f) * 20f) / 20f;

            string src = _lrcPath.Length > 0
                ? Path.GetFileName(_lrcPath) + (_transPath.Length > 0 ? "  +  " + Path.GetFileName(_transPath) : "")
                : Main.Tr("no .lrc found", "没找到 .lrc");
            GUILayout.Label(Main.Tr("Current: ", "当前：") + src + (_status.Length > 0 ? "   [" + _status + "]" : ""), Main.UiLabel);

            S.FetchOnline = GUILayout.Toggle(S.FetchOnline, " " + Main.Tr("Look up lyrics online when there is no .lrc", "本地没有 .lrc 时联网取词"), Main.UiToggle);
            if (S.FetchOnline)
            {
                GUILayout.Label(Main.Tr("Lyric source", "歌词来源"), Main.UiLabel);
                Main.BeginUiRow();
                SourceButton(Main.Tr("Auto (NetEase first)", "自动（网易云优先）"), 0, 260f);
                Main.EndUiRow();
                Main.BeginUiRow();
                SourceButton("LRCLIB", 1, 110f);
                SourceButton(Main.Tr("NetEase", "网易云"), 2, 180f);
                Main.EndUiRow();
            }
            S.OnlyInGame = GUILayout.Toggle(S.OnlyInGame, " " + Main.Tr("Only show inside a level", "只在游玩关卡时显示"), Main.UiToggle);
            S.ShowBox = GUILayout.Toggle(S.ShowBox, " " + Main.Tr("Draw the box (off = text only)", "画框（关掉 = 只显示文字）"), Main.UiToggle);
            S.CenterX = GUILayout.Toggle(S.CenterX, " " + Main.Tr("Center horizontally (only Y can be dragged)", "水平居中（只能上下拖）"), Main.UiToggle);
            S.ShowShadow = GUILayout.Toggle(S.ShowShadow, " " + Main.Tr("Text shadow", "文字阴影"), Main.UiToggle);
            GUILayout.Label(Main.Tr("Auto-hide during long instrumental gaps: ", "长间奏自动收起：")
                            + Mathf.RoundToInt(S.HoldSeconds) + Main.Tr(" s (0 = off)", " 秒（0 = 关闭）"), Main.UiLabel);
            S.HoldSeconds = Mathf.Round(GUILayout.HorizontalSlider(S.HoldSeconds, 0f, 20f));

            GUILayout.Label(Main.Tr("Main text size", "正文字号") + ": " + S.FontSize, Main.UiLabel);
            S.FontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.FontSize, 10f, 80f));

            S.ShowTranslation = GUILayout.Toggle(S.ShowTranslation, " " + Main.Tr("Show translation line", "显示翻译小字"), Main.UiToggle);
            if (S.ShowTranslation)
            {
                GUILayout.Label(Main.Tr("Translation size", "翻译字号") + ": " + S.TransFontSize, Main.UiLabel);
                S.TransFontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.TransFontSize, 8f, 60f));
            }

            Main.ColorSetting(Main.Tr("Main text color", "正文颜色"), ref S.TextColor);
            if (S.ShowTranslation)
            {
                Main.ColorSetting(Main.Tr("Translation color", "翻译颜色"), ref S.TransColor);
            }

            GUILayout.Label(Main.Tr("Lyrics font", "歌词字体"), Main.UiLabel);
            Main.BeginUiRow();
            Main.FontSelectButton(Main.Tr("Follow global", "跟随全局"), "", ref S.FontName);
            Main.EndUiRow();

            GUILayout.Label(S.W > 0f ? Main.Tr("Box width", "框宽") + ": " + Mathf.RoundToInt(S.W) : Main.Tr("Box width: auto", "框宽：自动"), Main.UiLabel);
            S.W = Mathf.Round(GUILayout.HorizontalSlider(S.W, 0f, 1200f));
            GUILayout.Label(S.H > 0f ? Main.Tr("Box height", "框高") + ": " + Mathf.RoundToInt(S.H) : Main.Tr("Box height: auto", "框高：自动"), Main.UiLabel);
            S.H = Mathf.Round(GUILayout.HorizontalSlider(S.H, 0f, 400f));

            if (GUILayout.Button(Main.Tr("Reset lyrics box position and size", "重置歌词框位置与大小"), Main.UiButton))
            {
                S.X = 24f;
                S.Y = 300f;
                S.W = 0f;
                S.H = 0f;
                Main.RequestSave();
            }

            GUILayout.Label(Main.Tr("The offset is stored in lyrics_offsets.json.",
                "偏移保存在 lyrics_offsets.json 里。"), Main.UiLabel);
        }
    }
}
