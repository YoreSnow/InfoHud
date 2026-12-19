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
        /// <summary>9 个判定类目，顺序 = JipperResourcePack 结算判定行（VersionSafe.WriteHitMarginText） 的显示顺序。</summary>
        private sealed class JudgeDotDef
        {
            public string Zh;
            public string En;
            public string[] Margins;
            public Color32 Colour;
        }

        private static readonly JudgeDotDef[] JudgeDots =
        {
            new JudgeDotDef { Zh = "按太快", En = "Overload", Margins = new[] { "FailOverload" }, Colour = new Color32(217, 88, 255, 255) },
            new JudgeDotDef { Zh = "提前", En = "Too Early", Margins = new[] { "TooEarly" }, Colour = new Color32(255, 0, 0, 255) },
            new JudgeDotDef { Zh = "太快", En = "Early", Margins = new[] { "VeryEarly" }, Colour = new Color32(255, 111, 78, 255) },
            new JudgeDotDef { Zh = "稍快", En = "E Perfect", Margins = new[] { "EarlyPerfect" }, Colour = new Color32(160, 255, 78, 255) },
            new JudgeDotDef { Zh = "完美", En = "Perfect", Margins = new[] { "Perfect", "PerfectMinus", "XPerfect", "PerfectPlus", "Auto" }, Colour = new Color32(96, 255, 78, 255) },
            new JudgeDotDef { Zh = "稍慢", En = "L Perfect", Margins = new[] { "LatePerfect" }, Colour = new Color32(160, 255, 78, 255) },
            new JudgeDotDef { Zh = "太慢", En = "Late", Margins = new[] { "VeryLate" }, Colour = new Color32(255, 111, 78, 255) },
            new JudgeDotDef { Zh = "太慢！！", En = "Too Late", Margins = new[] { "TooLate" }, Colour = new Color32(255, 0, 0, 255) },
            new JudgeDotDef { Zh = "错过", En = "Miss", Margins = new[] { "FailMiss" }, Colour = new Color32(217, 88, 255, 255) }
        };

        private static readonly Main.BoxCache _judgeBoxCache = new Main.BoxCache();

        private static readonly int[] _judgeCounts = new int[JudgeDots.Length];

        private static GUIStyle _judgeCountStyle;

        private static int _judgeCountStyleSize = -1;

        private static Font _judgeCountStyleFont;

        private static readonly DotCache _judgeDotCache = new DotCache();

        private static readonly GUIContent[] _judgeCountContent = new GUIContent[JudgeDots.Length];

        private static readonly float[] _judgeCountW = new float[JudgeDots.Length];

        private static GUIStyle _judgeLegendStyle;

        /// <summary>按枚举名从 hitMarginsCount 里取计数（复用 Tuf 的反射计数，两个游戏版本通用）。</summary>
        private static void UpdateJudgeCounts()
        {
            int[] h = null;
            try
            {
                h = Tuf.GetHitMargins();
            }
            catch
            {
                h = null;
            }
            for (int i = 0; i < JudgeDots.Length; i++)
            {
                int sum = 0;
                if (h != null)
                {
                    string[] margins = JudgeDots[i].Margins;
                    for (int j = 0; j < margins.Length; j++)
                    {
                        sum += (int)Tuf.HitCount(h, margins[j]);
                    }
                }
                _judgeCounts[i] = sum;
            }
        }

        /// <summary>判定圆点的颜色 = JipperResourcePack 结算判定行同款的固定社区配色（见 JudgeDots 注释）。</summary>
        private static Color JudgeDotColor(int index)
        {
            return JudgeDots[index].Colour;
        }

        /// <summary>数量数字的样式：字号 0 = 跟随全局字号；字体跟随全局 HUD 字体。</summary>
        private static GUIStyle JudgeCountStyle(int fontSize)
        {
            GUIStyle hud = HudStyle;
            if (hud == null)
            {
                return null;
            }
            int size = Mathf.Max(8, fontSize > 0 ? fontSize : Mathf.RoundToInt(Conf.FontSize));
            if (_judgeCountStyle == null || _judgeCountStyleSize != size || _judgeCountStyleFont != hud.font || _judgeCountStyle.fontStyle != hud.fontStyle)
            {
                _judgeCountStyle = new GUIStyle(hud);
                _judgeCountStyle.fontSize = size;
                _judgeCountStyle.richText = false;
                _judgeCountStyle.wordWrap = false;
                _judgeCountStyle.alignment = TextAnchor.MiddleCenter;
                _judgeCountStyle.padding = new RectOffset(0, 0, 0, 0);
                _judgeCountStyleSize = size;
                _judgeCountStyleFont = hud.font;
            }
            return _judgeCountStyle;
        }

        private sealed class DotCache
        {
            private Texture2D _tex;
            private int _size = -1;

            public Texture2D Get(int size)
            {
                if (size < 2) size = 2;
                if (_tex != null && _size == size)
                {
                    return _tex;
                }
                if (_tex != null)
                {
                    UnityEngine.Object.Destroy(_tex);
                }
                _tex = Build(size);
                _size = size;
                return _tex;
            }

            private static Texture2D Build(int size)
            {
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                Color[] px = new Color[size * size];
                float r = size * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = x + 0.5f - r;
                        float dy = y + 0.5f - r;
                        float a = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                        px[y * size + x] = new Color(1f, 1f, 1f, a);
                    }
                }
                tex.SetPixels(px);
                tex.Apply();
                return tex;
            }
        }

        private static void DrawJudgeDots(bool visible)
        {
            JudgeSettings s = Conf.Judge;
            GUIStyle style = s.Enabled ? JudgeCountStyle(s.FontSize) : null;
            bool want = visible && s.Enabled && style != null;
            if (style == null)
            {
                Vector2 none;
                SlideBegin(10, false, new Rect(s.X, s.Y, 1f, 1f), out none);
                return;
            }
            UpdateJudgeCounts();
            float dot = Mathf.Max(4f, Mathf.Round(s.DotSize));
            float gap = Mathf.Max(0f, Mathf.Round(s.Gap));
            float lineH = Hud.LineHeight(style);
            int fontBase = Mathf.Max(8, s.FontSize > 0 ? s.FontSize : Mathf.RoundToInt(Conf.FontSize));
            float pad = Mathf.Max(6f, Mathf.Round(Mathf.Max(fontBase, Conf.FontSize) * 0.6f));
            float innerGap = s.InnerGap > 0f ? Mathf.Max(0f, Mathf.Round(s.InnerGap)) : Mathf.Max(3f, Mathf.Round(dot * 0.28f));
            for (int i = 0; i < JudgeDots.Length; i++)
            {
                if (_judgeCountContent[i] == null)
                {
                    _judgeCountContent[i] = new GUIContent();
                }
                _judgeCountContent[i].text = _judgeCounts[i] > 9999 ? "9999+" : _judgeCounts[i].ToString();
                _judgeCountW[i] = Mathf.Max(2f, Hud.Measure(_judgeCountContent[i].text, style).x);
            }
            float rowH;
            float autoW;
            float autoH;
            if (!s.Vertical)
            {
                float cellsW = 0f;
                for (int i = 0; i < JudgeDots.Length; i++)
                {
                    cellsW += dot + innerGap + _judgeCountW[i];
                }
                rowH = Mathf.Max(dot, lineH);
                autoW = pad * 2f + cellsW + (JudgeDots.Length - 1) * gap;
                autoH = pad * 2f + rowH;
            }
            else
            {
                float maxCountW = 0f;
                for (int i = 0; i < JudgeDots.Length; i++)
                {
                    if (_judgeCountW[i] > maxCountW)
                    {
                        maxCountW = _judgeCountW[i];
                    }
                }
                rowH = Mathf.Max(dot, lineH);
                autoW = pad * 2f + dot + innerGap + maxCountW;
                autoH = pad * 2f + JudgeDots.Length * rowH + (JudgeDots.Length - 1) * gap;
            }
            float w = s.W > 0f ? Mathf.Max(24f, s.W) : autoW;
            float h = s.H > 0f ? Mathf.Max(12f, s.H) : autoH;
            float offX = (w - autoW) * 0.5f;
            float offY = (h - autoH) * 0.5f;
            Rect rect = new Rect(s.X, s.Y, w, h);
            Vector2 judgeSlide;
            if (!SlideBegin(10, want, rect, out judgeSlide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(10, rect, ref s.X, ref s.Y);
            }
            if (!Hud.CanPaint)
            {
                return;
            }
            rect.position += judgeSlide;

            Hud.Texture(rect, _judgeBoxCache.Get(Hud.Px(w), Hud.Px(h), Hud.Corner(w, h, s.Round), Conf.GlobalBox.Border, Conf.GlobalBox.Fill), s.BgColor);

            Texture2D dotTex = _judgeDotCache.Get(Hud.Px(dot));
            style.alignment = TextAnchor.MiddleLeft;
            float contentX = rect.x + offX + pad;
            float contentY = rect.y + offY + pad;
            float cursorX = contentX;
            for (int i = 0; i < JudgeDots.Length; i++)
            {
                float dotX;
                float dotY;
                Rect labelRect;
                if (!s.Vertical)
                {
                    dotX = cursorX;
                    dotY = contentY + (rowH - dot) * 0.5f;
                    labelRect = new Rect(cursorX + dot + innerGap, contentY + (rowH - lineH) * 0.5f, _judgeCountW[i], lineH);
                    cursorX += dot + innerGap + _judgeCountW[i] + gap;
                }
                else
                {
                    float rowY = contentY + i * (rowH + gap);
                    dotX = contentX;
                    dotY = rowY + (rowH - dot) * 0.5f;
                    labelRect = new Rect(contentX + dot + innerGap, rowY + (rowH - lineH) * 0.5f, _judgeCountW[i], lineH);
                }
                Hud.Texture(new Rect(dotX, dotY, dot, dot), dotTex, JudgeDotColor(i));
                Hud.Label(labelRect, _judgeCountContent[i].text, style, s.TextFollowValue ? Conf.ValueColor : s.TextColor);
            }
        }

        /// <summary>设置页里的判定颜色图例：每个判定一个彩色 ■ + 名字。</summary>
        private static void DrawJudgeLegend()
        {
            if (_judgeLegendStyle == null || _judgeLegendStyle.font != _uiLabel.font)
            {
                _judgeLegendStyle = new GUIStyle(_uiLabel);
                _judgeLegendStyle.richText = true;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < JudgeDots.Length; i++)
            {
                Color c = JudgeDotColor(i);
                if (i > 0)
                {
                    sb.Append("   ");
                }
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(c)).Append(">■ </color>")
                  .Append(Zh ? JudgeDots[i].Zh : JudgeDots[i].En);
            }
            GUILayout.Label(sb.ToString(), _judgeLegendStyle);
        }

        /// <summary>判定统计框的设置项。</summary>
        private static void DrawJudgeSettings()
        {
            Conf.Judge.Enabled = GUILayout.Toggle(Conf.Judge.Enabled, " " + Tr("Enable judgement stats box", "启用判定统计框"), _uiToggle);
            if (!Conf.Judge.Enabled)
            {
                return;
            }
            GUILayout.Label(Tr("Layout", "排列方向"), _uiLabel);
            BeginUiRow();
            JudgeLayoutButton(Tr("Horizontal", "横排"), false);
            JudgeLayoutButton(Tr("Vertical", "竖排"), true);
            EndUiRow();
            GUILayout.Label(Tr("Dot size", "圆点大小") + ": " + Mathf.RoundToInt(Conf.Judge.DotSize), _uiLabel);
            Conf.Judge.DotSize = Mathf.Round(GUILayout.HorizontalSlider(Conf.Judge.DotSize, 4f, 64f));
            GUILayout.Label(Tr("Group gap (between groups)", "组间距（组与组之间）") + ": " + Mathf.RoundToInt(Conf.Judge.Gap), _uiLabel);
            Conf.Judge.Gap = Mathf.Round(GUILayout.HorizontalSlider(Conf.Judge.Gap, 0f, 64f));
            GUILayout.Label(Conf.Judge.InnerGap > 0f
                ? Tr("Dot-number gap (within group)", "组内间距（圆点与数字）") + ": " + Mathf.RoundToInt(Conf.Judge.InnerGap)
                : Tr("Dot-number gap: auto", "组内间距：自动"), _uiLabel);
            Conf.Judge.InnerGap = Mathf.Round(GUILayout.HorizontalSlider(Conf.Judge.InnerGap, 0f, 64f));
            GUILayout.Label(Conf.Judge.FontSize > 0
                ? Tr("Count font size", "数量字号") + ": " + Conf.Judge.FontSize
                : Tr("Count font size: follow global", "数量字号：跟随全局"), _uiLabel);
            Conf.Judge.FontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(Conf.Judge.FontSize, 0f, 100f));
            GUILayout.Label(Conf.Judge.W > 0f
                ? Tr("Box width", "框宽") + ": " + Mathf.RoundToInt(Conf.Judge.W)
                : Tr("Box width: auto", "框宽：自动"), _uiLabel);
            Conf.Judge.W = Mathf.Round(GUILayout.HorizontalSlider(Conf.Judge.W, 0f, 800f));
            GUILayout.Label(Conf.Judge.H > 0f
                ? Tr("Box height", "框高") + ": " + Mathf.RoundToInt(Conf.Judge.H)
                : Tr("Box height: auto", "框高：自动"), _uiLabel);
            Conf.Judge.H = Mathf.Round(GUILayout.HorizontalSlider(Conf.Judge.H, 0f, 400f));
            Conf.Judge.TextFollowValue = GUILayout.Toggle(Conf.Judge.TextFollowValue, " " + Tr("Count color follows global value color", "数量颜色跟随全局数值颜色"), _uiToggle);
            if (!Conf.Judge.TextFollowValue)
            {
                ColorSetting(Tr("Count color", "数量颜色"), ref Conf.Judge.TextColor);
            }
            Conf.Judge.Round = GUILayout.Toggle(Conf.Judge.Round, " " + Tr("Rounded corners", "圆角边框"), _uiToggle);
            ColorSetting(Tr("Background color", "底色"), ref Conf.Judge.BgColor);
            GUILayout.Space(2f);
            DrawJudgeLegend();
            if (GUILayout.Button(Tr("Reset judgement stats box", "重置判定统计框"), _uiButton))
            {
                Conf.Judge.X = 24f;
                Conf.Judge.Y = 940f;
                Conf.Judge.Round = true;
                Conf.Judge.BgColor = Color.white;
                Conf.Judge.InnerGap = 0f;
                Conf.Judge.W = 0f;
                Conf.Judge.H = 0f;
                Conf.Judge.TextFollowValue = true;
                Conf.Judge.TextColor = Color.white;
                RequestSave();
            }
        }

        private static void JudgeLayoutButton(string text, bool vertical)
        {
            Color old = GUI.backgroundColor;
            if (Conf.Judge.Vertical == vertical)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 70f))
            {
                Conf.Judge.Vertical = vertical;
            }
            GUI.backgroundColor = old;
        }

        // ---------- 回放心率与时间 ----------

        /// <summary>InfoHud 的显示是不是**全关了**：按了「隐藏全部」快捷键，或者四个框 / 音乐信息 / 判定统计 / 时间框 / 心率框 / 玩家框 / TUF 框一个个都关掉了。</summary>
        private static bool HudAllOff()
        {
            if (DisplayHidden)
            {
                return true;
            }
            if (Conf.ShowBox1 || Conf.ShowBox2 || Conf.ShowBox3 || Conf.ShowBox4 || Conf.ShowInfo)
            {
                return false;
            }
            if (Conf.Judge.Enabled || Conf.Time.Enabled || Conf.Hr.Enabled || Conf.Player.Enabled || Conf.Tuf.Enabled)
            {
                return false;
            }
            return true;
        }

        private static void UpdateJudgeBar()
        {
            bool restore = !Conf.JudgeBarEnabled
                || (Conf.JudgeBarRestoreWhenHidden && HudAllOff());
            if (Time.frameCount == _judgeBarFrame)
            {
                return;
            }
            _judgeBarFrame = Time.frameCount;
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return;
            }
            scrHitErrorMeter meter = ctrl.errorMeter;
            if (meter == null || meter.wrapperRectTransform == null)
            {
                return;
            }
            float baseY;
            switch (Persistence.hitErrorMeterSize)
            {
                case ErrorMeterSize.Small:
                    baseY = -30f;
                    break;
                case ErrorMeterSize.Large:
                    baseY = -71f;
                    break;
                case ErrorMeterSize.ExtraLarge:
                    baseY = -94f;
                    break;
                default:
                    baseY = -48f;
                    break;
            }
            RectTransform wr = meter.wrapperRectTransform;
            float x = (restore || Conf.JudgeBarCentered) ? 0f : Conf.JudgeBarOffsetX;
            float y = restore ? baseY : baseY + Conf.JudgeBarOffsetY;
            Vector2 pos = wr.anchoredPosition;
            if (pos.x != x || pos.y != y)
            {
                wr.anchoredPosition = new Vector2(x, y);
            }
            float scale = restore ? meter.meterScale : meter.meterScale * Conf.JudgeBarScale;
            if (wr.localScale.x != scale)
            {
                wr.localScale = new Vector3(scale, scale, scale);
            }
        }

        private static void HandleJudgeBarDrag()
        {
            if (Meow.Active || !Conf.JudgeBarEnabled || Conf.Locked || _hudInputBlocked)
            {
                return;
            }
            if (Conf.JudgeBarRestoreWhenHidden && HudAllOff())
            {
                return;
            }
            Event e = Event.current;
            if (e == null)
            {
                return;
            }
            if (e.type == EventType.MouseDrag || e.type == EventType.MouseUp)
            {
                if (_judgeDragId != 6)
                {
                    return;
                }
            }
            else if (e.type != EventType.MouseDown)
            {
                return;
            }
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return;
            }
            scrHitErrorMeter meter = ctrl.errorMeter;
            if (meter == null || meter.wrapperRectTransform == null || !meter.gameObject.activeInHierarchy)
            {
                return;
            }
            int meterId = meter.GetInstanceID();
            if (_meterCanvasOwner != meterId)
            {
                _meterCanvasOwner = meterId;
                _meterCanvas = meter.GetComponentInParent<Canvas>();
            }
            if (_meterCanvas == null)
            {
                return;
            }
            float canvasScale = _meterCanvas.scaleFactor;
            if (canvasScale <= 0f)
            {
                canvasScale = 1f;
            }
            RectTransform wr = meter.wrapperRectTransform;
            Vector2 size = wr.rect.size * (meter.meterScale * Conf.JudgeBarScale) * canvasScale;
            Camera cam = _meterCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _meterCanvas.worldCamera;
            Vector2 screenCenter = RectTransformUtility.WorldToScreenPoint(cam, wr.TransformPoint(wr.rect.center));
            Rect rect = new Rect(screenCenter.x - size.x * 0.5f, (Screen.height - screenCenter.y) - size.y * 0.5f, size.x, size.y);

            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                _judgeDragId = 6;
                _judgeDragMouseX = e.mousePosition.x;
                _judgeDragMouseY = e.mousePosition.y;
                _judgeDragStartX = Conf.JudgeBarOffsetX;
                _judgeDragStartY = Conf.JudgeBarOffsetY;
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _judgeDragId == 6)
            {
                if (!Conf.JudgeBarCentered)
                {
                    Conf.JudgeBarOffsetX = _judgeDragStartX + (e.mousePosition.x - _judgeDragMouseX) / canvasScale;
                }
                Conf.JudgeBarOffsetY = _judgeDragStartY - (e.mousePosition.y - _judgeDragMouseY) / canvasScale;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _judgeDragId == 6)
            {
                _judgeDragId = 0;
                _pendingSave = true;
                e.Use();
            }
        }

    }
}
