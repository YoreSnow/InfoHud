using System;
using UnityEngine;

namespace InfoHud
{
    /// <summary>把游戏切成「无边框全屏窗口」，或在需要时恢复切换前的显示模式。</summary>
    internal static class WindowMode
    {
        private static bool _saved;
        private static FullScreenMode _oldMode = FullScreenMode.Windowed;
        private static int _oldW = -1;
        private static int _oldH = -1;
        private static float _autoApplyAt = -1f;

        /// <summary>当前是否已经切成了无边框窗口。</summary>
        internal static bool Applied { get; private set; }

        /// <summary>启动后延迟自动应用（等游戏把自己的显示设置刷完，否则会被它覆盖回去）。</summary>
        internal static void ScheduleAutoApply(float delay)
        {
            if (Main.Conf != null && Main.Conf.WindowedForCapture)
            {
                _autoApplyAt = Time.realtimeSinceStartup + Mathf.Max(0.5f, delay);
            }
        }

        internal static void Tick()
        {
            if (_autoApplyAt > 0f && Time.realtimeSinceStartup >= _autoApplyAt)
            {
                _autoApplyAt = -1f;
                Apply(true);
            }
        }

        /// <summary>切换。</summary>
        internal static void Apply(bool on)
        {
            try
            {
                if (on)
                {
                    if (Applied)
                    {
                        return;
                    }
                    _oldMode = Screen.fullScreenMode;
                    _oldW = Screen.width;
                    _oldH = Screen.height;
                    _saved = true;
                    int w = Mathf.Max(640, _oldW);
                    int h = Mathf.Max(480, _oldH);
                    Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
                    Applied = true;
                    Main.Log("[window] 已切换为无边框全屏窗口 " + w + "x" + h + "（OBS 窗口采集可以抓到了）");
                }
                else
                {
                    if (!Applied)
                    {
                        return;
                    }
                    if (_saved && _oldW > 0 && _oldH > 0)
                    {
                        Screen.SetResolution(_oldW, _oldH, _oldMode);
                        Main.Log("[window] 已恢复原显示模式 " + _oldMode + " " + _oldW + "x" + _oldH);
                    }
                    else
                    {
                        Screen.fullScreenMode = FullScreenMode.ExclusiveFullScreen;
                        Main.Log("[window] 已恢复为独占全屏");
                    }
                    Applied = false;
                }
            }
            catch (Exception e)
            {
                Main.Log("[window] 切换失败: " + e.Message);
            }
        }
    }
}
