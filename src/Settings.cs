using System;
using System.Collections.Generic;
using UnityEngine;
using UnityModManagerNet;

namespace InfoHud
{
    [Serializable]
    public class AttemptEntry
    {
        public string Key;
        public int Count;
        public int FromStart;
    }

    [Serializable]
    public class AttemptStore
    {
        public List<AttemptEntry> Entries = new List<AttemptEntry>();
    }

    public enum UILanguage
    {
        English = 0,
        Chinese = 1
    }

    public enum BarStyle
    {
        Bar = 0,
        Blocks = 1,
        Bars = 2,
        Dots = 3
    }

    /// <summary>HUD 用哪套 UI 系统画。</summary>
    public enum HudBackend
    {
        ImGui = 0,
        Ugui = 1
    }

    /// <summary>框内文字的采样模式。</summary>
    public enum SamplingMode
    {
        PowerSaving = 0,
        Performance = 1
    }

    /// <summary>全局框样式的**预设风格**。</summary>
    public enum BoxStylePreset
    {
        Classic = 0,
        NoFill = 1,
        Flat = 2,
        Custom = 3
    }

    /// <summary>单独的「时间」框。</summary>
    public class TimeSettings
    {
        public bool Enabled;
        public float X = 24f;
        public float Y = 820f;
        /// <summary>显示时区前缀，例如 (UTC+8)。</summary>
        public bool ShowZone = true;
        /// <summary>只在游戏内（真正进关卡）显示。</summary>
        public bool OnlyInGame;
        /// <summary>这个框自己的字号（默认跟主字号一样是 18）。</summary>
        public int FontSize = 18;
        /// <summary>框宽，0 = 按文字自动。</summary>
        public float W;
        /// <summary>框高，0 = 按文字自动。</summary>
        public float H;
    }

    /// <summary>这是**设置页里的一个选项**（不是屏幕上的框）——「回放心率与时间」。</summary>
    public class ReplaySettings
    {
        /// <summary>Master switch: when off, no recording, no replay files saved, and no playback.</summary>
        public bool Enabled;
    }

        /// <summary>全局框样式 —— 设置页「框样式（全部框）」里一键调整**所有框**的 边缘显隐 / 圆角 / 底色（四个信息框、TUF 框、心率框、时间框、判定统计框全部生效）。</summary>
    public class GlobalBoxSettings
    {
        /// <summary>是否画外圈描边。</summary>
        public bool Border = true;
        /// <summary>圆角（false = 直角）。</summary>
        public bool Round = true;
        public Color BgColor = Color.white;
        /// <summary>是否画「灰底」（框里那层黑色半透明填充）。</summary>
        public bool Fill = true;
        /// <summary>当前套用的预设风格（只在设置页里当"选中态"与分享码用； 单独改边缘 / 圆角 / 底色会自动变成 Custom）。</summary>
        public BoxStylePreset Style = BoxStylePreset.Classic;
    }

    /// <summary>「玩家」框 —— 显示头像 + 玩家名字（例如 `头像 XiaoSnowYW`）。</summary>
    public class PlayerSettings
    {
        public bool Enabled;
        public float X = 420f;
        public float Y = 24f;
        /// <summary>头像边长（像素），正方形；圆角模式下就是圆的直径。</summary>
        public float AvatarSize = 64f;
        /// <summary>头像与名字之间的间距。</summary>
        public float Gap = 12f;
        /// <summary>名字字号，0 = 跟随全局字号（与其它框「0 = 自动」同一约定）。</summary>
        public int FontSize;
        /// <summary>头像画成圆形（关掉 = 方图，居中裁切成正方形）。</summary>
        public bool AvatarRound = true;
        /// <summary>名字颜色跟随全局「数值颜色」（默认 true = 与其它框的数值一致）。</summary>
        public bool NameFollowValue = true;
        /// <summary>关掉 NameFollowValue 后用这个颜色。</summary>
        public Color NameColor = Color.white;
        /// <summary>名字带一层黑色描影（谱面底色亮的时候才看得清）。</summary>
        public bool ShowShadow = true;
        /// <summary>只在游戏内（真正进关卡）显示，与时间框 / 心率框同一套开关。</summary>
        public bool OnlyInGame;
        /// <summary>名字用 Steam 昵称（取不到时自动退回 PlayerName / Windows 用户名）。</summary>
        public bool UseSteamName = true;
        /// <summary>没选本地头像时用 Steam 头像。</summary>
        public bool UseSteamAvatar = true;
        /// <summary>自定义玩家名字（UseSteamName 关掉、或 Steam 取不到时用它）。</summary>
        public string PlayerName = "";
        /// <summary>头像文件名（`Mods/InfoHud/Avatar` 下，留空 = 不用本地图片）。</summary>
        public string AvatarFile = "";
        /// <summary>框宽，0 = 按内容自动（与时间框同一约定）。</summary>
        public float W;
        /// <summary>框高，0 = 按内容自动。</summary>
        public float H;
    }

    /// <summary>判定统计框。</summary>
    public class JudgeSettings
    {
        public bool Enabled;
        public float X = 24f;
        public float Y = 940f;
        /// <summary>false = 横排（一组「圆点+数量」在左、数量紧随圆点右侧，九组排成一行，从左到右）， true = 竖排（圆点在左、数量在右，八行从上到下）。</summary>
        public bool Vertical;
        /// <summary>圆点直径（像素）。</summary>
        public float DotSize = 16f;
        /// <summary>相邻两组（一个圆点 + 一个数字为一组）之间的间距。</summary>
        public float Gap = 8f;
        /// <summary>一组之内圆点与数字的间距，0 = 自动（约为圆点直径的 28%，和 ~ 写死的行为一致；与其它框的「0 = 自动」同一个约定）。</summary>
        public float InnerGap;
        /// <summary>数量数字的字号，0 = 跟随全局字号（和其它框的「0 = 自动」一个约定）。</summary>
        public int FontSize;
        /// <summary>true = 圆角边框（默认，和其它框一致），false = 直角。</summary>
        public bool Round = true;
        /// <summary>框的底色。</summary>
        public Color BgColor = Color.white;
        /// <summary>框宽，0 = 按内容自动（与时间框的「0 = 自动」同一约定）。</summary>
        public float W;
        /// <summary>框高，0 = 按内容自动。</summary>
        public float H;
        /// <summary>数量数字的颜色（显示内容颜色），默认白色。</summary>
        public Color TextColor = Color.white;
        /// <summary>数量数字是否跟随全局「数值颜色」。</summary>
        public bool TextFollowValue = true;
    }

    public class Settings : UnityModManager.ModSettings
    {
        /// <summary>这套 HUD 坐标是在多高的分辨率下调出来的（参考高度）。</summary>
        public int LayoutRefHeight;

        /// <summary>HUD 用 IMGUI 还是 uGUI 画。</summary>
        public HudBackend UiBackend = HudBackend.ImGui;

        public float Box1X = 24f;
        public float Box1Y = 24f;
        public float Box2X = 24f;
        public float Box2Y = 160f;
        public float Box3X = 24f;
        public float Box3Y = 296f;
        public float Box4X = 24f;
        public float Box4Y = 520f;
        public float FontSize = 18f;
        public string FontName = "";
        public FontStyle HudFontStyle = FontStyle.Bold;
        public bool ShowBox1;
        public bool ShowBox2;
        public bool ShowBox3;
        public bool ShowBox4;
        public bool Box4Centered;
        public BarStyle BarStyle = BarStyle.Bar;
        public bool BarFillFollowLabel;
        public Color BarFillColor = new Color(0.604f, 0.82f, 1f, 1f);
        public Color BarEmptyColor = Color.white;
        public float BarWidth = 144f;
        public bool JudgeBarEnabled;
        public bool JudgeBarCentered;
        public float JudgeBarOffsetX;
        public float JudgeBarOffsetY;
        public float JudgeBarScale = 1f;
        public bool EndTextCongrats;
        public bool EndTextPerfect;
        public bool EndTextUseCustom;
        public string EndTextCustom = "";
        /// <summary>结算页在游戏自带的「精准度 … 已用检查点」那一行下面， 追加一行「平均心率 / 通过时间 / TUF Score」（三个数据之间用空格隔开）。</summary>
        public bool EndResultsEnabled;
        /// <summary>把结算文本（含上面追加的那一行）整体上下挪，单位像素， 正数往下、负数往上。</summary>
        public float EndResultsY;
        /// <summary>/// 追加那一行的标签色 / 数值色，默认都是白色（和游戏自己的结算文本一致）。</summary>
        public Color EndResultsLabelColor = Color.white;
        public Color EndResultsValueColor = Color.white;
        public bool ShowInfo;
        public bool HideGameInfo;
        public float InfoX = 24f;
        public float InfoY = 420f;
        public float InfoFontSize = 18f;
        public float InfoAuthorFontSize = 15f;
        public string InfoFontName = "";
        public bool InfoShadow = true;
        public bool Locked;
        /// <summary>游戏启动时强制切换成无边框全屏窗口。</summary>
        public bool WindowedForCapture;
        public bool AutoAlign;
        public bool AutoCenter;
        public float BoxGap = 12f;
        public bool AbbreviateBpm;
        /// <summary>进关卡时各框从「离自己最近的那条屏幕边」滑进屏幕 —— 靠左的从左滑、靠下的从下滑……只影响刚进谱那一下，之后的拖动 / 显示不受影响。</summary>
        public bool SlideIn = true;
        /// <summary>滑入时长（毫秒，120~2000；面板上是 150~1200 的滑条）。</summary>
        public int SlideInMs = 450;
        /// <summary>框**消失**时也滑动离开 —— 从离自己最近的那条屏幕边滑出去， 与滑入同一套几何（只是方向反过来）。</summary>
        public bool SlideOut = true;
        /// <summary>滑出时长（毫秒）。</summary>
        public int SlideOutMs = 380;
        /// <summary>InfoHud 的显示**全部关掉**时（「隐藏全部」快捷键，或所有框 / 音乐信息 / 判定统计 / 时间框 / 心率框 / 玩家框 / TUF 框一个个关掉），游戏自带的判定条 回到它自己的原位与原始大小；重新显示时再套回这里设的「判定条」偏移。</summary>
        public bool JudgeBarRestoreWhenHidden = true;
        public SamplingMode SamplingMode = SamplingMode.Performance;
        /// <summary>Write detailed diagnostic logs, which may contain private information.</summary>
        public bool DetailedLog;
        public bool TileCountExcludeAuto;
        public bool HideHotkeyEnabled = true;
        public bool HideHotkeyShift = true;
        public bool HideHotkeyCtrl;
        public bool HideHotkeyAlt;
        public string HideHotkeyKeyName = "F2";
        public Color LabelColor = new Color(0.604f, 0.82f, 1f, 1f);
        public Color ValueColor = Color.white;
        public UILanguage Language = UILanguage.Chinese;
        public TufSettings Tuf = new TufSettings();
        public HrSettings Hr = new HrSettings();
        public TimeSettings Time = new TimeSettings();
        public ReplaySettings Replay = new ReplaySettings();
        public JudgeSettings Judge = new JudgeSettings();
        public GlobalBoxSettings GlobalBox = new GlobalBoxSettings();
        public PlayerSettings Player = new PlayerSettings();
        /// <summary>歌词框。</summary>
        public LyricsSettings Lyrics = new LyricsSettings();
        /// <summary>直播弹幕框。</summary>
        public LiveSettings Live = new LiveSettings();

        /// <summary>预设 / 分享码的输入缓冲。</summary>
        public string PresetName = "";
        public string PresetImportCode = "";

        public override void Save(UnityModManager.ModEntry modEntry)
        {
            if (Meow.Active) return;
            Save(this, modEntry);
        }
    }
}
