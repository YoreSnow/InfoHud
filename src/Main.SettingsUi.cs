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
        private static Font GetCjkFont()
        {
            if (_cjkTried)
            {
                return _cjkFont;
            }
            _cjkTried = true;
            try
            {
                _cjkFont = Font.CreateDynamicFontFromOSFont(
                    new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC" }, 20);
            }
            catch
            {
                _cjkFont = null;
            }
            return _cjkFont;
        }

        private static void EnsureUiStyles()
        {
            if (_uiLabel != null && _uiLang == Conf.Language)
            {
                return;
            }
            _uiLang = Conf.Language;
            _uiLabel = new GUIStyle(GUI.skin.label);
            _uiLabel.wordWrap = true;
            _uiToggle = new GUIStyle(GUI.skin.toggle);
            _uiToggle.wordWrap = true;
            _uiButton = new GUIStyle(GUI.skin.button);
            _uiButton.wordWrap = true;
            _uiTextField = new GUIStyle(GUI.skin.textField);
            _uiFoldout = new GUIStyle(GUI.skin.button);
            _uiFoldout.alignment = TextAnchor.MiddleLeft;
            _uiFoldout.fontStyle = FontStyle.Bold;
            _uiWarning = new GUIStyle(GUI.skin.label);
            _uiWarning.wordWrap = true;
            _uiWarning.normal.textColor = new Color(1f, 0.42f, 0.42f);
            if (Zh)
            {
                Font uiFont = GetCjkFont();
                if (uiFont != null)
                {
                    _uiLabel.font = uiFont;
                    _uiToggle.font = uiFont;
                    _uiButton.font = uiFont;
                    _uiTextField.font = uiFont;
                    _uiFoldout.font = uiFont;
                    _uiWarning.font = uiFont;
                }
            }
        }

        internal static bool Foldout(string title, bool open)
        {
            // 独立设置窗口里：画成不可折叠的分组小标题。
            GUILayout.Space(4f);
            GUIContent content = new GUIContent((open ? "-  " : "+  ") + title);
            Rect rect = GUILayoutUtility.GetRect(content, _uiFoldout, GUILayout.ExpandWidth(true));
            bool clicked;
            Meow.BeginFoldoutClick();
            try { clicked = GUI.Button(rect, content, _uiFoldout); }
            finally { Meow.EndFoldoutClick(); }
            if (rect.width > 120f)
            {
                _uiWidth = rect.width;
            }
            if (clicked && !IsStraySettingsClick(rect))
            {
                open = !open;
            }
            return open;
        }

        /// <summary>记录设置页的可见起始帧和鼠标按下位置，供 IsStraySettingsClick 判断。</summary>
        private static void TrackSettingsGuiInput()
        {
            int frame = Time.frameCount;
            if (_guiLastFrame < 0 || frame - _guiLastFrame > 2)
            {
                _guiShownFrame = frame;
            }
            _guiLastFrame = frame;
            Event e = Event.current;
            if (e != null && e.type == EventType.MouseDown)
            {
                _guiMouseDownFrame = frame;
                _guiMouseDownPos = e.mousePosition;
            }
        }

        /// <summary>这次点击要不要忽略：只认「同一帧在同一矩形里按下、并在矩形里抬起」的点击。</summary>
        private static bool IsStraySettingsClick(Rect rect)
        {
            int frame = Time.frameCount;
            if (frame - _guiShownFrame < 3)
            {
                return true;
            }
            if (_guiMouseDownFrame < 0 || frame - _guiMouseDownFrame > 30)
            {
                return true;
            }
            return !rect.Contains(_guiMouseDownPos);
        }

        // ---------- 设置页排版工具 ----------

        /// <summary>设置页当前可用宽度（由 Foldout 的整行按钮实测得到）。</summary>
        internal static float UiWidth
        {
            get { return _uiWidth; }
        }

        /// <summary>按文字实际宽度算控件宽度（至少 min，最多不超过一行可用宽度）。</summary>
        internal static float FitWidth(GUIStyle style, string text, float min)
        {
            float w = min;
            if (style != null && !string.IsNullOrEmpty(text))
            {
                w = style.CalcSize(new GUIContent(Meow.Apply(text))).x + 18f;
                if (w < min) w = min;
            }
            float max = _uiWidth - 12f;
            if (w > max) w = max;
            return w;
        }

        internal static void BeginUiRow()
        {
            EndUiRow();
            GUILayout.BeginHorizontal();
            _rowOpen = true;
            _rowUsed = 0f;
        }

        internal static void EndUiRow()
        {
            if (_rowOpen)
            {
                GUILayout.EndHorizontal();
                _rowOpen = false;
            }
        }

        /// <summary>这一行还放得下吗？</summary>
        private static void RowNeed(float need)
        {
            if (!_rowOpen)
            {
                BeginUiRow();
            }
            else if (_rowUsed > 0f && _rowUsed + need > _uiWidth - 16f)
            {
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                _rowUsed = 0f;
            }
            _rowUsed += need + 6f;
        }

        internal static bool UiRowButton(string text)
        {
            return UiRowButton(text, 60f);
        }

        internal static bool UiRowButton(string text, float min)
        {
            float w = FitWidth(_uiButton, text, min);
            RowNeed(w);
            return GUILayout.Button(text, _uiButton, GUILayout.Width(w));
        }

        internal static bool UiRowToggle(bool value, string text)
        {
            float w = FitWidth(_uiToggle, text, 60f);
            RowNeed(w);
            return GUILayout.Toggle(value, text, _uiToggle, GUILayout.Width(w));
        }

        internal static string UiRowField(string text, float min)
        {
            float w = min;
            if (w > _uiWidth - 24f) w = _uiWidth - 24f;
            RowNeed(w);
            return GUILayout.TextField(text, _uiTextField, GUILayout.Width(w));
        }

        internal static void UiRowLabel(string text, float min)
        {
            float w = FitWidth(_uiLabel, text, min);
            RowNeed(w);
            GUILayout.Label(text, _uiLabel, GUILayout.Width(w));
        }

        private static void OnSettingsGUI(UnityModManager.ModEntry modEntry)
        {
            Meow.BeginUiScope();
            try
            {
                DrawSettingsGUI(modEntry);
            }
            finally
            {
                Meow.EndUiScope();
            }
        }

        private static void DrawSettingsGUI(UnityModManager.ModEntry modEntry)
        {
            EnsureUiStyles();
            TrackSettingsGuiInput();
            GUILayout.BeginVertical();

            if (!string.IsNullOrEmpty(SelfCheck.Summary))
            {
                GUILayout.Label(SelfCheck.Summary, _uiWarning);
            }

            GUILayout.Label(Tr("Language", "语言"), _uiLabel);
            BeginUiRow();
            LanguageButton("English", UILanguage.English);
            LanguageButton("中文", UILanguage.Chinese);
            EndUiRow();

            DrawSectionReplay();
            DrawSectionDisplay();
            DrawSectionWindow();
            DrawSectionSampling();
            DrawSectionBox1();
            DrawSectionBox2();
            DrawSectionBox3();
            DrawSectionBar();
            DrawSectionInfo();
            DrawSectionLayout();
            DrawSectionColors();
            DrawSectionBoxStyle();
            DrawSectionFont();
            DrawSectionJudgeBar();
            DrawSectionJudgeDots();
            DrawSectionHide();
            DrawSectionEndText();
            DrawSectionTuf();
            DrawSectionHr();
            DrawSectionTime();
            DrawSectionPlayer();
            DrawSectionLyrics();
            DrawSectionLive();
            DrawSectionPreset();
            DrawSectionReset();

            GUILayout.EndVertical();
        }

        // ---------- 设置页各折叠节 ----------

        private static void DrawSectionReplay()
        {
            _foldReplayBox = Foldout(Tr("Replay heart rate & time", "回放心率与时间"), _foldReplayBox);
            if (_foldReplayBox)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                DrawReplayFeatureSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionDisplay()
        {
            _foldDisplay = Foldout(Tr("Display", "显示"), _foldDisplay);
            if (_foldDisplay)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(Tr("UI renderer", "界面渲染方式"), _uiLabel);
                BeginUiRow();
                HudBackendButton("IMGUI", HudBackend.ImGui);
                HudBackendButton("uGUI", HudBackend.Ugui);
                EndUiRow();
                GUILayout.EndVertical();
            }
        }

        /// <summary>「窗口化」设置节：是否在游戏启动时强制无边框全屏窗口。</summary>
        private static void DrawSectionWindow()
        {
            _foldWindow = Foldout(Tr("Window", "窗口化"), _foldWindow);
            if (_foldWindow)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.WindowedForCapture = GUILayout.Toggle(Conf.WindowedForCapture, " " + Tr(
                    "Force a borderless window at startup", "游戏启动时强制无边框全屏窗口"), _uiToggle);
                BeginUiRow();
                if (UiRowButton(Tr("Apply now", "立即应用"), 120f))
                {
                    WindowMode.Apply(true);
                }
                if (UiRowButton(Tr("Restore", "恢复原样"), 110f))
                {
                    WindowMode.Apply(false);
                }
                EndUiRow();
                GUILayout.Label(WindowMode.Applied
                    ? Tr("Current: borderless window", "当前：无边框窗口")
                    : Tr("Current: not modified", "当前：未修改"), _uiLabel);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionBox1()
        {
            _foldBox1 = Foldout(Tr("BPM / Tiles", "BPM / 格子"), _foldBox1);
            if (_foldBox1)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.ShowBox1 = GUILayout.Toggle(Conf.ShowBox1, " " + Tr("Show this box", "显示这个框"), _uiToggle);
                GUILayout.Space(2f);
                Conf.AbbreviateBpm = GUILayout.Toggle(Conf.AbbreviateBpm, " " + Tr("Short BPM labels (TBPM / CBPM)", "BPM 缩写（TBPM / CBPM）"), _uiToggle);
                Conf.TileCountExcludeAuto = GUILayout.Toggle(Conf.TileCountExcludeAuto, " " + Tr("Tiles line: also exclude auto tiles", "格子行：连自动砖块一起扣掉"), _uiToggle);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionBox2()
        {
            _foldBox2 = Foldout(Tr("XACC / Progress / Attempt", "XACC / 进度 / 尝试"), _foldBox2);
            if (_foldBox2)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.ShowBox2 = GUILayout.Toggle(Conf.ShowBox2, " " + Tr("Show this box", "显示这个框"), _uiToggle);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionBox3()
        {
            _foldBox3 = Foldout(Tr("Judgement / TimingScale / Speed", "判定 / 判定区间 / 飙速"), _foldBox3);
            if (_foldBox3)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.ShowBox3 = GUILayout.Toggle(Conf.ShowBox3, " " + Tr("Show this box", "显示这个框"), _uiToggle);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionSampling()
        {
            _foldSampling = Foldout(Tr("Sampling mode", "采样模式"), _foldSampling);
            if (_foldSampling)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(
                    Tr("Power saving refreshes the box text about 10 times per second. Performance refreshes every frame, so Tiles / CurBPM / Progress stay fully accurate on fast and speed-change charts.",
                       "节能：框内文字约 0.1 秒一跳，省电。\n性能：每帧刷新，高速谱 / 变速谱的格子数、CurBPM、进度完全实时不跳数。"),
                    _uiLabel);
                BeginUiRow();
                SamplingModeButton(Tr("Power saving", "节能模式"), SamplingMode.PowerSaving);
                SamplingModeButton(Tr("Performance", "性能模式"), SamplingMode.Performance);
                EndUiRow();
                GUILayout.Space(4f);
                bool detailedBefore = Conf.DetailedLog;
                Conf.DetailedLog = GUILayout.Toggle(Conf.DetailedLog, " " + Tr("Detailed logging", "详细日志"), _uiToggle);
                GUILayout.Label(Tr("Enabling this may write private information to logs.", "开启该功能后日志内容可能会写入隐私内容"), _uiLabel);
                if (Conf.DetailedLog != detailedBefore && Conf.Hr != null && Conf.Hr.Enabled)
                {
                    HrBridgeHost.RestartBridge();
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionInfo()
        {
            _foldInfo = Foldout(Tr("Music info (artist / author)", "音乐信息（曲师 / 谱师）"), _foldInfo);
            if (_foldInfo)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.ShowInfo = GUILayout.Toggle(Conf.ShowInfo, " " + Tr("Show this box", "显示这个框"), _uiToggle);
                Conf.HideGameInfo = GUILayout.Toggle(Conf.HideGameInfo, " " + Tr("Hide the game's own level info", "隐藏游戏自带的关卡信息"), _uiToggle);
                GUILayout.Space(2f);
                GUILayout.Label(Tr("Music info font size", "音乐信息字号") + ": " + Mathf.RoundToInt(Conf.InfoFontSize), _uiLabel);
                Conf.InfoFontSize = GUILayout.HorizontalSlider(Conf.InfoFontSize, 8f, 100f);
                GUILayout.Label(Tr("Author line font size", "谱师行字号") + ": " + Mathf.RoundToInt(Conf.InfoAuthorFontSize), _uiLabel);
                Conf.InfoAuthorFontSize = GUILayout.HorizontalSlider(Conf.InfoAuthorFontSize, 8f, 100f);
                GUILayout.Label(Tr("Music info font", "音乐信息字体"), _uiLabel);
                BeginUiRow();
                FontSelectButton(Tr("Follow global", "跟随全局"), "", ref Conf.InfoFontName);
                FontSelectButton(Tr("Default", "默认"), "@default", ref Conf.InfoFontName);
                for (int i = 0; i < _fontFiles.Count; i++)
                {
                    FontSelectButton(Path.GetFileNameWithoutExtension(_fontFiles[i]), Path.GetFileName(_fontFiles[i]), ref Conf.InfoFontName);
                }
                EndUiRow();
                Conf.InfoShadow = GUILayout.Toggle(Conf.InfoShadow, " " + Tr("Text shadow", "文字阴影"), _uiToggle);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionBar()
        {
            _foldBar = Foldout(Tr("Map time / Progress bar", "谱面时间 / 进度条"), _foldBar);
            if (_foldBar)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.ShowBox4 = GUILayout.Toggle(Conf.ShowBox4, " " + Tr("Show this box", "显示这个框"), _uiToggle);
                GUILayout.Space(2f);
                Conf.Box4Centered = GUILayout.Toggle(Conf.Box4Centered, " " + Tr("Center this box (only drag Y)", "该框水平居中（只能调高度）"), _uiToggle);
                GUILayout.Label(Tr("Progress bar style", "进度条款式"), _uiLabel);
                BeginUiRow();
                BarStyleButton(Tr("Bar", "长条"), BarStyle.Bar);
                BarStyleButton(Tr("Blocks", "方块"), BarStyle.Blocks);
                BarStyleButton(Tr("Bars", "竖线"), BarStyle.Bars);
                BarStyleButton(Tr("Dots", "圆点"), BarStyle.Dots);
                EndUiRow();
                GUILayout.Label(Tr("Bar width", "进度条宽度") + ": " + Mathf.RoundToInt(Conf.BarWidth), _uiLabel);
                Conf.BarWidth = GUILayout.HorizontalSlider(Conf.BarWidth, 40f, 1000f);
                Conf.BarFillFollowLabel = GUILayout.Toggle(Conf.BarFillFollowLabel, " " + Tr("Fill color follows label color", "填充色跟随标签颜色"), _uiToggle);
                if (!Conf.BarFillFollowLabel)
                {
                    ColorSetting(Tr("Fill color", "填充颜色"), ref Conf.BarFillColor);
                }
                ColorSetting(Tr("Empty color", "未走颜色"), ref Conf.BarEmptyColor);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionLayout()
        {
            _foldLayout = Foldout(Tr("Layout", "布局"), _foldLayout);
            if (_foldLayout)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.Locked = GUILayout.Toggle(Conf.Locked, " " + Tr("Lock box positions (cannot drag)", "锁定位置（不能拖动）"), _uiToggle);
                Conf.AutoAlign = GUILayout.Toggle(Conf.AutoAlign, " " + Tr(
                    "Auto Y align (box 1: BPM / Tiles, box 2: XACC / Progress / Attempt)",
                    "自动 Y 对齐（第 1 框 BPM / 格子，第 2 框 XACC / 进度 / 尝试）"), _uiToggle);
                if (Conf.AutoAlign)
                {
                    Conf.AutoCenter = GUILayout.Toggle(Conf.AutoCenter, " " + Tr("Center horizontally (only drag Y)", "水平居中（开启后只能调高度）"), _uiToggle);
                    GUILayout.Label(Tr("Box gap", "两框间距") + ": " + Mathf.RoundToInt(Conf.BoxGap), _uiLabel);
                    Conf.BoxGap = GUILayout.HorizontalSlider(Conf.BoxGap, 0f, 1000f);
                }
                GUILayout.Label(Tr("Font size", "字体大小") + ": " + Mathf.RoundToInt(Conf.FontSize), _uiLabel);
                Conf.FontSize = GUILayout.HorizontalSlider(Conf.FontSize, 10f, 40f);
                Conf.SlideIn = GUILayout.Toggle(Conf.SlideIn, " " + Tr("Slide the boxes in from the screen edge when a level starts", "进关卡时框从屏幕边缘滑入"), _uiToggle);
                if (Conf.SlideIn)
                {
                    GUILayout.Label(Tr("Slide-in duration", "滑入时长") + ": " + Conf.SlideInMs + " ms", _uiLabel);
                    Conf.SlideInMs = Mathf.RoundToInt(GUILayout.HorizontalSlider(Conf.SlideInMs, 150f, 1200f));
                }
                Conf.SlideOut = GUILayout.Toggle(Conf.SlideOut, " " + Tr("Slide the boxes out again when they disappear", "框消失时滑动离开"), _uiToggle);
                if (Conf.SlideOut)
                {
                    GUILayout.Label(Tr("Slide-out duration", "滑出时长") + ": " + Conf.SlideOutMs + " ms", _uiLabel);
                    Conf.SlideOutMs = Mathf.RoundToInt(GUILayout.HorizontalSlider(Conf.SlideOutMs, 80f, 1200f));
                }
                GUILayout.Space(2f);
                if (GUILayout.Button(Tr("Reset positions", "重置位置"), _uiButton))
                {
                    Conf.Box1X = 24f;
                    Conf.Box1Y = 24f;
                    Conf.Box2X = 24f;
                    Conf.Box2Y = 160f;
                    Conf.Box3X = 24f;
                    Conf.Box3Y = 296f;
                    Conf.Box4X = 24f;
                    Conf.Box4Y = 520f;
                    Conf.InfoX = 24f;
                    Conf.InfoY = 420f;
                    Conf.JudgeBarOffsetX = 0f;
                    Conf.JudgeBarOffsetY = 0f;
                    Conf.JudgeBarScale = 1f;
                    Conf.Judge.X = 24f;
                    Conf.Judge.Y = 940f;
                    Conf.Player.X = 420f;
                    Conf.Player.Y = 24f;
                    Conf.Player.W = 0f;
                    Conf.Player.H = 0f;
                }
                GUILayout.Label(Tr("Hold left mouse on a box in game to move it.", "在游戏中按住鼠标左键拖动框。"), _uiLabel);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionColors()
        {
            _foldColors = Foldout(Tr("Colors", "颜色"), _foldColors);
            if (_foldColors)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                ColorSetting(Tr("Label color", "标签颜色"), ref Conf.LabelColor);
                ColorSetting(Tr("Value color", "数值颜色"), ref Conf.ValueColor);
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionBoxStyle()
        {
            _foldBoxStyle = Foldout(Tr("Box style (all boxes)", "框样式（全部框）"), _foldBoxStyle);
            if (_foldBoxStyle)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(Tr("Applies to every box at once.", "对所有框生效。"), _uiLabel);

                GUILayout.Label(Tr("Preset style", "预设风格"), _uiLabel);
                BeginUiRow();
                BoxStyleButton(Tr("Default", "默认"), BoxStylePreset.Classic);
                BoxStyleButton(Tr("No grey background", "去掉灰底"), BoxStylePreset.NoFill);
                BoxStyleButton(Tr("No background + square", "去灰底 + 直角"), BoxStylePreset.Flat);
                EndUiRow();

                bool border = GUILayout.Toggle(Conf.GlobalBox.Border, " " + Tr("Show box border", "显示框边缘"), _uiToggle);
                if (border != Conf.GlobalBox.Border)
                {
                    Conf.GlobalBox.Border = border;
                    SyncBoxStylePreset();
                }
                bool fill = GUILayout.Toggle(Conf.GlobalBox.Fill, " " + Tr("Show grey background", "显示灰底"), _uiToggle);
                if (fill != Conf.GlobalBox.Fill)
                {
                    Conf.GlobalBox.Fill = fill;
                    SyncBoxStylePreset();
                }
                bool round = GUILayout.Toggle(Conf.GlobalBox.Round, " " + Tr("Rounded corners", "圆角边框"), _uiToggle);
                if (round != Conf.GlobalBox.Round)
                {
                    Conf.GlobalBox.Round = round;
                    Conf.Judge.Round = round;
                    SyncBoxStylePreset();
                }
                Color bgBefore = Conf.GlobalBox.BgColor;
                ColorSetting(Tr("Background color", "底色"), ref Conf.GlobalBox.BgColor);
                if (Conf.GlobalBox.BgColor != bgBefore)
                {
                    Conf.Judge.BgColor = Conf.GlobalBox.BgColor;
                    SyncBoxStylePreset();
                }
                GUILayout.Label(Conf.GlobalBox.Style == BoxStylePreset.Custom
                    ? Tr("Current: custom (edge / corners / background changed by hand).", "当前：自定义（边缘 / 圆角 / 底色是手动改的）。")
                    : Tr("Current: ", "当前：") + BoxStyleName(Conf.GlobalBox.Style), _uiLabel);
                if (GUILayout.Button(Tr("Restore the default box style", "恢复为默认外观"), _uiButton))
                {
                    ResetBoxStyle();
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionFont()
        {
            _foldFont = Foldout(Tr("Font", "字体"), _foldFont);
            if (_foldFont)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(Tr("Put .ttf / .otf files into Mods/InfoHud/Font", "把 .ttf / .otf 字体文件放进 Mods/InfoHud/Font"), _uiLabel);
                BeginUiRow();
                FontSelectButton(Tr("Default", "默认"), "", ref Conf.FontName);
                for (int i = 0; i < _fontFiles.Count; i++)
                {
                    FontSelectButton(Path.GetFileNameWithoutExtension(_fontFiles[i]), Path.GetFileName(_fontFiles[i]), ref Conf.FontName);
                }
                EndUiRow();
                GUILayout.Label(Tr("HUD font style", "HUD 字体样式"), _uiLabel);
                BeginUiRow();
                FontStyleButton(Tr("Normal", "常规"), FontStyle.Normal);
                FontStyleButton(Tr("Bold", "粗体"), FontStyle.Bold);
                FontStyleButton(Tr("Italic", "斜体"), FontStyle.Italic);
                FontStyleButton(Tr("Bold Italic", "粗斜体"), FontStyle.BoldAndItalic);
                EndUiRow();
                if (GUILayout.Button(Tr("Reload font list", "重新扫描字体"), _uiButton))
                {
                    ReloadFontList();
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionJudgeBar()
        {
            _foldJudge = Foldout(Tr("Judge bar", "判定条"), _foldJudge);
            if (_foldJudge)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.JudgeBarEnabled = GUILayout.Toggle(Conf.JudgeBarEnabled, " " + Tr("Enable adjustment (drag in game)", "启用调整（游戏内拖动）"), _uiToggle);
                if (Conf.JudgeBarEnabled)
                {
                    Conf.JudgeBarCentered = GUILayout.Toggle(Conf.JudgeBarCentered, " " + Tr("Center judge bar", "判定条居中"), _uiToggle);
                    GUILayout.Label(Tr("Judge bar scale", "判定条大小") + ": " + Conf.JudgeBarScale.ToString("0.00"), _uiLabel);
                    Conf.JudgeBarScale = GUILayout.HorizontalSlider(Conf.JudgeBarScale, 0.25f, 4f);
                    if (!Conf.JudgeBarCentered)
                    {
                        GUILayout.Label(Tr("Offset X", "水平偏移") + ": " + Mathf.RoundToInt(Conf.JudgeBarOffsetX), _uiLabel);
                        Conf.JudgeBarOffsetX = GUILayout.HorizontalSlider(Conf.JudgeBarOffsetX, -800f, 800f);
                    }
                    GUILayout.Label(Tr("Offset Y", "垂直偏移") + ": " + Mathf.RoundToInt(Conf.JudgeBarOffsetY), _uiLabel);
                    Conf.JudgeBarOffsetY = GUILayout.HorizontalSlider(Conf.JudgeBarOffsetY, -800f, 800f);
                    Conf.JudgeBarRestoreWhenHidden = GUILayout.Toggle(Conf.JudgeBarRestoreWhenHidden,
                        " " + Tr("Put the judge bar back to its default spot while every HUD is off",
                                 "HUD 全部关闭时判定条回到原位（再显示时回到上面的位置）"), _uiToggle);
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionJudgeDots()
        {
            _foldJudgeDots = Foldout(Tr("Judgement stats", "判定统计"), _foldJudgeDots);
            if (_foldJudgeDots)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                DrawJudgeSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionHide()
        {
            _foldHide = Foldout(Tr("Hide everything (hotkey)", "隐藏全部显示（快捷键）"), _foldHide);
            if (_foldHide)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.HideHotkeyEnabled = GUILayout.Toggle(Conf.HideHotkeyEnabled, " " + Tr("Enable the hotkey", "启用该快捷键"), _uiToggle);
                if (Conf.HideHotkeyEnabled)
                {
                    BeginUiRow();
                    Conf.HideHotkeyShift = UiRowToggle(Conf.HideHotkeyShift, " Shift +");
                    Conf.HideHotkeyCtrl = UiRowToggle(Conf.HideHotkeyCtrl, " Ctrl +");
                    Conf.HideHotkeyAlt = UiRowToggle(Conf.HideHotkeyAlt, " Alt +");
                    Conf.HideHotkeyKeyName = UiRowField(Conf.HideHotkeyKeyName ?? "", 120f);
                    EndUiRow();
                    GUILayout.Label(Tr("Restarting the game shows everything again.", "退出重进游戏自动恢复显示。"), _uiLabel);
                    GUILayout.Label(Tr("Current state: ", "当前状态：") + (DisplayHidden ? Tr("hidden", "已隐藏") : Tr("shown", "显示中")), _uiLabel);
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionEndText()
        {
            _foldEndText = Foldout(Tr("End screen text", "结算文本"), _foldEndText);
            if (_foldEndText)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Conf.EndTextCongrats = GUILayout.Toggle(Conf.EndTextCongrats, " " + Tr("Modify congratulations text", "修改庆贺文本"), _uiToggle);
                Conf.EndTextPerfect = GUILayout.Toggle(Conf.EndTextPerfect, " " + Tr("Modify all-perfect text", "修改完美无瑕文本"), _uiToggle);
                if (Conf.EndTextCongrats || Conf.EndTextPerfect)
                {
                    Conf.EndTextUseCustom = GUILayout.Toggle(Conf.EndTextUseCustom, " " + Tr("Use custom text", "使用自定义文本"), _uiToggle);
                    if (Conf.EndTextUseCustom)
                    {
                        Conf.EndTextCustom = GUILayout.TextField(Conf.EndTextCustom ?? "", _uiTextField);
                    }
                    else
                    {
                        GUILayout.Label(Tr("Default: artist - song", "默认：曲师 - 音乐"), _uiLabel);
                    }
                }
                GUILayout.Space(6f);
                Conf.EndResultsEnabled = GUILayout.Toggle(Conf.EndResultsEnabled,
                    " " + Tr("Show avg heart rate / clear time / TUF Score on the results screen",
                             "结算页显示 平均心率 / 通过时间 / TUF Score"), _uiToggle);
                if (Conf.EndResultsEnabled)
                {
                    ColorSetting(Tr("Results line: label color", "结算行：标签颜色"), ref Conf.EndResultsLabelColor);
                    ColorSetting(Tr("Results line: value color", "结算行：数值颜色"), ref Conf.EndResultsValueColor);
                }
                GUILayout.Label(Conf.EndResultsY == 0f
                    ? Tr("Results text Y offset: 0 (default position)", "结算文本 Y 轴调整：0（默认位置）")
                    : Tr("Results text Y offset", "结算文本 Y 轴调整") + ": " + Mathf.RoundToInt(Conf.EndResultsY).ToString(CultureInfo.InvariantCulture),
                    _uiLabel);
                Conf.EndResultsY = Mathf.Round(GUILayout.HorizontalSlider(Conf.EndResultsY, -300f, 300f));
                if (GUILayout.Button(Tr("Reset the Y offset to 0", "Y 轴偏移归零"), _uiButton))
                {
                    Conf.EndResultsY = 0f;
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionTuf()
        {
            _foldTuf = Foldout(Tr("TUF info", "TUF 信息"), _foldTuf);
            if (_foldTuf)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Tuf.DrawSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionHr()
        {
            _foldHr = Foldout(Tr("Heart rate", "心率"), _foldHr);
            if (_foldHr)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Hr.DrawSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionTime()
        {
            _foldTime = Foldout(Tr("Time", "时间"), _foldTime);
            if (_foldTime)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                DrawTimeSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionPlayer()
        {
            _foldPlayer = Foldout(Tr("Player (avatar + name)", "玩家（头像 + 名字）"), _foldPlayer);
            if (_foldPlayer)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                DrawPlayerSettings();
                GUILayout.EndVertical();
            }
        }

        /// <summary>歌词框（原文大字 + 翻译小字 + 对齐窗口入口）。</summary>
        private static void DrawSectionLyrics()
        {
            _foldLyrics = Foldout(Tr("Lyrics", "歌词"), _foldLyrics);
            if (_foldLyrics)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Lyrics.DrawSettings();
                GUILayout.EndVertical();
            }
        }

        /// <summary>Live danmaku box. Its recording toggle lives in the replay section.</summary>
        private static void DrawSectionLive()
        {
            _foldLive = Foldout(Tr("Live danmaku (Bilibili)", "直播弹幕（B 站）"), _foldLive);
            if (_foldLive)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                Live.DrawSettings();
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionPreset()
        {
            _foldPreset = Foldout(Tr("Presets", "预设"), _foldPreset);
            if (_foldPreset)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                if (_presetListAt <= 0f)
                {
                    ReloadPresetList();
                }
                BeginUiRow();
                Conf.PresetName = UiRowField(Conf.PresetName ?? "", 200f);
                if (UiRowButton(Tr("Save current settings", "保存当前设置"), 150f))
                {
                    if (SavePreset(Conf.PresetName))
                    {
                        Conf.Save(_entry);
                    }
                }
                if (UiRowButton(Tr("Reload list", "刷新列表"), 90f))
                {
                    ReloadPresetList();
                }
                EndUiRow();

                if (_presetFiles.Count == 0)
                {
                    GUILayout.Label(Tr("No presets saved yet.", "还没有保存任何预设。"), _uiLabel);
                }
                else
                {
                    float listH = Mathf.Min(168f, _presetFiles.Count * 27f + 10f);
                    _presetScroll = GUILayout.BeginScrollView(_presetScroll, GUILayout.Height(listH));
                    for (int i = 0; i < _presetFiles.Count; i++)
                    {
                        string path = _presetFiles[i];
                        BeginUiRow();
                        GUILayout.Label(PresetLabel(path), _uiLabel, GUILayout.MinWidth(80f));
                        if (UiRowButton(Tr("Apply", "应用"), 56f))
                        {
                            ApplyPresetFile(path);
                        }
                        if (UiRowButton(Tr("Overwrite", "覆盖"), 56f))
                        {
                            SavePreset(PresetLabel(path), true);
                        }
                        if (UiRowButton(Tr("Rename", "改名"), 56f))
                        {
                            _presetRename = path;
                            _presetRenameText = PresetLabel(path);
                            _presetDelete = null;
                        }
                        if (UiRowButton(Tr("Copy code", "复制码"), 70f))
                        {
                            ExportPresetCode(path);
                        }
                        if (UiRowButton(Tr("Delete", "删除"), 56f))
                        {
                            _presetDelete = path;
                            _presetRename = null;
                        }
                        EndUiRow();
                    }
                    GUILayout.EndScrollView();
                }

                if (!string.IsNullOrEmpty(_presetRename))
                {
                    GUILayout.Label(Tr("New name for \"", "把「") + PresetLabel(_presetRename)
                        + Tr("\":", "」改成："), _uiLabel);
                    BeginUiRow();
                    _presetRenameText = UiRowField(_presetRenameText ?? "", 200f);
                    if (UiRowButton(Tr("Rename it", "确定改名"), 100f))
                    {
                        if (RenamePresetFile(_presetRename, _presetRenameText))
                        {
                            _presetRename = null;
                        }
                    }
                    if (UiRowButton(Tr("Cancel", "取消"), 80f))
                    {
                        _presetRename = null;
                    }
                    EndUiRow();
                }

                if (!string.IsNullOrEmpty(_presetDelete))
                {
                    GUILayout.Label(Tr("Delete preset \"", "确定删除预设「") + PresetLabel(_presetDelete)
                        + Tr("\"? This cannot be undone.", "」吗？这一步不能撤销。"), _uiLabel);
                    BeginUiRow();
                    if (UiRowButton(Tr("Yes, delete", "确定删除"), 110f))
                    {
                        DeletePresetFile(_presetDelete);
                        _presetDelete = null;
                    }
                    if (UiRowButton(Tr("Cancel", "取消"), 80f))
                    {
                        _presetDelete = null;
                    }
                    EndUiRow();
                }

                GUILayout.Space(4f);
                if (GUILayout.Button(Tr("Generate a share code for the current settings (copies to clipboard)", "生成当前设置的分享码（自动复制）"), _uiButton))
                {
                    _exportCode = BuildPresetCode();
                    GUIUtility.systemCopyBuffer = _exportCode;
                    _presetMessage = Tr("Share code copied to clipboard", "分享码已复制到剪贴板");
                }
                if (!string.IsNullOrEmpty(_exportCode))
                {
                    GUILayout.TextField(_exportCode, _uiTextField);
                }

                GUILayout.Label(Tr("Paste a share code to import it", "粘贴分享码导入"), _uiLabel);
                Conf.PresetImportCode = GUILayout.TextField(Conf.PresetImportCode ?? "", _uiTextField);
                BeginUiRow();
                if (UiRowButton(Tr("Apply code", "应用分享码"), 110f))
                {
                    ApplyImportCode(false);
                }
                if (UiRowButton(Tr("Import as preset", "导入为预设"), 120f))
                {
                    ApplyImportCode(true);
                }
                if (UiRowButton(Tr("Clear", "清空"), 60f))
                {
                    Conf.PresetImportCode = "";
                    _presetMessage = "";
                }
                EndUiRow();
                if (!string.IsNullOrEmpty(_presetMessage))
                {
                    GUILayout.Label(_presetMessage, _uiLabel);
                }
                GUILayout.EndVertical();
            }
        }

        private static void DrawSectionReset()
        {
            _foldReset = Foldout(Tr("Reset all settings", "重置全部设置"), _foldReset);
            if (_foldReset)
            {
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.Label(Tr(
                    "Puts every setting back to the defaults of a fresh install:",
                    "把所有设置恢复成刚装好这个 mod 时的默认值："), _uiLabel);
                GUILayout.Label(Tr(
                    "Your data is kept: recorded .hrplay files, the TUF cache, attempt counts, font files, etc.",
                    "你的数据会保留：录下来的 .hrplay 回放、TUF 缓存、尝试次数、字体文件等。"), _uiLabel);
                if (!_resetConfirm)
                {
                    if (GUILayout.Button(Tr("Reset all settings...", "重置全部设置..."), _uiButton))
                    {
                        _resetConfirm = true;
                        _resetMessage = "";
                    }
                }
                else
                {
                    GUILayout.Label(Tr("Reset everything to default? This cannot be undone.", "确定要全部恢复默认吗？这一步不能撤销。"), _uiLabel);
                    BeginUiRow();
                    if (UiRowButton(Tr("Yes, reset", "确定重置"), 110f))
                    {
                        ResetAllSettings();
                    }
                    if (UiRowButton(Tr("Cancel", "取消"), 80f))
                    {
                        _resetConfirm = false;
                    }
                    EndUiRow();
                }
                if (!string.IsNullOrEmpty(_resetMessage))
                {
                    GUILayout.Label(_resetMessage, _uiLabel);
                }
                GUILayout.EndVertical();
            }
        }

        /// <summary>把全部设置恢复为默认值。</summary>
        private static void ResetAllSettings()
        {
            if (Meow.Active) return;
            _resetConfirm = false;
            try
            {
                Conf = new Settings();
                Conf.Save(_entry);
                ApplyUiBackend();
                _colorsInit = false;
                _uiLang = (UILanguage)(-1);
                _styleFrame = -1;
                _styleFontSize = -1f;
                _styleInfoFontSize = -1f;
                _styleInfoAuthorFontSize = -1f;
                _styleFontName = "";
                _styleInfoFontName = "";
                Hr.ResetReplayOnStartup();
                _resetMessage = Tr("All settings are back to default.", "全部设置已恢复默认。");
                _entry.Logger.Log("InfoHud: all settings reset to default");
            }
            catch (Exception e)
            {
                Main.LogException("ResetAllSettings", e);
                _resetMessage = Tr("Reset failed: ", "重置失败：") + e.Message;
            }
        }

        private static void ReloadFontList()
        {
            _fontFiles.Clear();
            try
            {
                string dir = Path.Combine(_entry.Path, "Font");
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    return;
                }
                foreach (string file in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext == ".ttf" || ext == ".otf" || ext == ".ttc")
                    {
                        _fontFiles.Add(file);
                    }
                }
            }
            catch (Exception e)
            {
                Main.LogException("ReloadFontList", e);
            }
        }

        private static Font GetUserFont()
        {
            return GetFontByFile(Conf.FontName);
        }

        private static Font GetFontByFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) || fileName == "@default")
            {
                return null;
            }
            string path = Path.Combine(_entry.Path, "Font", fileName);
            if (!File.Exists(path))
            {
                return null;
            }
            Font cached;
            if (_fontCache.TryGetValue(path, out cached))
            {
                return cached;
            }
            try
            {
                Font font = new Font(path);
                Hud.NoteFontSource(font, path);
                _fontCache[path] = font;
                return font;
            }
            catch (Exception e)
            {
                Main.LogException("GetFontByFile", e);
                return null;
            }
        }

        internal static void FontSelectButton(string text, string fontName, ref string target)
        {
            Color old = GUI.backgroundColor;
            if ((target ?? "") == fontName)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 140f))
            {
                target = fontName;
            }
            GUI.backgroundColor = old;
        }

        private static void FontStyleButton(string text, FontStyle style)
        {
            Color old = GUI.backgroundColor;
            if (Conf.HudFontStyle == style)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 70f))
            {
                Conf.HudFontStyle = style;
            }
            GUI.backgroundColor = old;

        }

        private static void LanguageButton(string text, UILanguage lang)
        {
            Color old = GUI.backgroundColor;
            if (Conf.Language == lang)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 100f))
            {
                Conf.Language = lang;
            }
            GUI.backgroundColor = old;
        }

        /// <summary>HUD 渲染后端选择（IMGUI / uGUI）。</summary>
        private static void HudBackendButton(string text, HudBackend backend)
        {
            Color old = GUI.backgroundColor;
            if (Conf.UiBackend == backend)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 120f))
            {
                if (Conf.UiBackend != backend)
                {
                    Conf.UiBackend = backend;
                    ApplyUiBackend();
                    Log("[ui] backend -> " + backend + DescribeHudState());
                    SaveSettingsNow();
                }
            }
            GUI.backgroundColor = old;
        }

        private static void BarStyleButton(string text, BarStyle style)
        {
            Color old = GUI.backgroundColor;
            if (Conf.BarStyle == style)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 70f))
            {
                Conf.BarStyle = style;
            }
            GUI.backgroundColor = old;
        }

        /// <summary>采样模式按钮，当前选中的亮绿，同 BarStyleButton。</summary>
        private static void SamplingModeButton(string text, SamplingMode mode)
        {
            Color old = GUI.backgroundColor;
            if (Conf.SamplingMode == mode)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 70f))
            {
                Conf.SamplingMode = mode;
            }
            GUI.backgroundColor = old;
        }

        // ---------- 框样式预设 ----------

        /// <summary>套用一整套框样式。</summary>
        internal static void ApplyBoxStylePreset(BoxStylePreset preset)
        {
            if (preset == BoxStylePreset.Custom)
            {
                return;
            }
            Conf.GlobalBox.Border = true;
            Conf.GlobalBox.Fill = preset == BoxStylePreset.Classic;
            Conf.GlobalBox.Round = preset != BoxStylePreset.Flat;
            Conf.Judge.Round = Conf.GlobalBox.Round;
            Conf.GlobalBox.Style = preset;
            RequestSave();
        }

        /// <summary>按预设风格重新套用边缘 / 灰底 / 圆角三个开关。</summary>
        public static void ApplyBoxStyleFromSetting()
        {
            ApplyBoxStylePreset(Conf.GlobalBox.Style);
        }

        public static void SyncBoxStyleFromValuesNow()
        {
            SyncBoxStylePreset();
            RequestSave();
        }

        /// <summary>手动改了边缘 / 灰底 / 圆角之后，把 Style 重新对到「最像的那个预设」； 都不像就是 Custom（设置页会写「当前：自定义」）。</summary>
        private static void SyncBoxStylePreset()
        {
            bool border = Conf.GlobalBox.Border;
            bool fill = Conf.GlobalBox.Fill;
            bool round = Conf.GlobalBox.Round;
            if (border && fill && round)
            {
                Conf.GlobalBox.Style = BoxStylePreset.Classic;
            }
            else if (border && !fill && round)
            {
                Conf.GlobalBox.Style = BoxStylePreset.NoFill;
            }
            else if (border && !fill && !round)
            {
                Conf.GlobalBox.Style = BoxStylePreset.Flat;
            }
            else
            {
                Conf.GlobalBox.Style = BoxStylePreset.Custom;
            }
        }

        /// <summary>把「框样式」整块恢复成默认 —— 描边 + 灰底 + 圆角 + 纯白底色， 判定统计框那两个被覆盖的同名项也一起回去。</summary>
        internal static void ResetBoxStyle()
        {
            Conf.GlobalBox.Border = true;
            Conf.GlobalBox.Round = true;
            Conf.GlobalBox.Fill = true;
            Conf.GlobalBox.BgColor = Color.white;
            Conf.GlobalBox.Style = BoxStylePreset.Classic;
            Conf.Judge.Round = true;
            Conf.Judge.BgColor = Color.white;
            RequestSave();
        }

        /// <summary>无参入口：按当前设置套用一次。</summary>
        public static void ResetBoxStyleFromUi()
        {
            ResetBoxStyle();
        }

        internal static string BoxStyleName(BoxStylePreset preset)
        {
            switch (preset)
            {
                case BoxStylePreset.Classic: return Tr("default (outline + grey background + rounded)", "默认（描边 + 灰底 + 圆角）");
                case BoxStylePreset.NoFill: return Tr("no grey background (outline + rounded)", "去掉灰底（描边 + 圆角）");
                case BoxStylePreset.Flat: return Tr("no background + square", "去灰底 + 直角");
                default: return Tr("custom", "自定义");
            }
        }

        private static void BoxStyleButton(string text, BoxStylePreset preset)
        {
            Color old = GUI.backgroundColor;
            if (Conf.GlobalBox.Style == preset)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 100f))
            {
                ApplyBoxStylePreset(preset);
            }
            GUI.backgroundColor = old;
        }

        internal static void ColorSetting(string label, ref Color color)
        {
            float labW = FitWidth(_uiLabel, label, 90f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _uiLabel, GUILayout.Width(labW));
            Rect preview = GUILayoutUtility.GetRect(48f, 18f, GUILayout.Width(48f));
            Color oldColor = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(preview, Texture2D.whiteTexture);
            GUI.color = oldColor;
            GUILayout.Label(" R", _uiLabel, GUILayout.Width(20f));
            color.r = GUILayout.HorizontalSlider(color.r, 0f, 1f, GUILayout.ExpandWidth(true));
            GUILayout.Label(" G", _uiLabel, GUILayout.Width(20f));
            color.g = GUILayout.HorizontalSlider(color.g, 0f, 1f, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Space(Mathf.Min(labW + 68f, _uiWidth * 0.33f));
            GUILayout.Label(" B", _uiLabel, GUILayout.Width(20f));
            color.b = GUILayout.HorizontalSlider(color.b, 0f, 1f, GUILayout.ExpandWidth(true));
            GUILayout.Label(" A", _uiLabel, GUILayout.Width(20f));
            color.a = GUILayout.HorizontalSlider(color.a, 0f, 1f, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        internal static void ColorSettingLine(string label, ref Color color)
        {
            ColorSetting(label, ref color);
        }

        /// <summary>时间框的设置项。</summary>
        private static void DrawTimeSettings()
        {
            Conf.Time.Enabled = GUILayout.Toggle(Conf.Time.Enabled, " " + Tr("Enable time box", "启用时间框"), _uiToggle);
            if (!Conf.Time.Enabled)
            {
                return;
            }
            Conf.Time.ShowZone = GUILayout.Toggle(Conf.Time.ShowZone, " " + Tr("Show time zone, e.g. (UTC+8)", "显示时区，例如 (UTC+8)"), _uiToggle);
            Conf.Time.OnlyInGame = GUILayout.Toggle(Conf.Time.OnlyInGame, " " + Tr("Only show inside a level", "只在游玩关卡时显示"), _uiToggle);
            GUILayout.Label(Tr("Font size", "字号") + ": " + Conf.Time.FontSize, _uiLabel);
            Conf.Time.FontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(Conf.Time.FontSize, 8f, 100f));
            GUILayout.Label(Conf.Time.W > 0f
                ? Tr("Box width", "框宽") + ": " + Mathf.RoundToInt(Conf.Time.W)
                : Tr("Box width: auto", "框宽：自动"), _uiLabel);
            Conf.Time.W = Mathf.Round(GUILayout.HorizontalSlider(Conf.Time.W, 0f, 800f));
            GUILayout.Label(Conf.Time.H > 0f
                ? Tr("Box height", "框高") + ": " + Mathf.RoundToInt(Conf.Time.H)
                : Tr("Box height: auto", "框高：自动"), _uiLabel);
            Conf.Time.H = Mathf.Round(GUILayout.HorizontalSlider(Conf.Time.H, 0f, 400f));
            GUILayout.Label(Tr("Format: 2026-10-02 21:15:55.", "格式：2026-10-02 21:15:55。"), _uiLabel);
            if (GUILayout.Button(Tr("Reset time box position and size", "重置时间框位置与大小"), _uiButton))
            {
                Conf.Time.X = 24f;
                Conf.Time.Y = 820f;
                Conf.Time.W = 0f;
                Conf.Time.H = 0f;
                RequestSave();
            }
        }

        /// <summary>玩家框的设置项。</summary>
        private static void DrawPlayerSettings()
        {
            PlayerSettings s = Conf.Player;
            s.Enabled = GUILayout.Toggle(s.Enabled, " " + Tr("Enable player box (avatar + name)", "启用玩家框（头像 + 名字）"), _uiToggle);
            if (!s.Enabled)
            {
                GUILayout.Label(Tr("Turn it on, then drag the box in game to move it.", "打开之后在游戏里按住左键拖动这个框。"), _uiLabel);
                return;
            }

            s.UseSteamName = GUILayout.Toggle(s.UseSteamName, " " + Tr("Use the Steam nickname", "用 Steam 昵称"), _uiToggle);
            if (!s.UseSteamName)
            {
                GUILayout.Label(Tr("Player name", "玩家名字"), _uiLabel);
                s.PlayerName = GUILayout.TextField(s.PlayerName ?? "", _uiTextField);
            }
            s.OnlyInGame = GUILayout.Toggle(s.OnlyInGame, " " + Tr("Only show inside a level", "只在游玩关卡时显示"), _uiToggle);
            if (s.OnlyInGame)
            {
                GUILayout.Label(InGameForBoxes()
                    ? Tr("Now in a level: the box is shown.", "当前在关卡里：框正在显示。")
                    : Tr("Not in a level now: the box stays hidden until you enter one.", "当前不在关卡里：框已隐藏，进关卡才会出现。"), _uiLabel);
            }

            GUILayout.Label(Tr("Avatar size", "头像大小") + ": " + Mathf.RoundToInt(s.AvatarSize), _uiLabel);
            s.AvatarSize = Mathf.Round(GUILayout.HorizontalSlider(s.AvatarSize, 16f, 256f));
            s.AvatarRound = GUILayout.Toggle(s.AvatarRound, " " + Tr("Round avatar", "圆形头像"), _uiToggle);
            GUILayout.Label(Tr("Gap between avatar and name", "头像与名字的间距") + ": " + Mathf.RoundToInt(s.Gap), _uiLabel);
            s.Gap = Mathf.Round(GUILayout.HorizontalSlider(s.Gap, 0f, 120f));

            GUILayout.Label(s.FontSize > 0
                ? Tr("Name font size", "名字字号") + ": " + s.FontSize
                : Tr("Name font size: follows the global font size", "名字字号：跟随全局字号"), _uiLabel);
            s.FontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(s.FontSize, 0f, 100f));

            s.NameFollowValue = GUILayout.Toggle(s.NameFollowValue, " " + Tr("Name color follows the global value color", "名字颜色跟随全局数值颜色"), _uiToggle);
            if (!s.NameFollowValue)
            {
                ColorSetting(Tr("Name color", "名字颜色"), ref s.NameColor);
            }
            s.ShowShadow = GUILayout.Toggle(s.ShowShadow, " " + Tr("Text shadow", "文字阴影"), _uiToggle);

            GUILayout.Label(s.W > 0f
                ? Tr("Box width", "框宽") + ": " + Mathf.RoundToInt(s.W)
                : Tr("Box width: auto", "框宽：自动"), _uiLabel);
            s.W = Mathf.Round(GUILayout.HorizontalSlider(s.W, 0f, 1000f));
            GUILayout.Label(s.H > 0f
                ? Tr("Box height", "框高") + ": " + Mathf.RoundToInt(s.H)
                : Tr("Box height: auto", "框高：自动"), _uiLabel);
            s.H = Mathf.Round(GUILayout.HorizontalSlider(s.H, 0f, 500f));

            GUILayout.Label(Tr("Avatar image (png / jpg in Mods/InfoHud/Avatar)", "头像图片（png / jpg 放进 Mods/InfoHud/Avatar）"), _uiLabel);
            BeginUiRow();
            AvatarSelectButton(Tr("None", "不使用"), "");
            for (int i = 0; i < _avatarFiles.Count; i++)
            {
                AvatarSelectButton(Path.GetFileNameWithoutExtension(_avatarFiles[i]), Path.GetFileName(_avatarFiles[i]));
            }
            EndUiRow();
            s.UseSteamAvatar = GUILayout.Toggle(s.UseSteamAvatar, " " + Tr("Use the Steam avatar when no image is picked", "没选图片时用 Steam 头像"), _uiToggle);
            if (GUILayout.Button(Tr("Reload avatar list / image", "重新扫描头像"), _uiButton))
            {
                ReloadPlayerAvatar();
            }

            string avatarState = PlayerAvatarState;
            GUILayout.Label(Tr("Name: ", "名字：") + PlayerDisplayName() + "   " + Tr("Avatar: ", "头像：") + avatarState, _uiLabel);

            if (GUILayout.Button(Tr("Reset player box position and size", "重置玩家框位置与大小"), _uiButton))
            {
                s.X = 420f;
                s.Y = 24f;
                s.W = 0f;
                s.H = 0f;
                s.AvatarSize = 64f;
                s.Gap = 12f;
                RequestSave();
            }
        }

        // ---------- 判定统计框 ----------

        /// <summary>设置页里的「回放心率与时间」：启动开关 + 记录（记录心率 / 记录时间）+ 回放。</summary>
        private static void DrawReplayFeatureSettings()
        {
            bool boxes = ReplayBoxesShown;
            bool oldEnabled = GUI.enabled;
            Conf.Replay.Enabled = GUILayout.Toggle(Conf.Replay.Enabled, " " + Tr(
                "Enable replay feature (master switch: when off, nothing is recorded or saved)",
                "回放功能总开关（关闭后不录制、不保存回放文件）"), _uiToggle);
            if (!Conf.Replay.Enabled)
            {
                GUILayout.Label(Tr("Replay feature is off; nothing is recorded or saved.",
                    "回放功能已关闭：不会录制或保存回放文件。"), _uiLabel);
                return;
            }
            if (!boxes)
            {
                GUILayout.Label(Tr(
                    "Turn on the heart-rate box, the time box or the live danmaku box first - otherwise there is nowhere to show the replayed values.",
                    "先打开「心率框」「时间框」或「直播弹幕框」——不然回放出来的数据没地方显示。"), _uiLabel);
            }
            GUI.enabled = boxes;
            GUILayout.Space(6f);
            Hr.DrawRecordSettings();
            GUILayout.Space(6f);
            Hr.DrawSaveSettings();
            GUILayout.Space(6f);
            Live.DrawRecordSettings();
            GUILayout.Space(6f);
            Hr.DrawReplayFileSettings();
            GUI.enabled = oldEnabled;
        }

    }
}
