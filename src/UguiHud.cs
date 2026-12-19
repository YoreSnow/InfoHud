using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace InfoHud
{
    /// <summary>uGUI 后端。</summary>
    internal sealed class UguiPainter : IHudPainter
    {
        private sealed class Slot
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Img;
            public GameObject TextGo;
            public RectTransform TextRect;
            public Text Txt;
            public int DrawnFrame = -1;
            public Texture Tex;
            public Sprite Sprite;
            public string TextValue;
            public int FontPx = -1;
            public Font Font;
            public FontStyle FontStyle;
            public TextAnchor Anchor;
            public bool Rich;
            public bool Wrap;
            public bool Clip;
            public Color ImgColor = new Color(-1f, -1f, -1f, -1f);
            public Color TxtColor = new Color(-1f, -1f, -1f, -1f);
            public int PadSig = int.MinValue;
            public float Ppum = -1f;
        }

        private readonly RectTransform _root;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly Dictionary<Texture, Sprite> _plainSprites = new Dictionary<Texture, Sprite>();
        private readonly Dictionary<Texture, Sprite> _slicedSprites = new Dictionary<Texture, Sprite>();
        private readonly TextGenerator _generator = new TextGenerator();

        private int _cursor;
        private int _frame = -1;
        private int _previousFrame = -1;
        private bool _fontLogged;

        // ---------------- 字体回退----------------
        private static Font _cjkFallback;
        private static bool _cjkFallbackTried;
        private static readonly List<Font> _warmed = new List<Font>();
        /// <summary>字体 → 探针结果位掩码（ProbeLatin / ProbeCjk）。</summary>
        private static readonly Dictionary<Font, int> _probeCache = new Dictionary<Font, int>();
        private const int ProbeLatin = 1;
        private const int ProbeCjk = 2;
        private const int ProbeSize = 32;
        private static Font _fallbackLogged;
        private static Font _defaultFont;

        // ---------------- 字体接管 / 逐字回退----------------
        /// <summary>样式里挂的 Font（可能 uGUI 用不了）→ 实际能画的 Font（多半是同一个）。</summary>
        private static readonly Dictionary<Font, Font> _resolvedFonts = new Dictionary<Font, Font>();
        /// <summary>字体 → (字符 → 能不能画)。</summary>
        private static readonly Dictionary<Font, Dictionary<char, bool>> _charCache =
            new Dictionary<Font, Dictionary<char, bool>>();
        /// <summary>字体 → 「必然缺字」的字符宽度（U+0378 是未分配码位，任何字体都没有）。</summary>
        private static readonly Dictionary<Font, float> _missingWidth = new Dictionary<Font, float>();
        /// <summary>样式 → 去掉内边距的克隆（分段画时每段自己定位，内边距由调用方加）。</summary>
        private static readonly Dictionary<GUIStyle, GUIStyle> _bareStyles = new Dictionary<GUIStyle, GUIStyle>();
        private static string[] _installedFonts;
        private static bool _installedFontsTried;

        internal UguiPainter(RectTransform root)
        {
            _root = root;
        }

        public string Name
        {
            get { return "uGUI"; }
        }

        /// <summary>uGUI 不需要等 Repaint pass —— 但我们是挂在 OnGUI 里驱动的，保持和 IMGUI 一致的节流。</summary>
        public bool CanPaint
        {
            get { return Event.current == null || Event.current.type == EventType.Repaint; }
        }

        internal static Font DefaultFont
        {
            get
            {
                if (_defaultFont != null)
                {
                    return _defaultFont;
                }
                _defaultFont = Main.DefaultHudFont;
                if (_defaultFont == null)
                {
                    try { _defaultFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
                }
                if (_defaultFont == null)
                {
                    try { _defaultFont = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
                }
                return _defaultFont;
            }
        }

        /// <summary>系统里的中日韩字体（建一次，缓存）。</summary>
        internal static Font CjkFallback
        {
            get
            {
                if (_cjkFallbackTried)
                {
                    return _cjkFallback;
                }
                _cjkFallbackTried = true;
                try
                {
                    _cjkFallback = Font.CreateDynamicFontFromOSFont(new[]
                    {
                        "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "SimSun",
                        "Noto Sans CJK SC", "Source Han Sans SC", "Arial Unicode MS"
                    }, 24);
                    if (_cjkFallback != null && (Probe(_cjkFallback) & ProbeCjk) == 0)
                    {
                        Main.Log("[uGUI] 系统 CJK 字体不可用（" + SafeName(_cjkFallback) + "）→ 缺字形的文字只能原样交给 Unity");
                        _cjkFallback = null;
                    }
                    else if (_cjkFallback != null)
                    {
                        Main.Log("[uGUI] CJK 回退字体 = " + SafeName(_cjkFallback));
                    }
                }
                catch (System.Exception e)
                {
                    Main.LogException("UguiPainter.CjkFallback", e);
                    _cjkFallback = null;
                }
                return _cjkFallback;
            }
        }

        private static string SafeName(Font font)
        {
            try { return font != null && !string.IsNullOrEmpty(font.name) ? font.name : "?"; }
            catch { return "?"; }
        }

        /// <summary>实测这个字体能画出什么（位掩码：Latin / CJK）。</summary>
        private static int Probe(Font font)
        {
            if (font == null)
            {
                return 0;
            }
            int cached;
            if (_probeCache.TryGetValue(font, out cached))
            {
                return cached;
            }
            int result = 0;
            try
            {
                if (!FontIsUsable(font))
                {
                    Main.Log("[uGUI] 字体探针 \"" + SafeName(font) + "\": 材质/图集为空 → uGUI 根本画不出来，整串换字体");
                    _probeCache[font] = 0;
                    return 0;
                }
                float a = MeasureProbe(font, "A");
                float cjk = MeasureProbe(font, "\u4e2d");
                if (a > ProbeSize * 0.25f) result |= ProbeLatin;
                if (cjk > ProbeSize * 0.25f) result |= ProbeCjk;
                Main.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "[uGUI] 字体探针 \"{0}\": A={1:0.#}px 中={2:0.#}px → {3}",
                    SafeName(font), a, cjk,
                    result == (ProbeLatin | ProbeCjk) ? "可画中日韩"
                        : result == ProbeLatin ? "只能画拉丁（缺中日韩字形，会整串换字体）"
                        : "画不出任何字（uGUI 用不了这套字体，整串换字体）"));
            }
            catch (System.Exception e)
            {
                Main.LogException("UguiPainter.Probe", e);
                result = ProbeLatin | ProbeCjk;
            }
            _probeCache[font] = result;
            return result;
        }

        /// <summary>硬检查：这套字体在 uGUI 里到底有没有可用图集。</summary>
        private static bool FontIsUsable(Font font)
        {
            if (font == null)
            {
                return false;
            }
            try
            {
                if (font.dynamic)
                {
                    font.RequestCharactersInTexture("A\u4e2d", ProbeSize, FontStyle.Normal);
                }
                var material = font.material;
                if (material == null)
                {
                    return false;
                }
                var texture = material.mainTexture;
                if (texture == null || texture.width <= 1 || texture.height <= 1)
                {
                    return false;
                }
                return true;
            }
            catch
            {
                return true;
            }
        }

        private static float MeasureProbe(Font font, string sample)
        {
            var st = new TextGenerationSettings();
            st.font = font;
            st.color = Color.white;
            st.fontSize = ProbeSize;
            st.fontStyle = FontStyle.Normal;
            st.richText = false;
            st.lineSpacing = 1f;
            st.scaleFactor = 1f;
            st.textAnchor = TextAnchor.UpperLeft;
            st.alignByGeometry = false;
            st.resizeTextForBestFit = false;
            st.updateBounds = true;
            st.generateOutOfBounds = true;
            st.generationExtents = new Vector2(400f, 160f);
            st.horizontalOverflow = HorizontalWrapMode.Overflow;
            st.verticalOverflow = VerticalWrapMode.Overflow;
            st.pivot = new Vector2(0f, 1f);
            var generator = new TextGenerator();
            float w = generator.GetPreferredWidth(sample, st);
            float h = generator.GetPreferredHeight(sample, st);
            return Mathf.Min(w, h < 1f ? 0f : w);
        }

        private static void WarmUp(Font font)
        {
            if (font == null)
            {
                return;
            }
            for (int i = 0; i < _warmed.Count; i++)
            {
                if (ReferenceEquals(_warmed[i], font)) return;
            }
            _warmed.Add(font);
            try
            {
                if (font.dynamic)
                {
                    font.RequestCharactersInTexture("A中", 24, FontStyle.Normal);
                }
            }
            catch { }
        }

        /// <summary>样式里挂的字体 → **uGUI 真能画**的字体。</summary>
        private static Font PickPrimary(GUIStyle style)
        {
            Font preferred = style.font != null ? style.font : DefaultFont;
            Font resolved = ResolveFont(preferred);
            WarmUp(resolved);
            return resolved;
        }

        private static Font ResolveFont(Font font)
        {
            if (font == null)
            {
                return DefaultFont;
            }
            Font cached;
            if (_resolvedFonts.TryGetValue(font, out cached))
            {
                return cached;
            }
            Font result = font;
            if ((Probe(font) & ProbeLatin) == 0)
            {
                Font os = CreateFromOs(font);
                if (os != null)
                {
                    result = os;
                }
            }
            _resolvedFonts[font] = result;
            return result;
        }

        /// <summary>拿「文件名 → 字体家族名」去系统已安装字体里找，找到就重建成动态字体。</summary>
        private static Font CreateFromOs(Font font)
        {
            string name = Hud.FontSourceOf(font);
            if (string.IsNullOrEmpty(name))
            {
                name = SafeName(font);
            }
            if (string.IsNullOrEmpty(name) || name == "?")
            {
                return null;
            }
            string stem;
            try { stem = System.IO.Path.GetFileNameWithoutExtension(name); }
            catch { stem = name; }
            if (string.IsNullOrEmpty(stem))
            {
                return null;
            }

            List<string> candidates = FontNameCandidates(stem);
            string[] installed = InstalledFonts();
            for (int c = 0; c < candidates.Count; c++)
            {
                string candidate = candidates[c];
                string match = MatchInstalled(installed, candidate);
                string[] tries = match != null && !string.Equals(match, candidate, System.StringComparison.OrdinalIgnoreCase)
                    ? new[] { match, candidate }
                    : new[] { candidate };
                for (int t = 0; t < tries.Length; t++)
                {
                    Font made = null;
                    try { made = Font.CreateDynamicFontFromOSFont(tries[t], ProbeSize); }
                    catch { }
                    if (made != null && (Probe(made) & ProbeLatin) != 0)
                    {
                        Main.Log("[uGUI] 字体 \"" + name + "\" 在 uGUI 里建不出图集 → 按系统字体名 \""
                                 + tries[t] + "\" 重载成功（" + SafeName(made) + "）");
                        return made;
                    }
                }
            }
            Main.Log("[uGUI] 字体 \"" + name + "\" 在 uGUI 里建不出图集，系统里也找不到同名字体 → 交给逐字回退");
            return null;
        }

        /// <summary>文件名 → 候选字体名。</summary>
        private static List<string> FontNameCandidates(string stem)
        {
            var list = new List<string>();
            AddName(list, stem);
            string[] tokens = stem.Split(new[] { ' ', '_', '-' }, System.StringSplitOptions.RemoveEmptyEntries);
            for (int count = tokens.Length - 1; count >= 1; count--)
            {
                AddName(list, string.Join(" ", tokens, 0, count).Trim());
            }
            return list;
        }

        private static void AddName(List<string> list, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], name, System.StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(name);
        }

        private static string[] InstalledFonts()
        {
            if (_installedFontsTried)
            {
                return _installedFonts;
            }
            _installedFontsTried = true;
            try { _installedFonts = Font.GetOSInstalledFontNames(); }
            catch { _installedFonts = new string[0]; }
            return _installedFonts;
        }

        private static string MatchInstalled(string[] installed, string candidate)
        {
            if (installed == null || installed.Length == 0)
            {
                return null;
            }
            for (int i = 0; i < installed.Length; i++)
            {
                if (string.Equals(installed[i], candidate, System.StringComparison.OrdinalIgnoreCase))
                {
                    return installed[i];
                }
            }
            for (int i = 0; i < installed.Length; i++)
            {
                string n = installed[i];
                if (string.IsNullOrEmpty(n))
                {
                    continue;
                }
                if (n.StartsWith(candidate, System.StringComparison.OrdinalIgnoreCase)
                    || candidate.StartsWith(n, System.StringComparison.OrdinalIgnoreCase))
                {
                    return n;
                }
            }
            return null;
        }

        /// <summary>这个字体有没有这个字。</summary>
        private static bool CanDraw(Font font, char c)
        {
            if (font == null)
            {
                return false;
            }
            int probe = Probe(font);
            if (probe == 0)
            {
                return false;
            }
            if (c < 0x80)
            {
                return (probe & ProbeLatin) != 0;
            }
            Dictionary<char, bool> map;
            if (!_charCache.TryGetValue(font, out map))
            {
                map = new Dictionary<char, bool>();
                _charCache[font] = map;
            }
            bool ok;
            if (map.TryGetValue(c, out ok))
            {
                return ok;
            }
            try
            {
                float missing = MissingWidth(font);
                float w = MeasureProbe(font, c.ToString());
                ok = w > missing + 0.01f;
            }
            catch
            {
                ok = true;
            }
            map[c] = ok;
            return ok;
        }

        private static float MissingWidth(Font font)
        {
            float v;
            if (_missingWidth.TryGetValue(font, out v))
            {
                return v;
            }
            v = MeasureProbe(font, "\u0378");
            _missingWidth[font] = v;
            return v;
        }

        private static bool CanDrawAll(Font font, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (!CanDraw(font, text[i]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>给这一串字挑一个字体（整串口径，富文本走它）。</summary>
        private static Font PickFont(GUIStyle style, string text)
        {
            Font primary = PickPrimary(style);
            if (CanDrawAll(primary, text))
            {
                return primary;
            }
            Font fallback = CjkFallback;
            if (fallback != null && !ReferenceEquals(fallback, primary) && CanDrawAll(fallback, text))
            {
                return fallback;
            }
            return primary;
        }

        // ---------------- 逐字分段----------------

        private struct FontRun
        {
            public string Text;
            public Font Font;
            public float Width;
        }

        /// <summary>把这串字按「主字体能不能画」切成若干段：能画的留主字体，画不了的给回退字体。</summary>
        private static List<FontRun> SplitRuns(string text, Font primary, Font fallback)
        {
            var runs = new List<FontRun>();
            if (string.IsNullOrEmpty(text))
            {
                return runs;
            }
            Font current = null;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                Font want = CanDraw(primary, text[i]) ? primary : fallback;
                if (current == null)
                {
                    current = want;
                    start = i;
                    continue;
                }
                if (!ReferenceEquals(want, current))
                {
                    runs.Add(new FontRun { Text = text.Substring(start, i - start), Font = current });
                    current = want;
                    start = i;
                }
            }
            if (current != null)
            {
                runs.Add(new FontRun { Text = text.Substring(start), Font = current });
            }
            return runs;
        }

        private float RunWidth(string text, Font font, GUIStyle style)
        {
            return _generator.GetPreferredWidth(text, SettingsFor(font, style, 0f, false));
        }

        private static GUIStyle Bare(GUIStyle style)
        {
            GUIStyle bare;
            if (_bareStyles.TryGetValue(style, out bare))
            {
                return bare;
            }
            bare = new GUIStyle(style);
            bare.padding = new RectOffset(0, 0, 0, 0);
            bare.margin = new RectOffset(0, 0, 0, 0);
            _bareStyles[style] = bare;
            return bare;
        }

        /// <summary>分段画：每段一个槽位、各自的字体，按度量宽度依次排开。</summary>
        private void DrawMixed(Rect rect, string text, GUIStyle style, Color color, Font primary, Font fallback)
        {
            List<FontRun> runs = SplitRuns(text, primary, fallback);
            if (runs.Count <= 1)
            {
                DrawOne(rect, text, style, color, runs.Count == 1 ? runs[0].Font : primary);
                return;
            }
            GUIStyle bare = Bare(style);
            float padL = style.padding.left;
            float padR = style.padding.right;
            float padT = style.padding.top;
            float padB = style.padding.bottom;
            float total = 0f;
            for (int i = 0; i < runs.Count; i++)
            {
                FontRun r = runs[i];
                r.Width = RunWidth(r.Text, r.Font, style);
                runs[i] = r;
                total += r.Width;
            }
            float contentW = Mathf.Max(0f, rect.width - padL - padR);
            float x = rect.x + padL;
            switch (style.alignment)
            {
                case TextAnchor.UpperCenter:
                case TextAnchor.MiddleCenter:
                case TextAnchor.LowerCenter:
                    x += (contentW - total) * 0.5f;
                    break;
                case TextAnchor.UpperRight:
                case TextAnchor.MiddleRight:
                case TextAnchor.LowerRight:
                    x += contentW - total;
                    break;
            }
            float y = rect.y + padT;
            float h = Mathf.Max(1f, rect.height - padT - padB);
            for (int i = 0; i < runs.Count; i++)
            {
                FontRun r = runs[i];
                DrawOne(new Rect(x, y, Mathf.Max(1f, r.Width), h), r.Text, bare, color, r.Font);
                x += r.Width;
            }
            LogSubstitution(primary, runs);
        }

        /// <summary>每种字体只打一行：哪几个字被换掉了（其余仍是用户选的字体）。</summary>
        private static void LogSubstitution(Font primary, List<FontRun> runs)
        {
            if (ReferenceEquals(_fallbackLogged, primary))
            {
                return;
            }
            _fallbackLogged = primary;
            var swapped = new System.Text.StringBuilder();
            for (int i = 0; i < runs.Count; i++)
            {
                if (!ReferenceEquals(runs[i].Font, primary))
                {
                    swapped.Append(runs[i].Text);
                }
            }
            Main.Log("[uGUI] 字体 " + SafeName(primary) + " 没有这些字：「" + swapped + "」→ 只把这几个字换成 "
                     + SafeName(CjkFallback) + "，其余仍用 " + SafeName(primary));
        }

        public void BeginFrame()
        {
            if (!CanPaint)
            {
                return;
            }
            int frame = Time.frameCount;
            if (frame == _frame)
            {
                return;
            }
            if (_previousFrame > 0)
            {
                for (int i = 0; i < _slots.Count; i++)
                {
                    Slot s = _slots[i];
                    if (s.DrawnFrame != _previousFrame && s.Root.activeSelf)
                    {
                        s.Root.SetActive(false);
                    }
                }
            }
            _previousFrame = frame;
            _frame = frame;
            _cursor = 0;

            float w = _root != null ? _root.rect.width : 0f;
            float h = _root != null ? _root.rect.height : 0f;
            if (w < 1f || h < 1f)
            {
                Hud.RefreshScale();
            }
            else
            {
                Hud.SetViewport(Mathf.RoundToInt(w), Mathf.RoundToInt(h));
            }
        }

        // ---------------- 绘制 ----------------

        public void Label(Rect rect, string text, GUIStyle style, Color color)
        {
            if (style == null || text == null)
            {
                return;
            }
            Font primary = PickPrimary(style);
            Font fallback = CjkFallback;
            if (!style.richText && text.Length > 0 && fallback != null
                && !ReferenceEquals(fallback, primary) && !CanDrawAll(primary, text))
            {
                DrawMixed(rect, text, style, color, primary, fallback);
                return;
            }
            DrawOne(rect, text, style, color, style.richText ? PickFont(style, text) : primary);
        }

        private void DrawOne(Rect rect, string text, GUIStyle style, Color color, Font font)
        {
            Slot s = Take();
            if (s.Img.enabled)
            {
                s.Img.enabled = false;
            }
            if (!s.TextGo.activeSelf)
            {
                s.TextGo.SetActive(true);
            }
            Place(s.Rect, rect);

            if (s.Font != font)
            {
                s.Font = font;
                s.Txt.font = font;
            }
            int px = Mathf.Max(6, Mathf.RoundToInt(style.fontSize * Hud.Scale));
            if (!_fontLogged)
            {
                _fontLogged = true;
                Canvas rootCanvas = _root != null ? _root.GetComponentInParent<Canvas>() : null;
                Main.Log("[uGUI] text font=" + (font != null ? font.name : "null")
                         + " dynamic=" + (font != null && font.dynamic)
                         + " style=" + style.fontStyle
                         + " size=" + style.fontSize + "px*" + Hud.Scale.ToString("0.###") + "=" + px
                         + " canvasScale=" + (rootCanvas != null ? rootCanvas.scaleFactor.ToString("0.###") : "?")
                         + " pixelPerfect=" + (rootCanvas != null ? rootCanvas.pixelPerfect.ToString() : "?"));
            }
            if (s.FontPx != px)
            {
                s.FontPx = px;
                s.Txt.fontSize = px;
            }
            if (s.FontStyle != style.fontStyle)
            {
                s.FontStyle = style.fontStyle;
                s.Txt.fontStyle = style.fontStyle;
            }
            if (s.Anchor != style.alignment)
            {
                s.Anchor = style.alignment;
                s.Txt.alignment = style.alignment;
            }
            if (s.Rich != style.richText)
            {
                s.Rich = style.richText;
                s.Txt.supportRichText = style.richText;
            }
            bool wrap = style.wordWrap;
            bool clip = style.clipping == TextClipping.Clip;
            if (s.Wrap != wrap || s.Clip != clip)
            {
                s.Wrap = wrap;
                s.Clip = clip;
                s.Txt.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
                s.Txt.verticalOverflow = clip ? VerticalWrapMode.Truncate : VerticalWrapMode.Overflow;
            }
            if (s.TxtColor != color)
            {
                s.TxtColor = color;
                s.Txt.color = color;
            }
            if (!string.Equals(s.TextValue, text))
            {
                s.TextValue = text;
                s.Txt.text = text;
            }
            ApplyPadding(s, style);
        }

        public void Texture(Rect rect, Texture texture, Color color, ScaleMode mode, bool alphaBlend)
        {
            if (texture == null)
            {
                return;
            }
            Slot s = Take();
            if (s.TextGo.activeSelf)
            {
                s.TextGo.SetActive(false);
            }
            if (!s.Img.enabled)
            {
                s.Img.enabled = true;
            }
            Place(s.Rect, rect);
            if (s.Tex != texture || s.Sprite == null)
            {
                s.Tex = texture;
                s.Sprite = SpriteFor(texture, false, Vector4.zero);
                s.Img.sprite = s.Sprite;
                s.Img.type = Image.Type.Simple;
            }
            bool fit = mode == ScaleMode.ScaleToFit;
            if (s.Img.preserveAspect != fit)
            {
                s.Img.preserveAspect = fit;
            }
            if (s.ImgColor != color)
            {
                s.ImgColor = color;
                s.Img.color = color;
            }
        }

        public void Button(Rect rect, string text, GUIStyle style)
        {
            if (style == null)
            {
                return;
            }
            Slot s = Take();
            if (!s.Img.enabled)
            {
                s.Img.enabled = true;
            }
            if (!s.TextGo.activeSelf)
            {
                s.TextGo.SetActive(true);
            }
            Place(s.Rect, rect);

            Texture2D bg = style.normal != null ? style.normal.background : null;
            Vector4 border = style.border != null
                ? new Vector4(style.border.left, style.border.bottom, style.border.right, style.border.top)
                : Vector4.zero;
            if (bg != null)
            {
                if (s.Tex != bg || s.Sprite == null)
                {
                    s.Tex = bg;
                    s.Sprite = SpriteFor(bg, true, border);
                    s.Img.sprite = s.Sprite;
                    s.Img.type = border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
                }
                float ppum = Mathf.Max(0.01f, Hud.Scale);
                if (!Mathf.Approximately(s.Ppum, ppum))
                {
                    s.Ppum = ppum;
                    s.Img.pixelsPerUnitMultiplier = ppum;
                }
                if (s.ImgColor != Color.white)
                {
                    s.ImgColor = Color.white;
                    s.Img.color = Color.white;
                }
            }
            else
            {
                s.Img.sprite = null;
                s.Img.type = Image.Type.Simple;
                s.Tex = null;
                Color flat = new Color(0.35f, 0.35f, 0.35f, 0.95f);
                if (s.ImgColor != flat)
                {
                    s.ImgColor = flat;
                    s.Img.color = flat;
                }
            }

            Font font = PickPrimary(style);
            if (s.Font != font)
            {
                s.Font = font;
                s.Txt.font = font;
            }
            int px = Mathf.Max(6, Mathf.RoundToInt(style.fontSize * Hud.Scale));
            if (s.FontPx != px)
            {
                s.FontPx = px;
                s.Txt.fontSize = px;
            }
            if (s.Anchor != style.alignment)
            {
                s.Anchor = style.alignment;
                s.Txt.alignment = style.alignment;
            }
            if (!s.Rich)
            {
                s.Rich = true;
                s.Txt.supportRichText = true;
            }
            if (s.Wrap || !s.Clip)
            {
                s.Wrap = false;
                s.Clip = true;
                s.Txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                s.Txt.verticalOverflow = VerticalWrapMode.Truncate;
            }
            if (s.TxtColor != Color.white)
            {
                s.TxtColor = Color.white;
                s.Txt.color = Color.white;
            }
            if (!string.Equals(s.TextValue, text))
            {
                s.TextValue = text;
                s.Txt.text = text;
            }
            ApplyPadding(s, style);
        }

        // ---------------- 度量 ----------------

        public Vector2 Measure(string text, GUIStyle style)
        {
            if (style == null)
            {
                return Vector2.zero;
            }
            Font primary = PickPrimary(style);
            Font fallback = CjkFallback;
            if (!style.richText && !string.IsNullOrEmpty(text) && fallback != null
                && !ReferenceEquals(fallback, primary) && !CanDrawAll(primary, text))
            {
                List<FontRun> runs = SplitRuns(text, primary, fallback);
                float rw = 0f;
                float rh = 0f;
                for (int i = 0; i < runs.Count; i++)
                {
                    rw += RunWidth(runs[i].Text, runs[i].Font, style);
                    rh = Mathf.Max(rh, _generator.GetPreferredHeight(
                        runs[i].Text, SettingsFor(runs[i].Font, style, 0f, false)));
                }
                return new Vector2(rw, rh);
            }
            TextGenerationSettings settings = Settings(style, 0f, false, text);
            if (string.IsNullOrEmpty(text))
            {
                return new Vector2(0f, _generator.GetPreferredHeight("X", settings));
            }
            float w = _generator.GetPreferredWidth(text, settings);
            float h = _generator.GetPreferredHeight(text, Settings(style, w, false, text));
            return new Vector2(w, h);
        }

        public float CalcHeight(string text, GUIStyle style, float width)
        {
            if (style == null)
            {
                return 0f;
            }
            return _generator.GetPreferredHeight(text ?? "", Settings(style, Mathf.Max(1f, width), true, text));
        }

        public float LineHeight(GUIStyle style)
        {
            if (style == null)
            {
                return 0f;
            }
            return _generator.GetPreferredHeight("X", Settings(style, 0f, false, "X"));
        }

        private TextGenerationSettings Settings(GUIStyle style, float width, bool wrap)
        {
            return Settings(style, width, wrap, null);
        }

        /// <summary>度量也要用**同一个**字体（PickFont）—— 不然画的是一套字、量的是另一套， 长曲名那种框宽会算小，字被切掉。</summary>
        private TextGenerationSettings Settings(GUIStyle style, float width, bool wrap, string text)
        {
            return SettingsFor(PickFont(style, text), style, width, wrap);
        }

        /// <summary>指定字体出度量参数（分段画 / 分段量时用，保证量的是画的那一套）。</summary>
        private TextGenerationSettings SettingsFor(Font font, GUIStyle style, float width, bool wrap)
        {
            TextGenerationSettings st = new TextGenerationSettings();
            st.font = font;
            st.color = Color.white;
            st.fontSize = Mathf.Max(1, Mathf.RoundToInt(style.fontSize));
            st.fontStyle = style.fontStyle;
            st.richText = style.richText;
            st.lineSpacing = 1f;
            st.scaleFactor = 1f;
            st.textAnchor = style.alignment;
            st.alignByGeometry = false;
            st.resizeTextForBestFit = false;
            st.updateBounds = true;
            st.generateOutOfBounds = true;
            st.generationExtents = new Vector2(Mathf.Max(1f, width), 10000f);
            st.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            st.verticalOverflow = VerticalWrapMode.Overflow;
            st.pivot = new Vector2(0f, 1f);
            return st;
        }

        // ---------------- 内部 ----------------

        private Slot Take()
        {
            Slot s;
            if (_cursor < _slots.Count)
            {
                s = _slots[_cursor];
            }
            else
            {
                s = Create();
                _slots.Add(s);
            }
            _cursor++;
            s.DrawnFrame = _frame;
            if (!s.Root.activeSelf)
            {
                s.Root.SetActive(true);
            }
            return s;
        }

        private Slot Create()
        {
            GameObject go = new GameObject("hud" + _slots.Count, typeof(RectTransform));
            go.transform.SetParent(_root, false);
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                go.layer = uiLayer;
            }
            RectTransform rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(1f, 1f);

            Image img = go.AddComponent<Image>();
            img.raycastTarget = false;
            img.type = Image.Type.Simple;
            img.preserveAspect = false;

            GameObject tgo = new GameObject("text", typeof(RectTransform));
            tgo.transform.SetParent(go.transform, false);
            RectTransform trt = (RectTransform)tgo.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            Text txt = tgo.AddComponent<Text>();
            txt.raycastTarget = false;
            txt.supportRichText = true;
            txt.lineSpacing = 1f;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.alignment = TextAnchor.UpperLeft;
            txt.color = Color.white;

            Slot slot = new Slot();
            slot.Root = go;
            slot.Rect = rt;
            slot.Img = img;
            slot.TextGo = tgo;
            slot.TextRect = trt;
            slot.Txt = txt;
            return slot;
        }

        private static void Place(RectTransform rt, Rect rect)
        {
            float s = Hud.Scale;
            Vector2 pos = new Vector2(Mathf.Round(rect.x * s), Mathf.Round(-rect.y * s));
            Vector2 size = new Vector2(Mathf.Round(rect.width * s), Mathf.Round(rect.height * s));
            if (rt.anchoredPosition != pos)
            {
                rt.anchoredPosition = pos;
            }
            if (rt.sizeDelta != size)
            {
                rt.sizeDelta = size;
            }
        }

        private static void ApplyPadding(Slot s, GUIStyle style)
        {
            float p = Hud.Scale;
            int sig = (int)(style.padding.left * 31f + style.padding.right * 131f
                            + style.padding.top * 17f + style.padding.bottom * 71f
                            + p * 1000f);
            if (s.PadSig == sig)
            {
                return;
            }
            s.PadSig = sig;
            s.TextRect.offsetMin = new Vector2(style.padding.left * p, style.padding.bottom * p);
            s.TextRect.offsetMax = new Vector2(-style.padding.right * p, -style.padding.top * p);
        }

        private Sprite SpriteFor(Texture texture, bool sliced, Vector4 border)
        {
            Texture2D tex = texture as Texture2D;
            if (tex == null)
            {
                return null;
            }
            Dictionary<Texture, Sprite> cache = sliced ? _slicedSprites : _plainSprites;
            Sprite sprite;
            if (cache.TryGetValue(texture, out sprite) && sprite != null)
            {
                return sprite;
            }
            if (sprite != null)
            {
                Object.Destroy(sprite);
            }
            sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            cache[texture] = sprite;
            return sprite;
        }

        /// <summary>清掉所有槽位（切后端 / 关画布时用）。</summary>
        internal void Clear()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Root != null)
                {
                    Object.Destroy(_slots[i].Root);
                }
            }
            _slots.Clear();
            foreach (Sprite sp in _plainSprites.Values)
            {
                if (sp != null) Object.Destroy(sp);
            }
            foreach (Sprite sp in _slicedSprites.Values)
            {
                if (sp != null) Object.Destroy(sp);
            }
            _plainSprites.Clear();
            _slicedSprites.Clear();
            _cursor = 0;
            _frame = -1;
            _previousFrame = -1;
        }
    }

    /// <summary>uGUI 画布的生命周期（创建 / 显示 / 隐藏 / 销毁）。</summary>
    internal static class UguiHud
    {
        private static GameObject _go;
        private static Canvas _canvas;
        private static RectTransform _root;
        private static UguiPainter _painter;

        internal static UguiPainter Painter
        {
            get
            {
                Ensure();
                return _painter;
            }
        }

        internal static bool Ready
        {
            get { return _canvas != null; }
        }

        /// <summary>HUD 的 uGUI 画布。</summary>
        internal static Canvas EnsureVisible()
        {
            Ensure();
            if (_go != null && !_go.activeSelf)
            {
                _go.SetActive(true);
            }
            if (_canvas != null && !_canvas.enabled)
            {
                _canvas.enabled = true;
            }
            return _canvas;
        }

        internal static void Hide()
        {
            if (_canvas != null)
            {
                _canvas.enabled = false;
            }
        }

        private static void Ensure()
        {
            if (_canvas != null)
            {
                return;
            }
            try
            {
                _go = new GameObject("InfoHud Overlay", typeof(RectTransform));
                _go.layer = Mathf.Max(0, LayerMask.NameToLayer("UI"));
                Object.DontDestroyOnLoad(_go);

                _canvas = _go.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _canvas.sortingOrder = 32000;
                _canvas.pixelPerfect = true;

                CanvasScaler scaler = _go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                scaler.scaleFactor = 1f;
                scaler.referencePixelsPerUnit = 100f;

                _root = (RectTransform)_go.transform;
                _painter = new UguiPainter(_root);
                Main.Log("[uGUI] canvas created (sortingOrder=" + _canvas.sortingOrder + ")");
            }
            catch (System.Exception e)
            {
                Main.LogException("UguiHud.Ensure", e);
                _canvas = null;
            }
        }

        internal static void Destroy()
        {
            if (_painter != null)
            {
                _painter.Clear();
                _painter = null;
            }
            if (_go != null)
            {
                Object.Destroy(_go);
                _go = null;
            }
            _canvas = null;
            _root = null;
        }
    }

    public static class HudBridge
    {
        /// <summary>true = 当前实际在用 uGUI 画（导出模式或用户手动选的）。</summary>
        public static bool UsingUgui
        {
            get { return Main.Conf != null && (Main.ExportMode || Main.Conf.UiBackend == HudBackend.Ugui); }
        }

        /// <summary>当前画布（会自动创建并 enabled）。</summary>
        public static Canvas Canvas
        {
            get { return UguiHud.EnsureVisible(); }
        }

        /// <summary>开始导出：强制切 uGUI、建好画布、压掉滑入动画。</summary>
        public static void EnterExportMode()
        {
            Main.EnterExportMode();
        }

        /// <summary>导出结束 / 失败 / 取消：切回用户自己的选择。</summary>
        public static void ExitExportMode()
        {
            Main.ExitExportMode();
        }

        public static void SetExportReplayBoxes(bool on)
        {
            Main.ExportReplayBoxes = on;
        }

        /// <summary>心率回放现在是不是真的在生效（开关开着 + 回放已加载 + 至少一个框显示它）。</summary>
        public static bool ReplayActive
        {
            get
            {
                return Main.ReplayFeatureOn && Hr.ReplayLoaded
                       && Main.Conf != null && Main.Conf.Hr != null && Main.Conf.Hr.ReplayEnabled;
            }
        }

        /// <summary>InfoHud 设置里记着的回放路径（没设就是空串）。</summary>
        public static string ReplayFile
        {
            get
            {
                return Main.Conf != null && Main.Conf.Hr != null ? (Main.Conf.Hr.ReplayFile ?? "") : "";
            }
        }

        /// <summary>排障用：一行说清现在什么状态。</summary>
        public static string Describe()
        {
            return Main.DescribeHudState();
        }
    }
}
