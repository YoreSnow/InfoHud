using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace InfoHud
{
    /// <summary>开机自检。</summary>
    internal static class SelfCheck
    {
        /// <summary>检查项总数（汇总行里的分母）。</summary>
        private const int TotalChecks = 7;

        /// <summary>失败项的简短中文描述，拼成一行给设置页顶部显示（空串 = 全部通过）。</summary>
        internal static string Summary = "";

        /// <summary>在 Main.Load 末尾（Harmony 与各子系统 Init 之后）调用一次。</summary>
        internal static void Run()
        {
            int passed = 0;
            StringBuilder missing = new StringBuilder();
            StringBuilder detail = new StringBuilder();

            try
            {
                // ---- 1. 游戏 / Unity 版本（只记录，永远算通过）----
                string gameVersion = Safe(() => Application.version);
                string unityVersion = Safe(() => Application.unityVersion);
                passed++;
                detail.Append(" game=").Append(Or(gameVersion, "?"))
                      .Append(" unity=").Append(Or(unityVersion, "?"));

                // ---- 2. Steamworks（反射，与 SteamPersonaName 同一套探测方式）----
                string steam;
                if (ProbeSteam(out steam))
                {
                    passed++;
                    detail.Append(" steam=").Append(steam);
                }
                else
                {
                    AppendMissing(missing, "Steamworks");
                    detail.Append(" steam=MISSING");
                }

                // ---- 3. ImageConversion.LoadImage(Texture2D, byte[])（TUF 图标依赖它）----
                MethodInfo load = null;
                try
                {
                    load = typeof(ImageConversion).GetMethod(
                        "LoadImage", new Type[] { typeof(Texture2D), typeof(byte[]) });
                }
                catch
                {
                }
                if (load != null)
                {
                    passed++;
                    detail.Append(" imgconv=ok");
                }
                else
                {
                    AppendMissing(missing, "ImageConversion.LoadImage");
                    detail.Append(" imgconv=MISSING");
                }

                // ---- 4. HrBridge.exe（心率桥；用户没用心率也需要它在那儿）----
                string bridgePath = "";
                try
                {
                    bridgePath = HrBridgeHost.BridgeExePath();
                }
                catch
                {
                }
                if (bridgePath.Length > 0 && File.Exists(bridgePath))
                {
                    passed++;
                    detail.Append(" bridge=ok");
                }
                else
                {
                    AppendMissing(missing, "HrBridge.exe");
                    detail.Append(" bridge=MISSING");
                }

                // ---- 5. tuf_cache.json（不存在是正常状态，只记录大小）----
                string cachePath = "";
                try
                {
                    cachePath = Tuf.CacheFile;
                }
                catch
                {
                }
                long cacheBytes = -1;
                try
                {
                    if (!string.IsNullOrEmpty(cachePath) && File.Exists(cachePath))
                    {
                        cacheBytes = new FileInfo(cachePath).Length;
                    }
                }
                catch
                {
                }
                passed++;
                detail.Append(" tufcache=").Append(cacheBytes >= 0
                    ? (cacheBytes / 1024) + "KB"
                    : "absent");

                // ---- 6. HUD 后端与 uGUI 可用性 ----
                HudBackend backend = HudBackend.ImGui;
                try
                {
                    if (Main.Conf != null) backend = Main.Conf.UiBackend;
                }
                catch
                {
                }
                if (backend == HudBackend.Ugui)
                {
                    bool ready = false;
                    try
                    {
                        UguiHud.EnsureVisible();
                        ready = UguiHud.Ready;
                    }
                    catch
                    {
                    }
                    if (ready)
                    {
                        passed++;
                        detail.Append(" backend=uGUI(canvas ok)");
                    }
                    else
                    {
                        AppendMissing(missing, "uGUI canvas");
                        detail.Append(" backend=uGUI(canvas MISSING)");
                    }
                }
                else
                {
                    passed++;
                    detail.Append(" backend=IMGUI");
                }

                // ---- 7. 系统字体（设置页外框 / 中文回退都靠它）----
                bool fontOk = false;
                try
                {
                    string[] probes = { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Arial" };
                    for (int i = 0; i < probes.Length && !fontOk; i++)
                    {
                        Font f = null;
                        try
                        {
                            f = Font.CreateDynamicFontFromOSFont(probes[i], 18);
                        }
                        catch
                        {
                        }
                        if (f != null) fontOk = true;
                    }
                }
                catch
                {
                }
                if (fontOk)
                {
                    passed++;
                    detail.Append(" font=ok");
                }
                else
                {
                    AppendMissing(missing, "system font");
                    detail.Append(" font=MISSING");
                }

                Summary = missing.Length > 0
                    ? "自检：" + missing.ToString()
                    : "";
            }
            catch (Exception e)
            {
                Summary = "自检：" + e.GetType().Name;
                AppendMissing(missing, e.GetType().Name);
            }

            string line = "[selfcheck] ok=" + passed + "/" + TotalChecks
                + " missing=" + (missing.Length > 0 ? missing.ToString() : "-")
                + detail;
            try
            {
                Main.Log(line);
            }
            catch
            {
            }
        }

        private static void AppendMissing(StringBuilder sb, string what)
        {
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(what);
        }

        /// <summary>反射探测 Steamworks：IsValid / Name / SteamId 三个静态成员。</summary>
        private static bool ProbeSteam(out string info)
        {
            info = "";
            try
            {
                Type client = FindType("Steamworks.SteamClient");
                if (client == null)
                {
                    return false;
                }
                PropertyInfo valid = client.GetProperty("IsValid", BindingFlags.Public | BindingFlags.Static);
                object ok = valid != null ? valid.GetValue(null, null) : null;
                if (!(ok is bool) || !(bool)ok)
                {
                    return false;
                }
                PropertyInfo nameProp = client.GetProperty("Name", BindingFlags.Public | BindingFlags.Static);
                object name = nameProp != null ? nameProp.GetValue(null, null) : null;
                PropertyInfo idProp = client.GetProperty("SteamId", BindingFlags.Public | BindingFlags.Static);
                object id = idProp != null ? idProp.GetValue(null, null) : null;
                string n = name as string ?? "";
                info = Main.DetailedLogEnabled
                    ? "ok(" + (n.Length > 0 ? n : "?") + (id != null ? "" : ", no SteamId") + ")"
                    : "ok";
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>在已加载的程序集里按类型全名找（不写死程序集名，与 Main.FindSteamType 同一套做法）。</summary>
        private static Type FindType(string fullName)
        {
            try
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    try
                    {
                        Type t = asms[i].GetType(fullName, false);
                        if (t != null) return t;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static string Safe(Func<string> f)
        {
            try
            {
                return f() ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }
    }
}
