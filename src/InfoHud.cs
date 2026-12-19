using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml.Serialization;
using ADOFAI;
using UnityEngine;
using UnityEngine.UI;
using UnityModManagerNet;

namespace InfoHud
{
    public static partial class Main
    {

        public static Settings Conf;

        private static UnityModManager.ModEntry _entry;

        private static int _dragId;

        private static Vector2 _dragOffset;

        private static bool _pendingSave;

        // ---------- 双后端（IMGUI / uGUI） ----------

        internal static bool ExportMode;

        /// <summary>导出时**也画**心率框 / 时间框。</summary>
        internal static bool ExportReplayBoxes;

        /// <summary>切换后端时记一帧：这一帧不启动滑入动画，免得切过去整排框从屏幕边飞进来。</summary>
        private static int _slideResetFrame = -1;

        /// <summary>导出模式下 HUD 由 OnLateUpdate 驱动，这里记"本帧已画过"，防止 OnGUI 再画一遍。</summary>
        private static int _exportDrawFrame = -1;

        /// <summary>UMM 设置页开着：HUD 照画，但不响应鼠标拖动（避免点设置页时把框拖走）。</summary>
        private static bool _hudInputBlocked;

        internal static bool DisplayHidden;

        private static KeyCode _hideKey = KeyCode.None;

        private static string _hideKeyName = "";

        private static bool _hideKeyValid;

        private static GUIStyle _style;

        private static GUIStyle _infoStyle;

        private static GUIStyle _infoStyle2;

        private static int _styleFrame = -1;

        private static float _styleFontSize = -1f;

        private static float _styleInfoFontSize = -1f;

        private static float _styleInfoAuthorFontSize = -1f;

        private static float _styleBarWidth = -1f;

        private static Font _defaultFont;

        private static float _box1W;

        private static float _box1H;

        private static float _box2W;

        private static float _box2H;

        private static float _box3W;

        private static float _box3H;

        private static float _box4W;

        private static float _box4H;

        private static float _box4TimeW;

        private static GUIStyle _uiLabel;

        private static GUIStyle _uiToggle;

        private static GUIStyle _uiButton;

        private static GUIStyle _uiTextField;

        private static GUIStyle _uiFoldout;

        /// <summary>设置页顶部的自检红字（只在 SelfCheck.Summary 非空时画）。</summary>
        private static GUIStyle _uiWarning;

        private static bool _foldDisplay;

        private static bool _foldSampling;

        private static bool _foldInfo;

        private static bool _foldBar;

        private static bool _foldLayout;

        private static bool _foldColors;

        private static bool _foldFont;

        private static bool _foldJudge;

        private static bool _foldEndText;

        private static bool _foldHide;

        private static bool _foldTuf;

        private static bool _foldHr;

        private static bool _foldTime;

        private static bool _foldPlayer;

        private static bool _foldLyrics;

        private static bool _foldLive;

        private static bool _foldBox1;

        private static bool _foldBox2;

        private static bool _foldBox3;

        private static bool _foldWindow;

        private static bool _foldReplayBox;

        private static bool _foldJudgeDots;

        private static bool _foldBoxStyle;

        private static bool _foldReset;

        private static bool _resetConfirm;

        private static string _resetMessage = "";

        private static bool _foldPreset;

        private static readonly List<string> _fontFiles = new List<string>();

        private static readonly Dictionary<string, Font> _fontCache = new Dictionary<string, Font>();

        private static string _styleFontName = "";

        private static string _styleInfoFontName = "";

        private static FontStyle _styleHudFontStyle = (FontStyle)(-1);

        private static UILanguage _uiLang = (UILanguage)(-1);

        private static Font _cjkFont;

        private static bool _cjkTried;

        private static int _guiShownFrame = -1;

        private static int _guiLastFrame = -1;

        private static int _guiMouseDownFrame = -1;

        private static Vector2 _guiMouseDownPos;

        private static float ShapeAlpha(float x, float y, int w, int h, int radius)
        {
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;
            float qx = Mathf.Abs(x - halfW) - (halfW - radius);
            float qy = Mathf.Abs(y - halfH) - (halfH - radius);
            float mx = Mathf.Max(qx, 0f);
            float my = Mathf.Max(qy, 0f);
            float sdf = Mathf.Sqrt(mx * mx + my * my) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
            return Mathf.Clamp01(0.5f - sdf);
        }

        internal sealed class BoxCache
        {
            private Texture2D _tex;
            private int _w = -1;
            private int _h = -1;
            private int _r = -1;
            private bool _border = true;
            private bool _fill = true;

            /// <summary>border = 是否画外圈描边。</summary>
            public Texture2D Get(int w, int h, int r, bool border = true, bool fill = true)
            {
                if (_tex != null && _w == w && _h == h && _r == r && _border == border && _fill == fill)
                {
                    return _tex;
                }
                if (_tex != null)
                {
                    UnityEngine.Object.Destroy(_tex);
                }
                _tex = Build(w, h, r, border, fill);
                _w = w;
                _h = h;
                _r = r;
                _border = border;
                _fill = fill;
                return _tex;
            }

            public static int Radius(float width, float height)
            {
                return Mathf.RoundToInt(Mathf.Min(14f, Mathf.Min(width, height) * 0.35f));
            }

            private static Texture2D Build(int w, int h, int radius, bool border, bool fill)
            {
                if (w < 1) w = 1;
                if (h < 1) h = 1;
                if (radius < 0) radius = 0;
                int maxRadius = Mathf.Min(w, h) / 2;
                if (radius > maxRadius) radius = maxRadius;

                const int borderWidth = 2;
                const float borderAlpha = 0.85f;
                const float fillAlpha = 0.55f;
                int innerW = Mathf.Max(1, w - borderWidth * 2);
                int innerH = Mathf.Max(1, h - borderWidth * 2);
                int innerRadius = Mathf.Max(0, radius - borderWidth);

                Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;

                Color[] pixels = new Color[w * h];
                for (int py = 0; py < h; py++)
                {
                    for (int px = 0; px < w; px++)
                    {
                        float cx = px + 0.5f;
                        float cy = py + 0.5f;
                        float outer = ShapeAlpha(cx, cy, w, h, radius);
                        float inner = ShapeAlpha(cx - borderWidth, cy - borderWidth, innerW, innerH, innerRadius);
                        float whiteA;
                        if (!border)
                        {
                            whiteA = 0f;
                        }
                        else if (fill)
                        {
                            whiteA = outer * borderAlpha;
                        }
                        else
                        {
                            whiteA = Mathf.Clamp01(outer - inner) * borderAlpha;
                        }
                        float blackA;
                        if (!fill)
                        {
                            blackA = 0f;
                        }
                        else
                        {
                            blackA = border ? inner * fillAlpha : outer * fillAlpha;
                        }
                        float outA = blackA + whiteA * (1f - blackA);
                        if (outA <= 0f)
                        {
                            pixels[py * w + px] = new Color(0f, 0f, 0f, 0f);
                        }
                        else
                        {
                            float v = whiteA * (1f - blackA) / outA;
                            pixels[py * w + px] = new Color(v, v, v, outA);
                        }
                    }
                }
                tex.SetPixels(pixels);
                tex.Apply();
                return tex;
            }
        }

        private sealed class BarCache
        {
            private Texture2D _tex;
            private Color32[] _buffer;
            private int _w = -1;
            private int _h = -1;
            private BarStyle _style;
            private Color _fill;
            private Color _empty;
            private int _filled = -1;

            public Texture2D Get(int w, int h, BarStyle style, Color fill, Color empty, float progress)
            {
                if (w < 1) w = 1;
                if (h < 1) h = 1;
                int filled = Mathf.Clamp(Mathf.RoundToInt(progress * 1000f), 0, 1000);
                if (_tex != null && _w == w && _h == h && _style == style && _filled == filled && _fill == fill && _empty == empty)
                {
                    return _tex;
                }
                if (_tex == null || _w != w || _h != h)
                {
                    if (_tex != null)
                    {
                        UnityEngine.Object.Destroy(_tex);
                    }
                    _tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    _tex.hideFlags = HideFlags.HideAndDontSave;
                    _tex.filterMode = FilterMode.Point;
                    _tex.wrapMode = TextureWrapMode.Clamp;
                    _buffer = new Color32[w * h];
                    _w = w;
                    _h = h;
                }
                if (_buffer == null || _buffer.Length != w * h)
                {
                    _buffer = new Color32[w * h];
                }
                Build(_buffer, w, h, style, fill, empty, filled / 1000f);
                _tex.SetPixels32(_buffer);
                _tex.Apply();
                _style = style;
                _fill = fill;
                _empty = empty;
                _filled = filled;
                return _tex;
            }

            private static void Build(Color32[] px, int w, int h, BarStyle style, Color fill, Color empty, float progress)
            {
                Color32 cf = fill;
                Color32 ce = empty;
                switch (style)
                {
                    case BarStyle.Blocks:
                        DrawSegments(px, w, h, Mathf.Max(4f, h), Mathf.Max(1f, Mathf.Round(h * 0.15f)), false, progress, cf, ce);
                        break;
                    case BarStyle.Bars:
                        DrawSegments(px, w, h, Mathf.Max(2f, Mathf.Round(h * 0.18f)), Mathf.Max(1f, Mathf.Round(h * 0.14f)), false, progress, cf, ce);
                        break;
                    case BarStyle.Dots:
                        float dot = Mathf.Max(4f, Mathf.Round(h * 0.45f));
                        DrawSegments(px, w, h, dot, Mathf.Max(1f, Mathf.Round(dot * 0.5f)), true, progress, cf, ce);
                        break;
                    default:
                        int filledX = Mathf.Clamp(Mathf.RoundToInt(progress * w), 0, w);
                        for (int y = 0; y < h; y++)
                        {
                            int row = y * w;
                            for (int x = 0; x < w; x++)
                            {
                                px[row + x] = x < filledX ? cf : ce;
                            }
                        }
                        break;
                }
            }

            private static void DrawSegments(Color32[] px, int w, int h, float segW, float spacing, bool round, float progress, Color32 fill, Color32 empty)
            {
                if (segW < 1f) segW = 1f;
                int count = Mathf.Max(1, Mathf.FloorToInt((w + spacing) / (segW + spacing)));
                float totalW = count * segW + (count - 1) * spacing;
                float startX = (w - totalW) * 0.5f;
                float segH = round ? segW : h;
                if (segH > h) segH = h;
                float segY = (h - segH) * 0.5f;
                int filled = Mathf.Clamp(Mathf.RoundToInt(progress * count), 0, count);
                for (int i = 0; i < count; i++)
                {
                    Color32 c = i < filled ? fill : empty;
                    float x0 = startX + i * (segW + spacing);
                    float x1 = x0 + segW;
                    int ix0 = Mathf.Max(0, Mathf.FloorToInt(x0));
                    int ix1 = Mathf.Min(w, Mathf.CeilToInt(x1));
                    int iy0 = Mathf.Max(0, Mathf.FloorToInt(segY));
                    int iy1 = Mathf.Min(h, Mathf.CeilToInt(segY + segH));
                    float centerX = (x0 + x1) * 0.5f;
                    float centerY = segY + segH * 0.5f;
                    for (int y = iy0; y < iy1; y++)
                    {
                        int row = y * w;
                        for (int x = ix0; x < ix1; x++)
                        {
                            if (round)
                            {
                                float dx = x + 0.5f - centerX;
                                float dy = y + 0.5f - centerY;
                                float rr = segW * 0.5f;
                                float cov = Mathf.Clamp01(rr + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                                if (cov <= 0f)
                                {
                                    continue;
                                }
                                px[row + x] = new Color32(c.r, c.g, c.b, (byte)Mathf.Clamp(Mathf.RoundToInt(c.a * cov), 0, 255));
                            }
                            else
                            {
                                px[row + x] = c;
                            }
                        }
                    }
                }
            }
        }

        private static readonly BoxCache _box1Cache = new BoxCache();

        private static readonly BoxCache _box2Cache = new BoxCache();

        private static readonly BoxCache _box3Cache = new BoxCache();

        private static readonly BoxCache _box4Cache = new BoxCache();

        private static readonly BarCache _barCache = new BarCache();

        private static string _box1Text = "";

        private static string _box2Text = "";

        private static string _box3Text = "";

        private static string _box4CurTime = "0:00";

        private static string _box4TotalTime = "0:00";

        private static int _lastCurTimeSec = int.MinValue;

        private static int _lastTotalTimeSec = int.MinValue;

        private static float _mapTime;

        private static int _finishedController = -1;

        private static float _mapTotal;

        private static string _infoLine1 = "";

        private static string _infoLine2 = "";

        private static bool _hasInfo;

        private static string _infoSongRaw;

        /// <summary>上次算信息行时 TUF 匹配到的条目 id —— TUF 是异步匹配的， 谱面没填曲名时信息行要等它匹配完再补上，所以它变了也要重算。</summary>
        private static long _infoTufId = -1;

        private static string _infoArtistRaw;

        private static string _infoAuthorRaw;

        private static bool _gameInfoHidden;

        private static string _exportCode = "";

        private static string _presetMessage = "";

        private static readonly List<string> _presetFiles = new List<string>();

        private static Vector2 _presetScroll;

        private static string _presetDelete;

        /// <summary>正在改名的那个预设文件（非空 = 显示改名输入行）。</summary>
        private static string _presetRename;

        private static string _presetRenameText = "";

        /// <summary>上次扫 Presets 目录的时间（0 = 还没扫过）。</summary>
        private static float _presetListAt = -1f;

        private static bool _hasValues;

        /// <summary>已经报过的异常（键 = 类型名|消息）。</summary>
        private static readonly HashSet<string> _loggedErrorKeys = new HashSet<string>();

        /// <summary>上面那张表的插入顺序（超过 32 条时淘汰最旧的一条）。</summary>
        private static readonly Queue<string> _loggedErrorOrder = new Queue<string>();

        private const int MaxLoggedErrorKeys = 32;

        private static float _lastTbpm = float.NaN;

        private static float _lastCbpm = float.NaN;

        private static float _lastProgress = float.NaN;

        private static float _lastXacc = float.NaN;

        private static int _lastTile = -1;

        private static int _lastTotal = -1;

        private static bool _colorsInit;

        private static float _lastTextTime;

        private static Color _lastLabelColor;

        private static Color _lastValueColor;

        private static bool _lastAbbrev;

        private static Difficulty _lastDifficulty = (Difficulty)(-1);

        private static double _lastMarginScale = double.NaN;

        private static float _lastSpeed = float.NaN;

        private static readonly Dictionary<string, AttemptEntry> _attempts = new Dictionary<string, AttemptEntry>();

        private static string _attemptKey = "";

        private static int _lastAttempt = -1;

        private static int _lastAttemptFromStart = -1;

        private static int _lastControllerId = -1;

        private static int _keyCacheController = -1;

        private static int[] _judgedPrefix;

        private static int _judgedPrefixOwner = -1;

        private static int _judgedPrefixFloors = -1;

        private static int _judgedPrefixExcludeAuto = -1;

        private static string _cachedLevelKey = "";

        private static int _stableFloorCount = -1;

        private static int _stableFrames;

        private static States _lastState;

        private static float _judgeDragMouseX;

        private static float _judgeDragMouseY;

        private static float _judgeDragStartX;

        private static float _judgeDragStartY;

        private static int _judgeDragId;

        private static Canvas _meterCanvas;

        private static int _meterCanvasOwner = -1;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            _entry = modEntry;
            Meow.ResetForLoad();
            Meow.EnsureInstalled(modEntry.Logger);
            AdoNativePick.NativeFilePick.ModDir = modEntry.Path;
            Conf = Settings.Load<Settings>(modEntry);
            LoadAttempts();
            ReloadFontList();
            ReloadAvatarList();
            ReloadPresetList();
            Tuf.Init(modEntry);
            Hr.Init(modEntry);
            Live.Init(modEntry);
            Hr.ResetReplayOnStartup();
            ApplyUiBackend();
            modEntry.OnToggle = OnToggle;
            modEntry.OnUpdate = OnUpdate;
            modEntry.OnLateUpdate = OnLateUpdate;
            modEntry.OnFixedGUI = OnFixedGUI;
            modEntry.OnGUI = OnSettingsGUI;
            modEntry.OnSaveGUI = OnSaveGUI;
            modEntry.Logger.Log("InfoHud " + modEntry.Info.Version + " loaded");
            // Install the input gate patches early so fewer call sites are already JIT-inlined.
            try { InputBlock.EnsureInstalled(); } catch (Exception e) { Main.LogException("InputBlock.Install", e); }
            // A one-line greeting on 2 December (local time). Nothing is logged on any other day.
            try
            {
                DateTime today = DateTime.Now;
                if (today.Month == 12 && today.Day == 2)
                {
                    modEntry.Logger.Log("偷偷告诉你，今天是XiaoSnowYW的生日哦");
                }
            }
            catch { }
            SelfCheck.Run();
            try { Live.Restart(); } catch (Exception e) { Main.LogException("Live.Restart", e); }
            WindowMode.ScheduleAutoApply(3f);
            return true;
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool value)
        {
            if (!value)
            {
                Meow.Reset();
                _hasValues = false;
                // Release the input gate before UMM stops calling OnUpdate.
                try { Lyrics.CloseWindow(); } catch (Exception e) { LogErrorOnce("OnToggle.Lyrics", e); }
                RestoreGameInfo();
                Hr.OnDisable();
                try { Live.Stop(); } catch { }
                UguiHud.Hide();
            }
            else
            {
                ApplyUiBackend();
            }
            return true;
        }

        // ---------- 双后端（IMGUI / uGUI） ----------

        /// <summary>HUD 的默认字体（EnsureStyle 里从 GUI.skin.label 抓的），uGUI 后端拿它兜底。</summary>
        internal static Font DefaultHudFont
        {
            get { return _defaultFont; }
        }

        /// <summary>Whether diagnostic output may be written to the log.</summary>
        internal static bool DetailedLogEnabled
        {
            get { return Conf != null && Conf.DetailedLog; }
        }

        internal static void Log(string message)
        {
            if (_entry != null)
            {
                if (Meow.Active) message = Meow.ApplyLog(message);
                _entry.Logger.Log(message);
            }
        }

        internal static void LogException(string where, Exception e)
        {
            if (_entry != null)
            {
                if (!DetailedLogEnabled)
                {
                    string brief = (where ?? "") + (e == null ? "" : " [" + e.GetType().Name + "]");
                    if (Meow.Active) brief = Meow.ApplyLog(brief);
                    _entry.Logger.Log(brief);
                    return;
                }
                if (Meow.Active)
                {
                    _entry.Logger.Log(Meow.ApplyLog((where ?? "") + "\n" + (e == null ? "" : e.ToString())));
                    return;
                }
                _entry.Logger.LogException(where, e);
            }
        }

        /// <summary>**同一条**异常只报一次，新消息照报。</summary>
        internal static string ModDir
        {
            get
            {
                if (_entry == null) return "";
                string p = _entry.Path;
                if (string.IsNullOrEmpty(p)) return "";
                return p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        /// <summary>
        /// User-Agent for public APIs (TUF / LRCLIB): identifies this mod instead of pretending to be a browser.
        /// Bilibili and NetEase keep their own browser-shaped UA (they require it).
        /// </summary>
        internal static string UserAgent
        {
            get
            {
                string v = "";
                try
                {
                    if (_entry != null && _entry.Info != null) v = _entry.Info.Version ?? "";
                }
                catch
                {
                }
                v = HeaderSafeVersion(v);
                return string.IsNullOrEmpty(v)
                    ? "InfoHud (ADOFAI UMM mod)"
                    : "InfoHud/" + v + " (ADOFAI UMM mod)";
            }
        }

        /// <summary>Converts the version in the User-Agent to visible ASCII (φ -> phi).</summary>
        internal static string HeaderSafeVersion(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(version.Length + 4);
            for (int i = 0; i < version.Length; i++)
            {
                char c = version[i];
                if (c >= 0x20 && c <= 0x7e) sb.Append(c);
                else if (c == 'φ') sb.Append("phi");
                else if (c == 'Φ') sb.Append("Phi");
                else sb.Append('_');
            }
            return sb.ToString();
        }

        /// <summary>当前曲目的 曲名 / 曲师（优先谱面，其次 TUF）。</summary>
        internal static bool TryGetSongInfo(out string song, out string artist)
        {
            song = "";
            artist = "";
            try
            {
                scnGame game = scnGame.instance;
                if (game != null && game.levelData != null)
                {
                    song = (StripTagsInternal(game.levelData.song ?? "") ?? "").Trim();
                    artist = (StripTagsInternal(game.levelData.artist ?? "") ?? "").Trim();
                }
            }
            catch { }
            if (string.IsNullOrEmpty(song))
            {
                string ts, ta;
                if (Tuf.TryGetMatchedSong(out ts, out ta))
                {
                    song = (ts ?? "").Trim();
                    if (string.IsNullOrEmpty(artist)) artist = (ta ?? "").Trim();
                }
            }
            return !string.IsNullOrEmpty(song);
        }

        /// <summary>按文件名取用户字体（空 = 跟随全局）。</summary>
        internal static Font FontByFile(string fileName)
        {
            return GetFontByFile(fileName);
        }

        internal static void LogErrorOnce(string where, Exception e)
        {
            if (_entry == null || e == null)
            {
                return;
            }
            string key;
            try
            {
                key = e.GetType().Name + "|" + (e.Message ?? "");
            }
            catch
            {
                key = "Exception";
            }
            if (!_loggedErrorKeys.Add(key))
            {
                return;
            }
            _loggedErrorOrder.Enqueue(key);
            while (_loggedErrorOrder.Count > MaxLoggedErrorKeys)
            {
                _loggedErrorKeys.Remove(_loggedErrorOrder.Dequeue());
            }
            LogException(where, e);
        }

        /// <summary>按「导出模式 / 用户设置」把当前后端同步到 Hud.Painter。</summary>
        internal static void ApplyUiBackend()
        {
            bool ugui = ExportMode || (Conf != null && Conf.UiBackend == HudBackend.Ugui);
            if (ugui)
            {
                UguiPainter painter = UguiHud.Painter;
                if (painter != null)
                {
                    Hud.SetPainter(painter);
                    UguiHud.EnsureVisible();
                }
                else
                {
                    Log("[ui] uGUI canvas unavailable, falling back to IMGUI");
                    Hud.UseImGui();
                }
            }
            else
            {
                Hud.UseImGui();
                UguiHud.Hide();
            }
            ResetSlideStates();
        }

        internal static void EnterExportMode()
        {
            ExportMode = true;
            ExportReplayBoxes = false;
            ApplyUiBackend();
            UguiHud.EnsureVisible();
            ResetSlideStates();
            Log("[export] HUD backend -> uGUI" + DescribeHudState());
        }

        internal static void ExitExportMode()
        {
            if (!ExportMode)
            {
                ExportReplayBoxes = false;
                return;
            }
            ExportMode = false;
            ExportReplayBoxes = false;
            ApplyUiBackend();
            ResetSlideStates();
            Log("[export] HUD backend restored" + DescribeHudState());
        }

        internal static string DescribeHudState()
        {
            string replay = " off";
            try
            {
                if (ExportMode)
                    replay = ExportReplayBoxes ? " boxes=on" : " boxes=off";
            }
            catch { }
            return " (configured=" + (Conf != null ? Conf.UiBackend.ToString() : "?")
                 + " export=" + ExportMode
                 + " painter=" + (Hud.Painter != null ? Hud.Painter.Name : "null")
                 + " canvas=" + (UguiHud.Ready ? "yes" : "no")
                 + " scale=" + Hud.Scale.ToString("0.###")
                 + " viewport=" + Hud.ViewWidth + "x" + Hud.ViewHeight
                 + " replay" + replay + ")";
        }

        /// <summary>切换后端 / 进出导出模式时清空滑动状态：否则"这一帧刚要显示"会把整排框从屏幕边滑进来。</summary>
        internal static void ResetSlideStates()
        {
            _slideStates.Clear();
            _slideResetFrame = Time.frameCount;
        }

        private static void OnSaveGUI(UnityModManager.ModEntry modEntry)
        {
            Conf.Save(modEntry);
        }

        private static bool Zh
        {
            get { return Conf.Language == UILanguage.Chinese; }
        }

        internal static bool IsZh
        {
            get { return Zh; }
        }

        internal static GUIStyle UiLabel
        {
            get { return _uiLabel; }
        }

        internal static GUIStyle UiToggle
        {
            get { return _uiToggle; }
        }

        internal static GUIStyle UiButton
        {
            get { return _uiButton; }
        }

        internal static GUIStyle UiTextField
        {
            get { return _uiTextField; }
        }

        /// <summary>自检警告的红字样式。</summary>
        internal static GUIStyle UiWarning
        {
            get { return _uiWarning; }
        }

        /// <summary>系统中文（CJK）字体，供 HUD 里含中文的文字使用；拿不到时返回 null，调用方退回原字体。</summary>
        internal static Font CjkHudFont
        {
            get { return GetCjkFont(); }
        }

        internal static GUIStyle HudStyle
        {
            get { return _style; }
        }

        internal static string StripTagsInternal(string text)
        {
            return StripTags(text);
        }

        internal static void RequestSave()
        {
            if (Meow.Active) return;
            _pendingSave = true;
        }

        /// <summary>立刻落盘。</summary>
        internal static void SaveSettingsNow()
        {
            if (Meow.Active) return;
            try
            {
                if (Conf != null && _entry != null)
                {
                    Conf.Save(_entry);
                }
            }
            catch (Exception e)
            {
                if (_entry != null)
                {
                    Main.LogException("SaveSettingsNow", e);
                }
            }
        }

        /// <summary>一个快捷键把全部自绘显示藏起来（判定条不算）。</summary>
        private static void CheckHideHotkey()
        {
            if (!Conf.HideHotkeyEnabled)
            {
                _hideKey = KeyCode.None;
                return;
            }
            string name = Conf.HideHotkeyKeyName;
            if (string.IsNullOrEmpty(name))
            {
                _hideKey = KeyCode.None;
                return;
            }
            if (!_hideKeyValid || name != _hideKeyName)
            {
                KeyCode parsed;
                _hideKey = Enum.TryParse(name, true, out parsed) ? parsed : KeyCode.None;
                _hideKeyName = name;
                _hideKeyValid = true;
                if (_hideKey == KeyCode.None)
                {
                    _entry.Logger.Log("InfoHud: unknown hide-hotkey name '" + name + "'");
                }
            }
            if (_hideKey == KeyCode.None)
            {
                return;
            }
            if (Conf.HideHotkeyShift
                && !Input.GetKey(KeyCode.LeftShift)
                && !Input.GetKey(KeyCode.RightShift))
            {
                return;
            }
            if (Conf.HideHotkeyCtrl
                && !Input.GetKey(KeyCode.LeftControl)
                && !Input.GetKey(KeyCode.RightControl))
            {
                return;
            }
            if (Conf.HideHotkeyAlt
                && !Input.GetKey(KeyCode.LeftAlt)
                && !Input.GetKey(KeyCode.RightAlt))
            {
                return;
            }
            if (Input.GetKeyDown(_hideKey))
            {
                DisplayHidden = !DisplayHidden;
                _entry.Logger.Log("InfoHud: display " + (DisplayHidden ? "hidden" : "shown") + " (hide hotkey)");
            }
        }

        internal static string Tr(string en, string zh)
        {
            return Zh ? zh : en;
        }

        private static float _uiWidth = 600f;

        private static bool _rowOpen;

        private static float _rowUsed;

        private static void OnUpdate(UnityModManager.ModEntry modEntry, float deltaTime)
        {
            _hasValues = false;
            try
            {
                CheckHideHotkey();
                Tuf.Tick();
                Hr.Tick();
                Lyrics.Tick();
                Live.Tick();
                WindowMode.Tick();
                TickPlayer();
                TickEndResults();

                if (ADOBase.isLevelEditor && scrController.instance != null && scrController.instance.paused)
                {
                    return;
                }
                if (scrController.instance == null || !scrController.instance.gameworld)
                {
                    return;
                }
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm == null || lm.listFloors == null || lm.listFloors.Count == 0)
                {
                    return;
                }

                float tbpm = 0f;
                float cbpm = 0f;
                float songTime = 0f;
                float songLength = 0f;
                float mapTime = 0f;
                float mapTotal = (float)lm.listFloors[lm.listFloors.Count - 1].entryTime;
                scrConductor con = scrConductor.instance;
                scrFloor floor = scrController.instance.currFloor;
                if (con != null)
                {
                    float pitch = con.song != null ? con.song.pitch : 1f;
                    if (con.song != null)
                    {
                        songTime = con.song.time;
                        if (con.song.clip != null)
                        {
                            songLength = con.song.clip.length;
                        }
                    }
                    if (floor != null)
                    {
                        tbpm = (float)(con.bpm * pitch * scrController.instance.planetarySystem.speed);
                        cbpm = floor.nextfloor != null
                            ? (float)(60.0 / (floor.nextfloor.entryTime - floor.entryTime) * pitch)
                            : tbpm;
                    }
                    States state = scrController.instance.state;
                    int controllerNow = scrController.instance.GetInstanceID();
                    if (_finishedController == controllerNow)
                    {
                        mapTime = mapTotal;
                    }
                    else if (state == States.Fail || state == States.Fail2)
                    {
                        mapTime = _mapTime;
                    }
                    else
                    {
                        mapTime = state == States.Start ? 0f : (float)(con.addoffset + con.songposition_minusi);
                        if (mapTime < 0f) mapTime = 0f;
                        if (mapTotal > 0f && mapTime > mapTotal) mapTime = mapTotal;
                        if (state == States.Won)
                        {
                            mapTime = mapTotal;
                            _finishedController = controllerNow;
                        }
                    }
                    if (state == States.Start || state == States.Countdown)
                    {
                        _finishedController = -1;
                    }
                }
                if (float.IsNaN(tbpm) || float.IsInfinity(tbpm)) tbpm = 0f;
                if (float.IsNaN(cbpm) || float.IsInfinity(cbpm)) cbpm = 0f;
                if (float.IsNaN(songTime) || float.IsInfinity(songTime)) songTime = 0f;
                if (float.IsNaN(songLength) || float.IsInfinity(songLength)) songLength = 0f;

                float progress = scrController.instance.percentComplete;
                if (float.IsNaN(progress) || float.IsInfinity(progress)) progress = 0f;

                float xacc = 1f;
                if (scrController.instance.mistakesManager != null)
                {
                    xacc = scrController.instance.mistakesManager.percentXAcc;
                    if (float.IsNaN(xacc)) xacc = 1f;
                }

                int tile = scrController.instance.currentSeqID + 1;
                int total = lm.listFloors.Count;
                int judgedPassed;
                int judgedTotal;
                if (TryGetJudgedTileCounts(out judgedPassed, out judgedTotal))
                {
                    tile = judgedPassed;
                    total = judgedTotal;
                }

                Difficulty difficulty = GCS.difficulty;
                double marginScale = floor != null ? floor.marginScale : 1.0;
                float speed = (float)Tuf.ResolveScoreSpeed();
                if (float.IsNaN(speed) || float.IsInfinity(speed) || speed <= 0f) speed = 1f;

                bool abbrevChanged = Conf.AbbreviateBpm != _lastAbbrev;
                bool colorsChanged = !_colorsInit || abbrevChanged
                    || Conf.LabelColor != _lastLabelColor
                    || Conf.ValueColor != _lastValueColor;

                string tbpmLabel = Conf.AbbreviateBpm ? "TBPM" : "TileBPM";
                string cbpmLabel = Conf.AbbreviateBpm ? "CBPM" : "CurBPM";

                string levelKey = "";
                try
                {
                    int keyController = scrController.instance.GetInstanceID();
                    if (keyController != _keyCacheController)
                    {
                        _keyCacheController = keyController;
                        _cachedLevelKey = "";
                        _stableFloorCount = -1;
                        _stableFrames = 0;
                        _lastCurTimeSec = int.MinValue;
                        _lastTotalTimeSec = int.MinValue;
                    }
                    if (string.IsNullOrEmpty(_cachedLevelKey))
                    {
                        int floorCount = lm.listFloors.Count;
                        if (floorCount == _stableFloorCount)
                        {
                            _stableFrames++;
                        }
                        else
                        {
                            _stableFloorCount = floorCount;
                            _stableFrames = 0;
                        }
                        if (_stableFrames >= 15)
                        {
                            _cachedLevelKey = BuildLevelKey(lm, mapTotal);
                        }
                    }
                    levelKey = _cachedLevelKey;
                }
                catch
                {
                    levelKey = "";
                }
                UpdateAttempts(levelKey);
                int currentAttempt = 0;
                int currentAttemptFromStart = 0;
                AttemptEntry attemptEntry;
                if (_attempts.TryGetValue(_attemptKey, out attemptEntry))
                {
                    currentAttempt = attemptEntry.Count;
                    currentAttemptFromStart = attemptEntry.FromStart;
                }

                int curTimeSec = (int)mapTime;
                if (curTimeSec != _lastCurTimeSec)
                {
                    _lastCurTimeSec = curTimeSec;
                    _box4CurTime = GetTimeString(mapTime);
                }
                int totalTimeSec = (int)mapTotal;
                if (totalTimeSec != _lastTotalTimeSec)
                {
                    _lastTotalTimeSec = totalTimeSec;
                    _box4TotalTime = GetTimeString(mapTotal);
                }
                _mapTime = mapTime;
                _mapTotal = mapTotal;

                float textNow = Time.unscaledTime;
                bool textTick = Conf.SamplingMode == SamplingMode.Performance || textNow - _lastTextTime >= 0.1f;
                if (textTick)
                {
                    _lastTextTime = textNow;
                }

                if ((colorsChanged || tbpm != _lastTbpm || cbpm != _lastCbpm || tile != _lastTile || total != _lastTotal) && (colorsChanged || textTick))
                {
                    _lastTbpm = tbpm;
                    _lastCbpm = cbpm;
                    _lastTile = tile;
                    _lastTotal = total;
                    _box1Text = Label(tbpmLabel) + " | " + Value(tbpm.ToString("F2"))
                              + "\n" + Label(cbpmLabel) + " | " + Value(cbpm.ToString("F2"))
                              + "\n" + Label("Tiles") + " | " + Value(tile + " / " + total);
                }

                if ((colorsChanged || progress != _lastProgress || xacc != _lastXacc || currentAttempt != _lastAttempt || currentAttemptFromStart != _lastAttemptFromStart) && (colorsChanged || textTick))
                {
                    _lastProgress = progress;
                    _lastXacc = xacc;
                    _lastAttempt = currentAttempt;
                    _lastAttemptFromStart = currentAttemptFromStart;
                    _box2Text = Label("XACC") + " | " + Value((xacc * 100f).ToString("F2") + "%")
                              + "\n" + Label("Progress") + " | " + Value((progress * 100f).ToString("F2") + "%")
                              + "\n" + Label("Attempt") + " | " + Value(currentAttempt + "(" + currentAttemptFromStart + ")");
                }

                if ((colorsChanged || difficulty != _lastDifficulty || marginScale != _lastMarginScale || speed != _lastSpeed) && (colorsChanged || textTick))
                {
                    _lastDifficulty = difficulty;
                    _lastMarginScale = marginScale;
                    _lastSpeed = speed;
                    _box3Text = Label("Judgement") + " | " + Value(difficulty.ToString())
                              + "\n" + Label("TimingScale") + " | " + Value((marginScale * 100.0).ToString("0.##") + "%")
                              + "\n" + Label("Speed") + " | " + Value(speed.ToString("F2") + "×");
                }

                _colorsInit = true;
                _lastLabelColor = Conf.LabelColor;
                _lastValueColor = Conf.ValueColor;
                _lastAbbrev = Conf.AbbreviateBpm;

                try
                {
                    scnGame game = scnGame.instance;
                    LevelData data = game != null ? game.levelData : null;
                    if (data != null)
                    {
                        string songRaw = data.song;
                        string artistRaw = data.artist;
                        string authorRaw = data.author;
                        long tufId = Tuf.MatchedId;
                        if (!ReferenceEquals(songRaw, _infoSongRaw) || !ReferenceEquals(artistRaw, _infoArtistRaw)
                            || !ReferenceEquals(authorRaw, _infoAuthorRaw) || tufId != _infoTufId)
                        {
                            _infoSongRaw = songRaw;
                            _infoArtistRaw = artistRaw;
                            _infoAuthorRaw = authorRaw;
                            _infoTufId = tufId;
                            _infoLine1 = "";
                            _infoLine2 = "";
                            string song = StripTags(songRaw);
                            string artist = StripTags(artistRaw ?? "");
                            if (string.IsNullOrEmpty(song))
                            {
                                string tufSong, tufArtist;
                                if (Tuf.TryGetMatchedSong(out tufSong, out tufArtist))
                                {
                                    song = tufSong;
                                    if (string.IsNullOrEmpty(artist)) artist = tufArtist;
                                }
                            }
                            if (!string.IsNullOrEmpty(song))
                            {
                                string author = StripTags(authorRaw ?? "");
                                _infoLine1 = string.IsNullOrEmpty(artist) ? song : artist + " - " + song;
                                if (!string.IsNullOrEmpty(author))
                                {
                                    _infoLine2 = "Level by " + author;
                                }
                            }
                        }
                    }
                    else if (_infoSongRaw != null || _infoArtistRaw != null || _infoAuthorRaw != null)
                    {
                        _infoSongRaw = null;
                        _infoArtistRaw = null;
                        _infoAuthorRaw = null;
                        _infoTufId = -1;
                        _infoLine1 = "";
                        _infoLine2 = "";
                    }
                }
                catch
                {
                    _infoLine1 = "";
                    _infoLine2 = "";
                }
                _hasInfo = !string.IsNullOrEmpty(_infoLine1);
                UpdateGameInfoVisibility();
                ApplyEndTexts();

                _hasValues = true;
            }
            catch (Exception e)
            {
                LogErrorOnce("OnUpdate", e);
            }
        }

        private static Color _labelHexColor = new Color(-1f, -1f, -1f, -1f);

        private static string _labelHex = "";

        private static Color _valueHexColor = new Color(-1f, -1f, -1f, -1f);

        private static string _valueHex = "";

        private static readonly Dictionary<int, SlideState> _slideStates = new Dictionary<int, SlideState>();

        private static int _slideFrame = -1;

        /// <summary>滑入时长（秒）。</summary>
        private static float InDuration { get { return Mathf.Clamp(Conf.SlideInMs, 120, 2000) / 1000f; } }

        /// <summary>滑出时长（秒）。</summary>
        private static float OutDuration { get { return Mathf.Clamp(Conf.SlideOutMs, 80, 2000) / 1000f; } }

        private static string _infoKey;

        private static Vector2 _infoSize1;

        private static Vector2 _infoSize2;

        /// <summary>音乐信息框上一帧「画 / 不画」（-1 = 还没画过）。</summary>
        private static int _infoShowState = -1;

        private static readonly BoxCache _timeCache = new BoxCache();

        private static string _clockText = "";

        private static GUIStyle _smallStyle;

        private static int _smallStyleSize = -1;

        // ---------- 玩家框 ----------
        private static readonly BoxCache _playerCache = new BoxCache();

        private static readonly DotCache _playerDotCache = new DotCache();

        private static readonly List<string> _avatarFiles = new List<string>();

        private static GUIStyle _playerStyle;

        private static int _playerStyleSize = -1;

        private static Font _playerStyleFont;

        private static GUIStyle _playerInitialStyle;

        private static int _playerInitialSize = -1;

        /// <summary>本地头像原图（缓存；文件改了 → key 变 → 重读）。</summary>
        private static Texture2D _avatarFileTex;

        private static string _avatarFileKey = "";

        /// <summary>圆形遮罩版（按绘制尺寸生成；尺寸或原图变了才重建）。</summary>
        private static Texture2D _roundAvatarTex;

        private static string _roundAvatarKey = "";

        private static Texture2D _steamAvatarTex;

        private static bool _steamAvatarStarted;

        private static string _steamAvatarNote = "";

        private static System.Threading.Tasks.Task _steamAvatarTask;

        private static float _steamAvatarStartedAt;

        private static string _steamName = "";

        private static float _steamNameNext;

        private static bool _playerBoxLogged;

        private static bool _playerBoxLoggedValue;


        /// <summary>这个功能能不能启动：心率框 / 时间框 / 直播弹幕框至少有一个显示着。</summary>
        internal static bool ReplayBoxesShown
        {
            get { return Conf.Hr.Enabled || Conf.Time.Enabled || Conf.Live.Enabled; }
        }

        /// <summary>回放是否真的在生效：开关开着 + 至少有一个能显示它的框。</summary>
        internal static bool ReplayFeatureOn
        {
            get { return Conf.Replay.Enabled && ReplayBoxesShown; }
        }

        /// <summary>Master switch for recording, saving and replaying.</summary>
        internal static bool ReplayMasterOn
        {
            get { return Conf != null && Conf.Replay != null && Conf.Replay.Enabled; }
        }

        private static int _endTextOwner = -1;

        private static string _endTextApplied = "";

        private static Text _endText;

        private static bool _endShown;

        private static bool _endApplied;

        private static string _endBase = "";

        private static string _endWritten = "";

        private static float _endBasePosY;

        private static float _endBaseSizeY;

        private static VerticalWrapMode _endBaseOverflow = VerticalWrapMode.Truncate;

        private static bool _endGeometrySaved;

        private static string _endClock = "";

        private static bool _endErrorLogged;

        private static int _judgeBarFrame = -1;

        internal static void HandleDrag(int id, Rect rect, ref float x, ref float y)
        {
            if (Meow.Active || Conf.Locked || _hudInputBlocked)
            {
                return;
            }
            Event e = Event.current;
            if (e == null) return;
            Vector2 mouse = Hud.Mouse;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(mouse))
            {
                _dragId = id;
                _dragOffset = mouse - new Vector2(x, y);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _dragId == id)
            {
                float newX = mouse.x - _dragOffset.x;
                float newY = mouse.y - _dragOffset.y;
                if (Conf.AutoAlign && (id == 1 || id == 2))
                {
                    if (Conf.AutoCenter)
                    {
                        Conf.Box1Y += newY - y;
                    }
                    else
                    {
                        Conf.Box1X += newX - x;
                        Conf.Box1Y += newY - y;
                    }
                }
                else
                {
                    x = newX;
                    y = newY;
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _dragId == id)
            {
                _dragId = 0;
                _pendingSave = true;
                e.Use();
            }
        }

    }
}
