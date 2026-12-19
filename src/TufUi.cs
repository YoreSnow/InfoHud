using System;
using System.Collections.Generic;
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

    /// <summary>TUF 信息的 IMGUI 绘制：框本体、版本按钮行、设置页那一节。</summary>
    public static partial class Tuf
    {

        /// <summary>只在「画 / 不画」发生切换时记一行日志。</summary>
        private static void LogDrawState(bool drawing, string reason)
        {
            if (_drawLogged == drawing)
            {
                return;
            }
            _drawLogged = drawing;
            try
            {
                scrController c = scrController.instance;
                scrLevelMaker lm = scrLevelMaker.instance;
                Log("TUF box " + (drawing ? "show" : "hide")
                    + " reason=" + reason
                    + " scnGame=" + (scnGame.instance != null)
                    + " ctrl=" + (c != null)
                    + " gameworld=" + (c != null && c.gameworld)
                    + " editor=" + ADOBase.isLevelEditor
                    + " paused=" + (c != null && c.paused)
                    + " custom=" + (ADOBase.customLevel != null)
                    + " floors=" + (lm != null && lm.listFloors != null ? lm.listFloors.Count : -1));
            }
            catch
            {
            }
        }

        public static void Draw(bool visible)
        {
            GUIStyle style = Main.HudStyle;
            bool ok = _entry != null && _entry.Id > 0;
            bool want = visible
                && Main.Conf.Tuf.Enabled
                && InLevel
                && scnGame.instance != null
                && style != null
                && (ok || !Main.Conf.Tuf.HideWhenUnmatched);
            if (!want)
            {
                string reason = !Main.Conf.Tuf.Enabled ? "disabled"
                    : (!visible ? "hud-hidden"
                    : (!InLevel ? "not-in-level"
                    : (scnGame.instance == null ? "no-scnGame"
                    : (style == null ? "no-style" : "unmatched"))));
                LogDrawState(false, reason);
            }
            else
            {
                LogDrawState(true, "ok");
            }
            if (style == null)
            {
                Vector2 none;
                Main.SlideBegin(9, false, new Rect(Main.Conf.Tuf.X, Main.Conf.Tuf.Y, 1f, 1f), out none);
                return;
            }
            float pad = Mathf.Round(Main.Conf.FontSize * 0.6f);
            int lines = VisibleLines();
            float width = Mathf.Max(80f, Main.Conf.Tuf.W);
            GUIStyle msgStyle = MsgStyle(style);
            float msgW = Mathf.Max(40f, width - pad * 2f);
            float msgH = _msgOnly ? Mathf.Max(Hud.LineHeight(style), Hud.CalcHeight(_msgDraw ?? "", msgStyle, msgW)) : 0f;
            // Version buttons are hidden once a version has been confirmed.
            int altRows = (Main.Conf.Tuf.InLevelPicker && _ambiguous && _alts.Count > 1) ? Mathf.Min(_alts.Count, 8) : 0;
            float rowH = altRows > 0 ? AltRowHeight(style, pad) : 0f;
            float rowsGap = altRows > 0 ? Mathf.Round(pad * 0.5f) : 0f;
            float contentH = _msgOnly ? msgH : Hud.LineHeight(style) * lines;
            float minHeight = pad * 2f + contentH + rowsGap + altRows * rowH;
            float height = Mathf.Max(minHeight, Main.Conf.Tuf.H);
            Rect rect = new Rect(Main.Conf.Tuf.X, Main.Conf.Tuf.Y, width, height);
            float rowsTop = rect.y + pad + contentH + rowsGap;
            Vector2 slide;
            if (!Main.SlideBegin(9, want, rect, out slide))
            {
                return;
            }
            if (want && _retryClickable && Event.current != null
                && Event.current.type == EventType.MouseDown && Event.current.button == 0
                && rect.Contains(Event.current.mousePosition))
            {
                _retryClickable = false;
                _lastRetryHint = false;
                _retriedOnce = false;
                ForceSearch();
                Event.current.Use();
                return;
            }
            if (want && altRows > 0 && HandleAltRowClick(rect.x + pad, rowsTop, width - pad * 2f, rowH, altRows))
            {
                return;
            }
            if (want)
            {
                float tx = Main.Conf.Tuf.X;
                float ty = Main.Conf.Tuf.Y;
                Main.HandleDrag(9, rect, ref tx, ref ty);
                Main.Conf.Tuf.X = tx;
                Main.Conf.Tuf.Y = ty;
            }
            if (!Hud.CanPaint)
            {
                return;
            }

            rect.position += slide;
            rowsTop += slide.y;

            Hud.Texture(rect, _boxCache.Get(Hud.Px(width), Hud.Px(height),
                Hud.Corner(width, height, Main.Conf.GlobalBox.Round), Main.Conf.GlobalBox.Border,
                Main.Conf.GlobalBox.Fill), Main.Conf.GlobalBox.BgColor);

            // While sliding out, the entry is already cleared but the drawn text is still the previous
            // frame's, so keep the last icon too. Only used when the box is going away (want == false).
            Texture2D icon = null;
            if (!_msgOnly)
            {
                if (ok)
                {
                    icon = GetIcon(_entry.DiffName);
                    if (icon != null)
                    {
                        _lastIcon = icon;
                    }
                }
                else if (!want)
                {
                    icon = _lastIcon;
                }
            }
            float textRight = rect.x + width - pad;
            if (icon != null)
            {
                float iconH = Mathf.Min(height - pad * 2f, Hud.LineHeight(style) * 4f) * Mathf.Max(0.2f, Main.Conf.Tuf.IconScale);
                float iconW = iconH * ((float)icon.width / Mathf.Max(1, icon.height));
                float maxIconW = width * 0.35f;
                if (iconW > maxIconW)
                {
                    iconW = maxIconW;
                    iconH = iconW * ((float)icon.height / Mathf.Max(1, icon.width));
                }
                Rect iconRect = new Rect(rect.x + width - pad - iconW, rect.y + (height - iconH) * 0.5f, iconW, iconH);
                Hud.Texture(iconRect, icon, Color.white, ScaleMode.ScaleToFit, true);
                textRight = iconRect.x - pad;
            }

            float lineH = Hud.LineHeight(style);
            if (_msgOnly)
            {
                Hud.Label(new Rect(rect.x + pad, rect.y + pad, msgW, contentH), _msgDraw ?? "", msgStyle, Color.white);
            }
            else
            {
                for (int i = 0; i < lines; i++)
                {
                    float y = rect.y + pad + i * lineH;
                    Hud.Label(new Rect(rect.x + pad, y, textRight - rect.x - pad, lineH), _linesDraw[i] ?? "-", style, Color.white);
                }
            }
            if (altRows > 0)
            {
                DrawAltRows(rect.x + pad, rowsTop, width - pad * 2f, rowH, altRows, style);
            }
        }

        /// <summary>复制一份带自动换行的样式，绝不改动共享的 Main.HudStyle。</summary>
        private static GUIStyle MsgStyle(GUIStyle baseStyle)
        {
            if (_msgStyle == null)
            {
                _msgStyle = new GUIStyle(baseStyle);
            }
            else
            {
                _msgStyle.font = baseStyle.font;
                _msgStyle.fontSize = baseStyle.fontSize;
                _msgStyle.fontStyle = baseStyle.fontStyle;
                _msgStyle.alignment = baseStyle.alignment;
                _msgStyle.richText = baseStyle.richText;
                _msgStyle.normal.textColor = baseStyle.normal.textColor;
            }
            _msgStyle.wordWrap = true;
            _msgStyle.clipping = TextClipping.Clip;
            return _msgStyle;
        }

        /// <summary>框里那一行版本按钮有多高。</summary>
        private static float AltRowHeight(GUIStyle style, float pad)
        {
            float lh = Hud.LineHeight(style);
            return Mathf.Max(lh + 2f, lh + Mathf.Round(pad * 0.5f));
        }

        /// <summary>版本按钮的文字样式：与歌词对齐窗口的按钮一致，居中且跟随 HUD 字体。</summary>
        private static GUIStyle AltRowStyle(GUIStyle baseStyle)
        {
            if (_altRowStyle == null)
            {
                _altRowStyle = new GUIStyle(GUI.skin.label);
            }
            _altRowStyle.font = baseStyle.font;
            _altRowStyle.fontSize = baseStyle.fontSize;
            _altRowStyle.fontStyle = FontStyle.Normal;
            _altRowStyle.alignment = TextAnchor.MiddleCenter;
            _altRowStyle.wordWrap = false;
            _altRowStyle.clipping = TextClipping.Clip;
            _altRowStyle.richText = false;
            _altRowStyle.padding = new RectOffset(6, 6, 0, 0);
            _altRowStyle.margin = new RectOffset(0, 0, 0, 0);
            _altRowStyle.normal.textColor = _altRowText;
            return _altRowStyle;
        }

        /// <summary>版本行显示 TUF 编号与论坛标题。</summary>
        private static string AltRowLabel(AltEntry a)
        {
            if (a == null)
            {
                return "";
            }
            string name = a.Name;
            if (string.IsNullOrEmpty(name))
            {
                name = a.Suffix;
            }
            name = name == null ? "" : name.Trim();
            return "#" + a.Id + (name.Length > 0 ? " " + name : "");
        }

        /// <summary>白色圆角蒙版；颜色由 Hud.Texture 的 color 上色。</summary>
        private static Texture2D AltRowMask(float width, float height)
        {
            int pw = Hud.Px(width);
            int ph = Hud.Px(height);
            int rad = Mathf.Min(Mathf.RoundToInt(5f * Hud.Scale), Mathf.Min(pw, ph) / 2);
            long key = ((long)(pw & 0xFFFF) << 32) | ((long)(ph & 0xFFFF) << 16) | (long)(rad & 0xFFFF);
            Texture2D tex;
            if (_altRowMasks.TryGetValue(key, out tex) && tex != null)
            {
                return tex;
            }
            if (_altRowMasks.Count >= 64)
            {
                foreach (Texture2D old in _altRowMasks.Values)
                {
                    if (old != null) UnityEngine.Object.Destroy(old);
                }
                _altRowMasks.Clear();
            }
            tex = BuildAltRowMask(pw, ph, rad);
            _altRowMasks[key] = tex;
            return tex;
        }

        private static Texture2D BuildAltRowMask(int w, int h, int radius)
        {
            if (w < 1) w = 1;
            if (h < 1) h = 1;
            Color32[] px = new Color32[w * h];
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            float rr = Mathf.Min(radius, Mathf.Min(w, h) * 0.5f);
            float halfW = cx - rr;
            float halfH = cy - rr;
            for (int yy = 0; yy < h; yy++)
            {
                for (int xx = 0; xx < w; xx++)
                {
                    float dx = Mathf.Max(Mathf.Abs(xx + 0.5f - cx) - halfW, 0f);
                    float dy = Mathf.Max(Mathf.Abs(yy + 0.5f - cy) - halfH, 0f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) - rr;
                    float a = Mathf.Clamp01(0.5f - d);
                    px[yy * w + xx] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>用歌词对齐窗口按钮的圆角底色与居中文字绘制版本行。</summary>
        private static void DrawAltRows(float x, float rowsTop, float rowW, float rowH, int rows, GUIStyle style)
        {
            GUIStyle rowStyle = AltRowStyle(style);
            for (int i = 0; i < rows && i < _alts.Count; i++)
            {
                AltEntry a = _alts[i];
                Rect row = new Rect(x, rowsTop + i * rowH, rowW, rowH);
                Texture2D mask = AltRowMask(rowW, rowH);
                bool hover = row.Contains(Hud.Mouse);
                Hud.Texture(row, mask, hover ? _altRowBgHover : _altRowBg);
                Hud.Label(row, AltRowLabel(a), rowStyle, _altRowText);
            }
        }

        /// <summary>版本按钮的点击判定。</summary>
        private static bool HandleAltRowClick(float x, float rowsTop, float rowW, float rowH, int rows)
        {
            Event e = Event.current;
            if (e == null || e.type != EventType.MouseDown || e.button != 0)
            {
                return false;
            }
            Vector2 mouse = Hud.Mouse;
            for (int i = 0; i < rows; i++)
            {
                if (!new Rect(x, rowsTop + i * rowH, rowW, rowH).Contains(mouse))
                {
                    continue;
                }
                e.Use();
                if (i < _alts.Count)
                {
                    Log("TUF in-level version pick #" + _alts[i].Id);
                    StartBind(_alts[i].Id);
                }
                return true;
            }
            return false;
        }

        /// <summary>整框只显示一条消息时用的文本（搜索中 / 未找到 / 多版本提示）。</summary>
        private static void SetMessage(string text)
        {
            bool only = !string.IsNullOrEmpty(text);
            string raw = only ? text : "";
            string draw = Main.Value(raw);
            if (_msgOnly != only || _msgRaw != raw || _msgDraw != draw)
            {
                _msgOnly = only;
                _msgRaw = raw;
                _msgDraw = draw;
                _linesDrawDirty = true;
            }
        }

        /// <summary>检测到多版本时的提示文本（唯一会显示的那一条）。</summary>
        private static string NoticeText()
        {
            if (!Main.Conf.Tuf.ShowVersionHint || !_ambiguous || _alts.Count <= 1)
            {
                return "";
            }
            if (Main.Conf.Tuf.InLevelPicker)
            {
                return "⚠ " + Main.Tr(
                    "This chart has " + _alts.Count + " TUF versions (limited / unlimited ...) - click the one you want right below",
                    "这张谱在 TUF 上有 " + _alts.Count + " 个版本（限制 / 无限制等），在下面直接点你要的那个");
            }
            return "⚠ " + Main.Tr(
                "This chart has " + _alts.Count + " TUF versions (limited / unlimited ...) - pick one in the mod settings",
                "这张谱在 TUF 上有 " + _alts.Count + " 个版本（限制 / 无限制等），请到 mod 设置里选一个");
        }

        /// <summary>正常模式下要画几行。</summary>
        private static int VisibleLines()
        {
            if (_msgOnly)
            {
                return 0;
            }
            return 4;
        }

        private static void RefreshLines()
        {
            bool ok = _entry != null && _entry.Id > 0;
            bool retryHint = _retryClickable;
            if (!ok)
            {
                if (_linesEntryId != -1)
                {
                    _linesEntryId = -1;
                    _lines[0] = "";
                    _lines[1] = "-";
                    _lines[2] = "-";
                    _lines[3] = "-";
                    _lines[4] = "-";
                    _linesDrawDirty = true;
                }
                string status = string.IsNullOrEmpty(_status) ? Main.Tr("Loading...", "加载中...") : _status;
                if (_lines[0] != status)
                {
                    _lines[0] = status;
                    _linesDrawDirty = true;
                }
                SetMessage(status);
                _lastRetryHint = retryHint;
                return;
            }
            if (_linesEntryId != _entry.Id)
            {
                _linesEntryId = _entry.Id;
                _lastShownScore = double.NaN;
                _lines[0] = _entry.Id.ToString();
                _lines[1] = !string.IsNullOrEmpty(_entry.DiffName) ? _entry.DiffName : ("#" + _entry.DiffId);
                _lines[2] = _entry.BaseScore > 0 ? _entry.BaseScore.ToString("0.##") : (_entry.DiffBaseScore > 0 ? _entry.DiffBaseScore.ToString("0.##") : "0");
                _lines[4] = retryHint ? RetryHintText() : NoticeText();
                _lastRetryHint = retryHint;
                _linesDrawDirty = true;
            }
            else if (retryHint != _lastRetryHint)
            {
                _lastRetryHint = retryHint;
                _lines[4] = retryHint ? RetryHintText() : NoticeText();
                _linesDrawDirty = true;
            }
            // 分数每帧重算，和判定 / XACC 保持同步（不做节流）。
            double score;
            double xacc;
            ComputeScore(out score, out xacc);
            bool allowed = ScoreAllowed();
            bool showXacc = Main.Conf.Tuf.ShowXacc;
            if (score != _lastShownScore || xacc != _lastShownXacc || (allowed ? 1 : 0) != _lastShownAllowed || showXacc != _lastShownShowXacc)
            {
                _lastShownScore = score;
                _lastShownXacc = xacc;
                _lastShownAllowed = allowed ? 1 : 0;
                _lastShownShowXacc = showXacc;
                if (!allowed)
                {
                    _lines[3] = "×";
                }
                else if (showXacc)
                {
                    _lines[3] = score.ToString("0.##") + " (" + (xacc * 100).ToString("0.00") + "%)";
                }
                else
                {
                    _lines[3] = score.ToString("0.##");
                }
                _linesDrawDirty = true;
            }
            bool useScoreLabel = Main.Conf.Tuf.UseScoreLabel;
            if (useScoreLabel != _lastScoreLabel)
            {
                _lastScoreLabel = useScoreLabel;
                _lineLabels[2] = useScoreLabel ? "Base Score" : "Base PP";
                _lineLabels[3] = useScoreLabel ? "Score" : "PP";
                _linesDrawDirty = true;
            }
            string notice = NoticeText();
            if (notice != _lastNotice)
            {
                _lastNotice = notice;
                _lines[4] = notice;
                _linesDrawDirty = true;
            }
            SetMessage(notice);
            if (_linesDrawDirty || _linesDrawLabelColor != Main.Conf.LabelColor || _linesDrawValueColor != Main.Conf.ValueColor)
            {
                _linesDrawLabelColor = Main.Conf.LabelColor;
                _linesDrawValueColor = Main.Conf.ValueColor;
                bool matched = _entry != null && _entry.Id > 0;
                for (int i = 0; i < 5; i++)
                {
                    if (i == 4)
                    {
                        _linesDraw[i] = Main.Value(_lines[i] ?? "-");
                    }
                    else if (i == 0 && !matched)
                    {
                        _linesDraw[i] = Main.Value(_lines[i] ?? "-");
                    }
                    else
                    {
                        _linesDraw[i] = Main.Label(_lineLabels[i]) + " | " + Main.Value(_lines[i] ?? "-");
                    }
                }
                _linesDrawDirty = false;
            }
            if (Main.Conf.Tuf.DebugLog && Math.Abs(xacc - _lastLoggedXacc) > 0.002f && Time.realtimeSinceStartup - _scoreLogTime > 0.15f)
            {
                _lastLoggedXacc = (float)xacc;
                _scoreLogTime = Time.realtimeSinceStartup;
                Log("TUF score trace: xacc=" + (xacc * 100).ToString("0.00") + "% score=" + score.ToString("0.##") + " hits=" + _lastHitCount + " allowed=" + allowed);
            }
        }

    }
}
