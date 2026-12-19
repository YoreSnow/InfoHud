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
        internal static string Label(string text)
        {
            if (Conf.LabelColor != _labelHexColor)
            {
                _labelHexColor = Conf.LabelColor;
                _labelHex = ColorUtility.ToHtmlStringRGBA(Conf.LabelColor);
            }
            return "<color=#" + _labelHex + ">" + text + "</color>";
        }

        internal static string Value(string text)
        {
            if (Conf.ValueColor != _valueHexColor)
            {
                _valueHexColor = Conf.ValueColor;
                _valueHex = ColorUtility.ToHtmlStringRGBA(Conf.ValueColor);
            }
            return "<color=#" + _valueHex + ">" + text + "</color>";
        }

        internal static void OnMeowModeChanged()
        {
            _pendingSave = false;
            _styleFontSize = -1f;
            _styleInfoFontSize = -1f;
            _styleInfoAuthorFontSize = -1f;
            _styleFrame = -1;
            _infoKey = null;
            try { Lyrics.InvalidateTextMetricsForMeow(); } catch { }
            try { Live.InvalidateHeights(); } catch { }
        }

        private static string StripTags(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            {
                return text;
            }
            StringBuilder sb = new StringBuilder(text.Length);
            bool inTag = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inTag)
                {
                    if (c == '>')
                    {
                        inTag = false;
                    }
                }
                else if (c == '<')
                {
                    inTag = true;
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim();
        }

        private static string GetTimeString(float time)
        {
            if (time < 0f) time = 0f;
            int total = (int)time;
            if (total >= 3600)
            {
                return total / 3600 + ":" + (total % 3600 / 60).ToString("00") + ":" + (total % 60).ToString("00");
            }
            return total / 60 + ":" + (total % 60).ToString("00");
        }

        private static void OnFixedGUI(UnityModManager.ModEntry modEntry)
        {
            if (ExportMode)
            {
                return;
            }
            DrawHudFrame(modEntry);
            try { Lyrics.DrawWindow(); } catch (Exception e) { LogErrorOnce("Lyrics.Window", e); }
        }

        /// <summary>导出期间的绘制驱动：LateUpdate 一定跑，而且此时本帧的文本已经算完、还没开始渲染。</summary>
        private static void OnLateUpdate(UnityModManager.ModEntry modEntry, float deltaTime)
        {
            if (ExportMode)
            {
                DrawHudFrame(modEntry);
            }
        }

        /// <summary>一帧的 HUD 绘制。</summary>
        private static void DrawHudFrame(UnityModManager.ModEntry modEntry)
        {
            int prevDepth = GUI.depth;
            UnityModManager.UI ummUi = UnityModManager.UI.Instance;
            if (ummUi != null && ummUi.Opened)
            {
                GUI.depth = 100;
            }
            try
            {
                DrawHudFrameCore(modEntry);
            }
            finally
            {
                GUI.depth = prevDepth;
            }
        }

        private static void DrawHudFrameCore(UnityModManager.ModEntry modEntry)
        {
            if (ExportMode)
            {
                if (_exportDrawFrame == Time.frameCount)
                {
                    return;
                }
                _exportDrawFrame = Time.frameCount;
            }

            UnityModManager.UI ummUi = UnityModManager.UI.Instance;
            _hudInputBlocked = ummUi != null && ummUi.Opened;

            Hud.BeginFrame();

            scrController ctrlNow = scrController.instance;
            bool pausedNow = !ExportMode && ctrlNow != null && ctrlNow.paused;
            bool hudVisible = (!DisplayHidden || ExportMode) && !pausedNow;
            {
                TickSlideIn();
                try
                {
                    if (Time.frameCount != _styleFrame)
                    {
                        _styleFrame = Time.frameCount;
                        EnsureStyle();
                    }
                    Hr.Draw(hudVisible);
                }
                catch (Exception e)
                {
                    Main.LogException("OnFixedGUI.Hr", e);
                }

                try
                {
                    Tuf.Draw(hudVisible);
                }
                catch (Exception e)
                {
                    Main.LogException("OnFixedGUI.Tuf", e);
                }

                try
                {
                    DrawTime(hudVisible);
                    Lyrics.DrawBox(hudVisible);
                    Live.DrawBox(hudVisible);
                }
                catch (Exception e)
                {
                    Main.LogException("OnFixedGUI.Time", e);
                }

                try
                {
                    DrawPlayer(hudVisible);
                }
                catch (Exception e)
                {
                    Main.LogException("OnFixedGUI.Player", e);
                }

            }

            if (!_hasValues)
            {
                return;
            }
            try
            {
                if (Time.frameCount != _styleFrame)
                {
                    _styleFrame = Time.frameCount;
                    EnsureStyle();
                }
                if (Conf.AutoAlign)
                {
                    Conf.Box2Y = Conf.Box1Y;
                    if (Conf.AutoCenter)
                    {
                        Conf.Box1X = (Hud.ScreenW - (_box1W + Conf.BoxGap + _box2W)) * 0.5f;
                        Conf.Box2X = Conf.Box1X + _box1W + Conf.BoxGap;
                    }
                    else
                    {
                        Conf.Box2X = Conf.Box1X + _box1W + Conf.BoxGap;
                    }
                }
                bool hudOn = hudVisible;
                DrawBox(1, hudOn && Conf.ShowBox1, ref Conf.Box1X, ref Conf.Box1Y, _box1W, _box1H, _box1Text, _box1Cache);
                DrawBox(2, hudOn && Conf.ShowBox2, ref Conf.Box2X, ref Conf.Box2Y, _box2W, _box2H, _box2Text, _box2Cache);
                DrawBox(3, hudOn && Conf.ShowBox3, ref Conf.Box3X, ref Conf.Box3Y, _box3W, _box3H, _box3Text, _box3Cache);
                DrawBox4(hudOn && Conf.ShowBox4);
                DrawInfo(hudOn && Conf.ShowInfo && _hasInfo);
                DrawJudgeDots(hudOn && Conf.Judge.Enabled);
                UpdateJudgeBar();
                HandleJudgeBarDrag();
                if (_pendingSave && _dragId == 0)
                {
                    _pendingSave = false;
                    Conf.Save(_entry);
                }
            }
            catch (Exception e)
            {
                LogErrorOnce("OnFixedGUI", e);
            }
        }

        private static void EnsureStyle()
        {
            if (_style != null && Mathf.Approximately(_styleFontSize, Conf.FontSize) && Mathf.Approximately(_styleInfoFontSize, Conf.InfoFontSize) && Mathf.Approximately(_styleInfoAuthorFontSize, Conf.InfoAuthorFontSize) && Mathf.Approximately(_styleBarWidth, Conf.BarWidth) && _styleFontName == (Conf.FontName ?? "") && _styleInfoFontName == (Conf.InfoFontName ?? "") && _styleHudFontStyle == Conf.HudFontStyle)
            {
                return;
            }
            _styleFontSize = Conf.FontSize;
            _styleInfoFontSize = Conf.InfoFontSize;
            _styleInfoAuthorFontSize = Conf.InfoAuthorFontSize;
            _styleBarWidth = Conf.BarWidth;
            _styleFontName = Conf.FontName ?? "";
            _styleInfoFontName = Conf.InfoFontName ?? "";
            _styleHudFontStyle = Conf.HudFontStyle;
            if (_style == null)
            {
                _defaultFont = GUI.skin.label.font;
            }
            _style = new GUIStyle(GUI.skin.label);
            _style.fontSize = Mathf.RoundToInt(Conf.FontSize);
            _style.fontStyle = Conf.HudFontStyle;
            _style.richText = true;
            _style.wordWrap = false;
            _style.alignment = TextAnchor.UpperLeft;
            _style.padding = new RectOffset(0, 0, 0, 0);
            Font userFont = GetUserFont();
            Font hudFont = userFont != null ? userFont : _defaultFont;
            Font infoFont;
            if (Conf.InfoFontName == "@default")
            {
                infoFont = _defaultFont;
            }
            else if (string.IsNullOrEmpty(Conf.InfoFontName))
            {
                infoFont = hudFont;
            }
            else
            {
                infoFont = GetFontByFile(Conf.InfoFontName);
                if (infoFont == null)
                {
                    infoFont = hudFont;
                }
            }
            _style.font = hudFont;
            _infoStyle = new GUIStyle(_style);
            _infoStyle.richText = false;
            _infoStyle.fontSize = Mathf.RoundToInt(Conf.InfoFontSize);
            _infoStyle.normal.textColor = Color.white;
            _infoStyle.font = infoFont;
            _infoStyle2 = new GUIStyle(_infoStyle);
            _infoStyle2.fontSize = Mathf.Max(8, Mathf.RoundToInt(Conf.InfoAuthorFontSize));

            float pad = Mathf.Round(Conf.FontSize * 0.6f);
            float contentW = Mathf.Max(
                Mathf.Max(
                    Hud.Measure("TileBPM | 8888.88", _style).x,
                    Hud.Measure("Tiles | 8888 / 8888", _style).x),
                Mathf.Max(
                    Hud.Measure("Progress | 100.00%", _style).x,
                    Hud.Measure("Attempt | 8888(8888)", _style).x));
            _box1W = Mathf.Ceil(contentW + pad * 2f);
            _box2W = _box1W;
            _box1H = Mathf.Ceil(Hud.LineHeight(_style) * 3f + pad * 2f);
            _box2H = _box1H;
            _box3W = Mathf.Ceil(Mathf.Max(
                Hud.Measure("Judgement | lenient", _style).x,
                Mathf.Max(
                    Hud.Measure("TimingScale | 100%", _style).x,
                    Hud.Measure("Speed | 1.00×", _style).x)) + pad * 2f);
            _box3H = Mathf.Ceil(Hud.LineHeight(_style) * 3f + pad * 2f);
            _box4TimeW = Hud.Measure("88:88", _style).x;
            _box4W = Mathf.Ceil(pad * 2f + _box4TimeW * 2f + Mathf.Round(Conf.FontSize * 0.5f) * 2f + Mathf.Round(Conf.BarWidth));
            _box4H = Mathf.Ceil(Hud.LineHeight(_style) + pad * 2f);
            _infoKey = null;
        }

        // ---------- 框「从屏幕边缘滑入 / 滑出」 ----------
        private sealed class SlideState
        {
            public bool Wanted;
            public bool WantedPrev;
            public float InStart = -1f;
            public float OutStart = -1f;
            public Rect LastRect;
            public bool HasRect;
        }

        /// <summary>每帧在 OnFixedGUI 开头调一次：把「上一帧想显示」滚动一位；滑出跑完的框顺带复位。</summary>
        private static void TickSlideIn()
        {
            if (Time.frameCount == _slideFrame)
            {
                return;
            }
            _slideFrame = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            float outDur = OutDuration;
            foreach (SlideState st in _slideStates.Values)
            {
                st.WantedPrev = st.Wanted;
                st.Wanted = false;
                if (!st.WantedPrev)
                {
                    st.InStart = -1f;
                }
                if (st.OutStart >= 0f && now - st.OutStart >= outDur)
                {
                    st.OutStart = -1f;
                }
            }
        }

        /// <summary>「朝屏幕外」的方向与要走的路程：从框的哪条边离屏幕边最近，就从哪条边进出。</summary>
        private static Vector2 EdgeExit(Rect rect, out float distance)
        {
            float sw = Hud.ScreenW;
            float sh = Hud.ScreenH;
            float dl = rect.x;
            float dr = sw - rect.xMax;
            float dt = rect.y;
            float db = sh - rect.yMax;
            float nearest = Mathf.Min(Mathf.Min(dl, dr), Mathf.Min(dt, db));
            if (dl <= nearest)
            {
                distance = rect.width + 16f;
                return new Vector2(-1f, 0f);
            }
            if (dt <= nearest)
            {
                distance = rect.height + 16f;
                return new Vector2(0f, -1f);
            }
            if (db <= nearest)
            {
                distance = rect.height + 16f;
                return new Vector2(0f, 1f);
            }
            distance = rect.width + 16f;
            return new Vector2(1f, 0f);
        }

        internal static bool SlideBegin(int id, bool want, Rect rect, out Vector2 offset)
        {
            offset = Vector2.zero;
            SlideState st;
            if (!_slideStates.TryGetValue(id, out st))
            {
                st = new SlideState();
                _slideStates[id] = st;
            }
            float now = Time.realtimeSinceStartup;

            if (want)
            {
                st.Wanted = true;
                st.OutStart = -1f;
                if (!st.WantedPrev && st.InStart < 0f && Conf.SlideIn && (_hasValues || st.HasRect)
                    && Time.frameCount > _slideResetFrame && !ExportMode)
                {
                    st.InStart = now;
                }
                st.LastRect = rect;
                st.HasRect = true;
                if (st.InStart < 0f)
                {
                    return true;
                }
                float t = (now - st.InStart) / Mathf.Max(0.05f, InDuration);
                if (t >= 1f)
                {
                    st.InStart = -1f;
                    return true;
                }
                float k = 1f - Mathf.Clamp01(t);
                float remain = k * k * k;
                float dist;
                Vector2 dir = EdgeExit(rect, out dist);
                offset = dir * (dist * remain);
                return true;
            }

            // ---- want == false ----
            if (st.OutStart < 0f)
            {
                if (!st.WantedPrev || !Conf.SlideOut || ExportMode)
                {
                    st.InStart = -1f;
                    return false;
                }
                st.OutStart = now;
                st.InStart = -1f;
            }
            float ot = (now - st.OutStart) / Mathf.Max(0.05f, OutDuration);
            if (ot >= 1f)
            {
                st.OutStart = -1f;
                return false;
            }
            float e = Mathf.Clamp01(ot);
            float gone = e * e * e;
            float d2;
            Vector2 dir2 = EdgeExit(st.HasRect ? st.LastRect : rect, out d2);
            offset = dir2 * (d2 * gone);
            return true;
        }

        private static bool DrawBox(int id, bool want, ref float x, ref float y, float width, float height, string text, BoxCache box)
        {
            Rect rect = new Rect(x, y, width, height);
            Vector2 slide;
            if (!SlideBegin(id, want, rect, out slide))
            {
                return false;
            }
            if (want)
            {
                HandleDrag(id, rect, ref x, ref y);
            }
            if (!Hud.CanPaint)
            {
                return true;
            }
            rect.position += slide;

            float pad = Mathf.Round(Conf.FontSize * 0.6f);
            Hud.Texture(rect, box.Get(Hud.Px(width), Hud.Px(height), Hud.Corner(width, height, Conf.GlobalBox.Round), Conf.GlobalBox.Border, Conf.GlobalBox.Fill), Conf.GlobalBox.BgColor);
            Hud.Label(new Rect(rect.x + pad, rect.y + pad, width - pad * 2f, height - pad * 2f), text, _style, Color.white);
            return true;
        }

        private static void DrawInfo(bool want)
        {
            if ((want ? 1 : 0) != _infoShowState)
            {
                _infoShowState = want ? 1 : 0;
                try
                {
                    Main.Log("[InfoHud] info box " + (want ? "show" : "hide")
                             + " reason=" + (want ? "ok" : (!Conf.ShowInfo ? "ShowInfo-off" : (_hasInfo ? "?" : "no-level-info")))
                             + " showInfo=" + Conf.ShowInfo
                             + " hasInfo=" + _hasInfo
                             + " len=" + (_infoLine1 == null ? 0 : _infoLine1.Length)
                             + " font=" + (Conf.InfoFontName ?? "")
                             + " at=" + Conf.InfoX.ToString("0.#") + "," + Conf.InfoY.ToString("0.#"));
                }
                catch { }
            }

            float pad = Mathf.Round(Conf.InfoFontSize * 0.25f);
            string key = _infoLine1 + "\n" + _infoLine2;
            if (_infoKey != key || _infoSize1 == Vector2.zero)
            {
                _infoKey = key;
                _infoSize1 = Hud.Measure(_infoLine1, _infoStyle);
                _infoSize2 = string.IsNullOrEmpty(_infoLine2) ? Vector2.zero : Hud.Measure(_infoLine2, _infoStyle2);
            }
            Vector2 size1 = _infoSize1;
            Vector2 size2 = _infoSize2;
            float width = Mathf.Max(size1.x, size2.x);
            float height = size1.y + size2.y;
            Rect rect = new Rect(Conf.InfoX, Conf.InfoY, width + pad * 2f, height + pad * 2f);
            Vector2 slide;
            if (!SlideBegin(4, want, rect, out slide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(4, rect, ref Conf.InfoX, ref Conf.InfoY);
            }
            if (!Hud.CanPaint)
            {
                return;
            }
            rect.position += slide;
            DrawInfoLabel(new Rect(rect.x, rect.y, rect.width, size1.y), _infoLine1, _infoStyle);
            if (!string.IsNullOrEmpty(_infoLine2))
            {
                DrawInfoLabel(new Rect(rect.x, rect.y + size1.y, rect.width, size2.y), _infoLine2, _infoStyle2);
            }
        }

        private static void DrawInfoLabel(Rect rect, string text, GUIStyle style)
        {
            if (Conf.InfoShadow)
            {
                Hud.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, style, new Color(0f, 0f, 0f, 0.75f));
            }
            Hud.Label(rect, text, style, Color.white);
        }

        private static void DrawBox4(bool want)
        {
            float width = _box4W;
            float height = _box4H;
            Rect rect = new Rect(Conf.Box4X, Conf.Box4Y, width, height);
            Vector2 slide;
            if (!SlideBegin(5, want, rect, out slide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(5, rect, ref Conf.Box4X, ref Conf.Box4Y);
            }
            if (Conf.Box4Centered)
            {
                Conf.Box4X = (Hud.ScreenW - width) * 0.5f;
                rect.x = Conf.Box4X;
            }
            if (!Hud.CanPaint)
            {
                return;
            }
            rect.position += slide;

            Hud.Texture(rect, _box4Cache.Get(Hud.Px(width), Hud.Px(height), Hud.Corner(width, height, Conf.GlobalBox.Round), Conf.GlobalBox.Border, Conf.GlobalBox.Fill), Conf.GlobalBox.BgColor);

            float pad = Mathf.Round(Conf.FontSize * 0.6f);
            float gap = Mathf.Round(Conf.FontSize * 0.5f);
            float barW = Mathf.Round(Conf.BarWidth);
            float barH = Mathf.Round(Conf.FontSize * 0.55f);
            float timeW = _box4TimeW;
            float lineH = Hud.LineHeight(_style);
            float x = rect.x + pad;
            float y = rect.y + pad;
            Hud.Label(new Rect(x, y, timeW, lineH), _box4CurTime, _style, Color.white);
            x += timeW + gap;
            Rect barArea = new Rect(x, y + (lineH - barH) * 0.5f, barW, barH);
            float p = _mapTotal > 0f ? Mathf.Clamp01(_mapTime / _mapTotal) : 0f;
            DrawProgressBar(barArea, p);
            x += barW + gap;
            Hud.Label(new Rect(x, y, timeW, lineH), _box4TotalTime, _style, Color.white);
        }

        private static void DrawProgressBar(Rect area, float progress)
        {
            Color fill = Conf.BarFillFollowLabel ? Conf.LabelColor : Conf.BarFillColor;
            int w = Hud.Px(area.width);
            int h = Hud.Px(area.height);
            Hud.Texture(area, _barCache.Get(w, h, Conf.BarStyle, fill, Conf.BarEmptyColor, progress), Color.white);
        }

        // ---------- 时间框 ----------

        /// <summary>时间统一成 21:15:55，中英同一套，年月日时分秒都补零。</summary>
        private static string Stamp(DateTime dt)
        {
            return dt.Year.ToString("0000") + "-" + dt.Month.ToString("00") + "-" + dt.Day.ToString("00")
                + " " + dt.Hour.ToString("00") + ":" + dt.Minute.ToString("00") + ":" + dt.Second.ToString("00");
        }

        private static string StampWithZone(DateTime dt, bool showZone)
        {
            string s = Stamp(dt);
            if (showZone)
            {
                s = "(" + ZoneLabel(dt) + ")" + s;
            }
            return s;
        }

        private static bool ReplayStamp(out DateTime dt)
        {
            long wallMs = 0;
            if (Hr.InLevel && Hr.TryReplayClock(_mapTime, out wallMs))
            {
                dt = DateTimeOffset.FromUnixTimeMilliseconds(wallMs).LocalDateTime;
                return true;
            }
            dt = DateTime.Now;
            return false;
        }

        private static string ClockText()
        {
            DateTime dt;
            ReplayStamp(out dt);
            if (!ReplayFeatureOn)
            {
                dt = DateTime.Now;
            }
            return StampWithZone(dt, Conf.Time.ShowZone);
        }

        /// <summary>时区也读本机（含 +5:30 这种半小时时区），例如 UTC+8 / UTC-3:30。</summary>
        private static string ZoneLabel(DateTime local)
        {
            int mins;
            try { mins = Mathf.RoundToInt((float)TimeZoneInfo.Local.GetUtcOffset(local).TotalMinutes); }
            catch { mins = 0; }
            int abs = mins < 0 ? -mins : mins;
            string label = "UTC" + (mins < 0 ? "-" : "+") + (abs / 60);
            if (abs % 60 != 0)
            {
                label += ":" + (abs % 60).ToString("00");
            }
            return label;
        }

        /// <summary>算宽度用的「最宽的样子」：不能按当前这一秒的文字算，否则跨 10 点 / 换年月时框会忽宽忽窄。</summary>
        private static string ClockMask(bool showZone)
        {
            return (showZone ? "(UTC+00:00)" : "") + "8888-88-88 88:88:88";
        }

        /// <summary>时间框可以有自己的字号，这里按字号缓存一个居中的 GUIStyle。</summary>
        internal static GUIStyle SmallBoxStyle(GUIStyle baseStyle, int fontSize)
        {
            int size = Mathf.Max(8, fontSize);
            GUIStyle s = _smallStyle;
            if (s == null || _smallStyleSize != size || s.font != baseStyle.font || s.fontStyle != baseStyle.fontStyle)
            {
                s = new GUIStyle(baseStyle);
                s.fontSize = size;
                s.fontStyle = baseStyle.fontStyle;
                s.richText = false;
                s.wordWrap = false;
                s.alignment = TextAnchor.MiddleCenter;
                s.padding = new RectOffset(0, 0, 0, 0);
                _smallStyle = s;
                _smallStyleSize = size;
            }
            return s;
        }

        /// <summary>文字区：留一点边距，但别把框缩成负数（用户可以把框调得很小）。</summary>
        internal static Rect Inset(Rect rect, float pad)
        {
            float px = Mathf.Min(pad, rect.width * 0.25f);
            float py = Mathf.Min(pad, rect.height * 0.25f);
            return new Rect(rect.x + px, rect.y + py, Mathf.Max(1f, rect.width - px * 2f), Mathf.Max(1f, rect.height - py * 2f));
        }

        private static void DrawTime(bool visible)
        {
            GUIStyle hud = HudStyle;
            bool exportDrawsBoxes = !ExportMode || (ExportReplayBoxes && Hr.ReplayLoaded);
            bool want = visible && Conf.Time.Enabled && (!Conf.Time.OnlyInGame || Hr.InLevel) && hud != null && exportDrawsBoxes;

            _clockText = ClockText();
            GUIStyle style = hud != null ? SmallBoxStyle(hud, Conf.Time.FontSize) : null;
            if (style == null)
            {
                Vector2 none;
                SlideBegin(8, false, new Rect(Conf.Time.X, Conf.Time.Y, 1f, 1f), out none);
                return;
            }
            float pad = Mathf.Round(Mathf.Max(8, Conf.Time.FontSize) * 0.6f);
            float width = Conf.Time.W > 0f
                ? Mathf.Max(24f, Conf.Time.W)
                : Mathf.Ceil(Hud.Measure(ClockMask(Conf.Time.ShowZone), style).x + pad * 2f);
            float height = Conf.Time.H > 0f
                ? Mathf.Max(12f, Conf.Time.H)
                : Mathf.Ceil(Hud.LineHeight(style) + pad * 2f);
            float x = Conf.Time.X;
            float y = Conf.Time.Y;
            Rect rect = new Rect(x, y, width, height);
            Vector2 slide;
            if (!SlideBegin(8, want, rect, out slide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(8, rect, ref x, ref y);
                Conf.Time.X = x;
                Conf.Time.Y = y;
            }
            if (!Hud.CanPaint)
            {
                return;
            }
            rect.position += slide;

            Hud.Texture(rect, _timeCache.Get(Hud.Px(width), Hud.Px(height), Hud.Corner(width, height, Conf.GlobalBox.Round), Conf.GlobalBox.Border, Conf.GlobalBox.Fill), Conf.GlobalBox.BgColor);
            Hud.Label(Inset(rect, pad), _clockText, style, Conf.ValueColor);
        }

        private static GameObject FindGameInfoObject()
        {
            if (scrController.instance != null && scrController.instance.txtLevelName != null)
            {
                return scrController.instance.txtLevelName.gameObject;
            }
            if (scrUIController.instance != null && scrUIController.instance.txtLevelName != null)
            {
                return scrUIController.instance.txtLevelName.gameObject;
            }
            return null;
        }

        private static void RestoreGameInfo()
        {
            if (!_gameInfoHidden)
            {
                return;
            }
            _gameInfoHidden = false;
            GameObject gameInfo = FindGameInfoObject();
            if (gameInfo != null && !gameInfo.activeSelf)
            {
                gameInfo.SetActive(true);
            }
        }

        private static void UpdateGameInfoVisibility()
        {
            if (!_gameInfoHidden && (!Conf.ShowInfo || !Conf.HideGameInfo))
            {
                return;
            }
            GameObject gameInfo = FindGameInfoObject();
            if (gameInfo == null)
            {
                return;
            }
            if (Conf.ShowInfo && Conf.HideGameInfo && _hasInfo)
            {
                if (gameInfo.activeSelf)
                {
                    gameInfo.SetActive(false);
                    _gameInfoHidden = true;
                }
            }
            else if (_gameInfoHidden && !gameInfo.activeSelf)
            {
                gameInfo.SetActive(true);
                _gameInfoHidden = false;
            }
        }

    }
}
