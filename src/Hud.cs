using System.Collections.Generic;
using UnityEngine;

namespace InfoHud
{
    /// <summary>HUD 绘制后端接口。</summary>
    internal interface IHudPainter
    {
        /// <summary>后端名（日志用）。</summary>
        string Name { get; }

        /// <summary>当前这一帧能不能真正画（IMGUI 只有 Repaint pass 能画，uGUI 一直能画）。</summary>
        bool CanPaint { get; }

        /// <summary>每帧第一件事：定视口（决定缩放）、清空本帧的槽位游标。</summary>
        void BeginFrame();

        /// <summary>画一行（可含富文本 &lt;color&gt; / &lt;size&gt;）。</summary>
        void Label(Rect rect, string text, GUIStyle style, Color color);

        /// <summary>画一张纹理。</summary>
        void Texture(Rect rect, Texture texture, Color color, ScaleMode mode, bool alphaBlend);

        /// <summary>画一个按钮皮肤（TUF 的版本行）。</summary>
        void Button(Rect rect, string text, GUIStyle style);

        /// <summary>量一行文字的尺寸（参考单位）。</summary>
        Vector2 Measure(string text, GUIStyle style);

        /// <summary>按给定宽度量出换行后的高度（参考单位）。</summary>
        float CalcHeight(string text, GUIStyle style, float width);

        /// <summary>该样式的单行行高（参考单位）。</summary>
        float LineHeight(GUIStyle style);
    }

    /// <summary>HUD 绘制入口 + 分辨率缩放。</summary>
    internal static class Hud
    {
        /// <summary>参考分辨率高度（1080p 基准）。</summary>
        internal const float ReferenceHeight = 1080f;

        /// <summary>关掉缩放（排障用；缩放系数为 1 时本来就等于关）。</summary>
        internal static bool ScaleEnabled = true;

        private static readonly ImGuiPainter ImGuiInstance = new ImGuiPainter();

        /// <summary>字体对象 → 它来自哪个文件。</summary>
        private static readonly Dictionary<Font, string> FontSourcePaths = new Dictionary<Font, string>();

        internal static void NoteFontSource(Font font, string path)
        {
            if (font == null || string.IsNullOrEmpty(path))
            {
                return;
            }
            FontSourcePaths[font] = path;
        }

        internal static string FontSourceOf(Font font)
        {
            string path;
            return font != null && FontSourcePaths.TryGetValue(font, out path) ? path : null;
        }

        internal static IHudPainter Painter = ImGuiInstance;

        private static float _scale = 1f;
        private static int _scaleScreenH = -1;
        private static int _scaleScreenW = -1;

        /// <summary>当前后端的视口大小（设备像素）。</summary>
        internal static int ViewWidth { get; private set; }
        internal static int ViewHeight { get; private set; }

        /// <summary>参考单位 → 屏幕像素的缩放系数。</summary>
        internal static float Scale
        {
            get { return _scale; }
        }

        /// <summary>屏幕宽度，参考单位。</summary>
        internal static float ScreenW
        {
            get { return (ViewWidth > 0 ? ViewWidth : Screen.width) / _scale; }
        }

        /// <summary>屏幕高度，参考单位。</summary>
        internal static float ScreenH
        {
            get { return (ViewHeight > 0 ? ViewHeight : Screen.height) / _scale; }
        }

        /// <summary>当前是否处于可绘制的那一趟（IMGUI：仅 Repaint）。</summary>
        internal static bool CanPaint
        {
            get { return Painter != null && Painter.CanPaint; }
        }

        /// <summary>鼠标位置，参考单位（左上原点，y 向下）。</summary>
        internal static Vector2 Mouse
        {
            get
            {
                Event e = Event.current;
                if (e != null)
                {
                    return e.mousePosition / _scale;
                }
                Vector2 p = Input.mousePosition;
                return new Vector2(p.x, Screen.height - p.y) / _scale;
            }
        }

        /// <summary>IMGUI 后端：视口就是游戏窗口。</summary>
        internal static void RefreshScale()
        {
            SetViewport(Screen.width, Screen.height);
        }

        /// <summary>设定当前后端的视口（设备像素）并重算缩放。</summary>
        internal static void SetViewport(int w, int h)
        {
            if (w <= 0 || h <= 0)
            {
                return;
            }
            if (w == _scaleScreenW && h == _scaleScreenH && _scale > 0f
                && !(Main.Conf != null && Main.Conf.LayoutRefHeight <= 0))
            {
                return;
            }
            _scaleScreenW = w;
            _scaleScreenH = h;
            ViewWidth = w;
            ViewHeight = h;

            int refH = 0;
            if (Main.Conf != null)
            {
                refH = Main.Conf.LayoutRefHeight;
                if (refH <= 0 && h > 0)
                {
                    refH = h;
                    Main.Conf.LayoutRefHeight = refH;
                    Main.SaveSettingsNow();
                }
            }
            if (refH <= 0)
            {
                refH = (int)ReferenceHeight;
            }

            float s = ScaleEnabled && h > 0 ? (float)h / refH : 1f;
            s = Mathf.Clamp(s, 0.5f, 4f);
            if (Mathf.Abs(s - _scale) < 0.001f)
            {
                return;
            }
            _scale = s;
            ImGuiPainter.InvalidateStyleCache();
        }

        /// <summary>参考单位 → 设备像素（纹理生成用：贴图按设备像素烘，铺满放大后的矩形正好 1:1）。</summary>
        internal static int Px(float value)
        {
            return Mathf.Max(1, Mathf.RoundToInt(value * _scale));
        }

        /// <summary>圆角半径（设备像素）。</summary>
        internal static int Corner(float width, float height, bool round)
        {
            if (!round)
            {
                return 0;
            }
            return Mathf.RoundToInt(Mathf.Min(14f * _scale, Mathf.Min(width, height) * 0.35f * _scale));
        }

        // ---------------- 转发 ----------------

        internal static void Label(Rect rect, string text, GUIStyle style, Color color)
        {
            if (Meow.Active) text = Meow.Apply(text, style != null && style.richText);
            if (Painter != null) Painter.Label(rect, text, style, color);
        }

        internal static void Texture(Rect rect, Texture texture, Color color)
        {
            if (Painter != null) Painter.Texture(rect, texture, color, ScaleMode.StretchToFill, true);
        }

        internal static void Texture(Rect rect, Texture texture, Color color, ScaleMode mode, bool alphaBlend)
        {
            if (Painter != null) Painter.Texture(rect, texture, color, mode, alphaBlend);
        }

        internal static void Button(Rect rect, string text, GUIStyle style)
        {
            if (Meow.Active) text = Meow.Apply(text, style != null && style.richText);
            if (Painter != null) Painter.Button(rect, text, style);
        }

        /// <summary>切换后端（IMGUI ↔ uGUI）。</summary>
        internal static void SetPainter(IHudPainter painter)
        {
            if (painter == null || ReferenceEquals(painter, Painter))
            {
                return;
            }
            Painter = painter;
            ImGuiPainter.InvalidateStyleCache();
        }

        internal static void UseImGui()
        {
            SetPainter(ImGuiInstance);
        }

        /// <summary>每帧第一件事：让后端定视口、清槽位。</summary>
        internal static void BeginFrame()
        {
            if (Painter != null)
            {
                Painter.BeginFrame();
            }
        }

        internal static Vector2 Measure(string text, GUIStyle style)
        {
            if (Meow.Active) text = Meow.Apply(text, style != null && style.richText);
            return Painter != null ? Painter.Measure(text, style) : Vector2.zero;
        }

        internal static float CalcHeight(string text, GUIStyle style, float width)
        {
            if (Meow.Active) text = Meow.Apply(text, style != null && style.richText);
            return Painter != null ? Painter.CalcHeight(text, style, width) : 0f;
        }

        internal static float LineHeight(GUIStyle style)
        {
            return Painter != null ? Painter.LineHeight(style) : 0f;
        }
    }

    internal sealed class ImGuiPainter : IHudPainter
    {
        private static readonly List<GUIStyle> Src = new List<GUIStyle>();
        private static readonly List<GUIStyle> Dst = new List<GUIStyle>();

        public string Name
        {
            get { return "IMGUI"; }
        }

        public bool CanPaint
        {
            get { return Event.current != null && Event.current.type == EventType.Repaint; }
        }

        public void BeginFrame()
        {
            Hud.RefreshScale();
        }

        internal static void InvalidateStyleCache()
        {
            Src.Clear();
            Dst.Clear();
        }

        /// <summary>参考单位 → 设备像素，并吸附到整像素网格（纹理用）。</summary>
        private static Rect Device(Rect r)
        {
            float s = Hud.Scale;
            return new Rect(
                Mathf.Round(r.x * s),
                Mathf.Round(r.y * s),
                Mathf.Max(1f, Mathf.Round(r.width * s)),
                Mathf.Max(1f, Mathf.Round(r.height * s)));
        }

        /// <summary>文字用：位置取整，宽高向外取整（避免宽度内缩后折行变化）。</summary>
        private static Rect DeviceText(Rect r)
        {
            float s = Hud.Scale;
            return new Rect(
                Mathf.Round(r.x * s),
                Mathf.Round(r.y * s),
                Mathf.Ceil(r.width * s),
                Mathf.Ceil(r.height * s));
        }

        /// <summary>取该样式在当前缩放下的克隆（字号放大）。</summary>
        private static GUIStyle Scaled(GUIStyle src)
        {
            if (src == null)
            {
                return null;
            }
            float s = Hud.Scale;
            if (Mathf.Abs(s - 1f) < 0.001f)
            {
                return src;
            }
            for (int i = 0; i < Src.Count; i++)
            {
                if (ReferenceEquals(Src[i], src))
                {
                    GUIStyle hit = Dst[i];
                    hit.font = src.font;
                    hit.fontSize = Mathf.Max(6, Mathf.RoundToInt(src.fontSize * s));
                    hit.fontStyle = src.fontStyle;
                    hit.alignment = src.alignment;
                    hit.richText = src.richText;
                    hit.wordWrap = src.wordWrap;
                    hit.clipping = src.clipping;
                    hit.padding = src.padding;
                    hit.normal.textColor = src.normal.textColor;
                    return hit;
                }
            }
            GUIStyle made = new GUIStyle(src);
            made.fontSize = Mathf.Max(6, Mathf.RoundToInt(src.fontSize * s));
            Src.Add(src);
            Dst.Add(made);
            return made;
        }

        public void Label(Rect rect, string text, GUIStyle style, Color color)
        {
            if (style == null || text == null)
            {
                return;
            }
            Color old = GUI.color;
            GUI.color = color;
            GUI.Label(DeviceText(rect), text, Scaled(style));
            GUI.color = old;
        }

        public void Texture(Rect rect, Texture texture, Color color, ScaleMode mode, bool alphaBlend)
        {
            if (texture == null)
            {
                return;
            }
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(Device(rect), texture, mode, alphaBlend);
            GUI.color = old;
        }

        public void Button(Rect rect, string text, GUIStyle style)
        {
            if (style == null)
            {
                return;
            }
            GUI.Button(DeviceText(rect), text, Scaled(style));
        }

        public Vector2 Measure(string text, GUIStyle style)
        {
            if (style == null)
            {
                return Vector2.zero;
            }
            return style.CalcSize(new GUIContent(text ?? ""));
        }

        public float CalcHeight(string text, GUIStyle style, float width)
        {
            if (style == null)
            {
                return 0f;
            }
            return style.CalcHeight(new GUIContent(text ?? ""), width);
        }

        public float LineHeight(GUIStyle style)
        {
            return style != null ? style.lineHeight : 0f;
        }
    }
}
