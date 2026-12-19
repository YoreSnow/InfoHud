using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;

internal static class ProbePreset
{
    private static int _fail;
    private static Assembly _ih;
    private static object _conf;
    private static Type _settings;
    private static Type _player;
    private static Type _gbox;
    private static Type _color;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  [ok]   " : "  [FAIL] ") + what);
        if (!ok) _fail++;
    }

    private static object F(Type t, object o, string field) { return t.GetField(field).GetValue(o); }
    private static void Set(Type t, object o, string field, object v) { t.GetField(field).SetValue(o, v); }

    private static object MakeColor(float r, float g, float b, float a)
    {
        return Activator.CreateInstance(_color, new object[] { r, g, b, a });
    }

    private static float ColorPart(object color, string part)
    {
        return (float)_color.GetField(part).GetValue(color);
    }

    private static void Main(string[] args)
    {
        string dll = args.Length > 0 ? args[0] : Path.Combine("build", "InfoHud.dll");
        string managed = args.Length > 1 ? args[1] : Path.Combine("refs", "Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            try
            {
                string simple = new AssemblyName(e.Name).Name;
                foreach (var dir in new[] { managed, Path.Combine(managed, "UnityModManager") })
                {
                    string f = Path.Combine(dir, simple + ".dll");
                    if (File.Exists(f)) return Assembly.Load(File.ReadAllBytes(f));
                }
            }
            catch (Exception ex) { Console.WriteLine("  (resolve " + e.Name + " 失败：" + ex.Message + ")"); }
            return null;
        };

        _ih = Assembly.Load(File.ReadAllBytes(dll));
        Type main = _ih.GetType("InfoHud.Main", true);
        _settings = _ih.GetType("InfoHud.Settings", true);
        _player = _ih.GetType("InfoHud.PlayerSettings", true);
        _gbox = _ih.GetType("InfoHud.GlobalBoxSettings", true);
        _color = _ih.GetType("InfoHud.Main", true).Assembly.GetType("UnityEngine.Color", false);
        if (_color == null)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                _color = a.GetType("UnityEngine.Color", false);
                if (_color != null) break;
            }
        }
        if (_color == null) { Console.WriteLine("FAIL: 找不到 UnityEngine.Color"); Environment.Exit(1); return; }

        _conf = Activator.CreateInstance(_settings);
        main.GetField("Conf", BindingFlags.Public | BindingFlags.Static).SetValue(null, _conf);
        Console.WriteLine("InfoHud.Settings 已就位：" + _conf.GetType().FullName);

        Check(!(bool)F(_settings, _conf, "EndResultsEnabled"), "默认关闭：结算附加行");
        foreach (string fieldName in new[] { "ShowBox1", "ShowBox2", "ShowBox3", "ShowBox4", "ShowInfo", "JudgeBarEnabled" })
            Check(!(bool)F(_settings, _conf, fieldName), "默认关闭：" + fieldName);
        foreach (string featureName in new[] { "Time", "Replay", "Tuf", "Hr", "Player", "Judge", "Lyrics", "Live" })
        {
            object feature = F(_settings, _conf, featureName);
            Check(!(bool)F(feature.GetType(), feature, "Enabled"), "默认关闭：" + featureName + ".Enabled");
        }
        object defaultHr = F(_settings, _conf, "Hr");
        foreach (string flag in new[] { "BridgeAutoStart", "AutoConnect", "RecordEnabled", "RecordBpm", "RecordWall", "AutoSaveOnClear", "AutoSaveOnDeath" })
            Check(!(bool)F(defaultHr.GetType(), defaultHr, flag), "默认关闭：Hr." + flag);
        object defaultLyrics = F(_settings, _conf, "Lyrics");
        Check(!(bool)F(defaultLyrics.GetType(), defaultLyrics, "FetchOnline"), "默认关闭：Lyrics.FetchOnline");
        object defaultLive = F(_settings, _conf, "Live");
        Check(!(bool)F(defaultLive.GetType(), defaultLive, "RecordDanmaku"), "默认关闭：Live.RecordDanmaku");
        Check((bool)F(defaultLive.GetType(), defaultLive, "Incognito"), "默认开启：Live.Incognito");

        MethodInfo headerSafe = main.GetMethod("HeaderSafeVersion", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        if (headerSafe == null)
        {
            Check(false, "找不到 Main.HeaderSafeVersion");
        }
        else
        {
            Check((string)headerSafe.Invoke(null, new object[] { "φ1.0.0" }) == "phi1.0.0", "User-Agent 版本里的 φ 转成 ASCII phi");
            Check((string)headerSafe.Invoke(null, new object[] { "1.0.0" }) == "1.0.0", "User-Agent 的 ASCII 版本号保持原样");
        }

        Type liveType = _ih.GetType("InfoHud.Live", true);
        MethodInfo hostGate = liveType.GetMethod("IsTrustedImageHost", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo urlGate = liveType.GetMethod("IsTrustedImageUrl", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo ipGate = liveType.GetMethod("IsPublicAddress", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (hostGate == null || urlGate == null || ipGate == null)
        {
            Check(false, "找不到头像 URL 闸门方法");
        }
        else
        {
            Check((bool)hostGate.Invoke(null, new object[] { "i0.hdslb.com" }), "允许 hdslb 子域名");
            Check((bool)hostGate.Invoke(null, new object[] { "i1.biliimg.com" }), "允许 biliimg 子域名");
            Check(!(bool)hostGate.Invoke(null, new object[] { "evil-hdslb.com" }), "拒绝后缀伪装域名");
            Check(!(bool)hostGate.Invoke(null, new object[] { "hdslb.com.evil.com" }), "拒绝把白名单域名放在前缀");
            Check(!(bool)urlGate.Invoke(null, new object[] { "http://i0.hdslb.com/a.png" }), "拒绝 http 图片 URL");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://127.0.0.1/a.png" }), "拒绝 IPv4 字面量");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://[::1]/a.png" }), "拒绝 IPv6 字面量");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://localhost/a.png" }), "拒绝 localhost");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://i0.hdslb.com@evil.com/a.png" }), "拒绝 userinfo 欺骗");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://i0.hdslb.com:444/a.png" }), "拒绝非 443 端口");
            Check(!(bool)urlGate.Invoke(null, new object[] { "https://i0.hdslb.com.evil.com/a.png" }), "拒绝白名单域名后缀伪装");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("127.0.0.1") }), "拒绝回环 IPv4");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("169.254.169.254") }), "拒绝链路本地 IPv4");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("192.168.1.1") }), "拒绝局域网 IPv4");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("::1") }), "拒绝回环 IPv6");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("fe80::1") }), "拒绝链路本地 IPv6");
            Check(!(bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("fc00::1") }), "拒绝 ULA IPv6");
            Check((bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("8.8.8.8") }), "允许公网 IPv4");
            Check((bool)ipGate.Invoke(null, new object[] { IPAddress.Parse("2001:4860:4860::8888") }), "允许公网 IPv6");
        }

        Type bridgeHostType = _ih.GetType("InfoHud.HrBridgeHost", true);
        MethodInfo filterMac = bridgeHostType.GetMethod("FilterMacInput", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo parseMac = bridgeHostType.GetMethod("TryParseMacAddress", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo formatMac = bridgeHostType.GetMethod("FormatMac", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (filterMac == null || parseMac == null || formatMac == null)
        {
            Check(false, "找不到 MAC 校验方法");
        }
        else
        {
            Check((string)filterMac.Invoke(null, new object[] { "aabbccddeeff" }) == "AA:BB:CC:DD:EE:FF", "MAC 输入自动归一为 AA:BB:CC:DD:EE:FF");
            object[] goodMac = { "AA:BB:CC:DD:EE:FF", null };
            Check((bool)parseMac.Invoke(null, goodMac), "接受规范 MAC");
            if (goodMac[1] != null) Check((string)formatMac.Invoke(null, new object[] { Convert.ToUInt64(goodMac[1]) }) == "AA:BB:CC:DD:EE:FF", "MAC 数值往返一致");
            Check(!(bool)parseMac.Invoke(null, new object[] { "AA:BB:CC:DD:EE:FF --out C:\\evil.json", null }), "拒绝带命令注入的 MAC");
            Check(!(bool)parseMac.Invoke(null, new object[] { "AA-BB-CC-DD-EE-FF", null }), "拒绝非冒号格式 MAC");
            Check(!(bool)parseMac.Invoke(null, new object[] { "AA:BB:CC:DD:EE:GG", null }), "拒绝非十六进制 MAC");
        }

        MethodInfo build = main.GetMethod("BuildPresetCode", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo apply = main.GetMethod("TryApplyPresetCode", BindingFlags.NonPublic | BindingFlags.Static);
        if (build == null || apply == null) { Console.WriteLine("FAIL: 找不到 BuildPresetCode / TryApplyPresetCode"); Environment.Exit(1); return; }

        // ---- 先摆一组"不是默认值"的字段，方便验证应用后是否真的回来了 ----
        object p = F(_settings, _conf, "Player");
        object g = F(_settings, _conf, "GlobalBox");
        Set(_player, p, "Enabled", true);
        Set(_player, p, "X", 123.5f);
        Set(_player, p, "Y", 456.25f);
        Set(_player, p, "AvatarSize", 96f);
        Set(_player, p, "Gap", 18f);
        Set(_player, p, "FontSize", 26);
        Set(_player, p, "AvatarRound", false);
        Set(_player, p, "NameFollowValue", false);
        Set(_player, p, "NameColor", MakeColor(0.1f, 0.2f, 0.3f, 0.4f));
        Set(_player, p, "ShowShadow", false);
        Set(_player, p, "OnlyInGame", true);
        Set(_player, p, "UseSteamName", false);
        Set(_player, p, "UseSteamAvatar", false);
        Set(_player, p, "PlayerName", "XiaoSnowYW");
        Set(_player, p, "AvatarFile", "me.png");
        Set(_player, p, "W", 321f);
        Set(_player, p, "H", 78f);
        Set(_gbox, g, "Border", true);
        Set(_gbox, g, "Round", false);
        Set(_gbox, g, "Fill", false);
        Set(_gbox, g, "BgColor", MakeColor(0.9f, 0.8f, 0.7f, 1f));
        Set(_settings, _conf, "PresetName", "我的预设");
        object tufConf0 = F(_settings, _conf, "Tuf");
        Type tufType = tufConf0.GetType();
        Set(tufType, tufConf0, "Enabled", true);
        Set(tufType, tufConf0, "CacheDays", 11);
        Set(tufType, tufConf0, "HotkeyKeyName", "F9");
        object hrConf0 = F(_settings, _conf, "Hr");
        Set(hrConf0.GetType(), hrConf0, "FontSize", 33f);
        object judge0 = F(_settings, _conf, "Judge");
        Set(judge0.GetType(), judge0, "Enabled", true);
        Set(judge0.GetType(), judge0, "Vertical", true);
        Set(judge0.GetType(), judge0, "DotSize", 22f);
        Set(judge0.GetType(), judge0, "BgColor", MakeColor(0.2f, 0.5f, 0.3f, 1f));
        object time0 = F(_settings, _conf, "Time");
        Set(time0.GetType(), time0, "Enabled", true);
        Set(time0.GetType(), time0, "X", 88f);
        Set(time0.GetType(), time0, "ShowZone", true);
        Set(_settings, _conf, "SamplingMode", Enum.Parse(_settings.GetField("SamplingMode").FieldType, "PowerSaving"));
        Set(_settings, _conf, "SlideIn", false);
        Set(_settings, _conf, "SlideInMs", 900);
        Set(_settings, _conf, "EndResultsEnabled", false);
        Set(_settings, _conf, "EndResultsY", -40f);
        Set(_settings, _conf, "EndResultsLabelColor", MakeColor(0.1f, 0.2f, 0.3f, 1f));
        Set(_settings, _conf, "EndResultsValueColor", MakeColor(0.9f, 0.8f, 0.1f, 0.5f));
        Set(_settings, _conf, "SlideOut", false);
        Set(_settings, _conf, "SlideOutMs", 620);
        Set(_settings, _conf, "JudgeBarRestoreWhenHidden", false);

        string code = (string)build.Invoke(null, null);
        Console.WriteLine("码长度 " + code.Length + "，前缀 " + code.Substring(0, 3));
        Check(code.StartsWith("IH1"), "码以 IH1 开头");

        string raw = Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(3)));
        string[] parts = raw.Split('|');
        Console.WriteLine("段数 " + parts.Length + "（版本 " + parts[0] + "）");
        Check(parts.Length == 135, "v20 段数 = 1 + 125 数值 + 9 字符串（实际 " + parts.Length + "）");
        Check(parts[0] == "20", "版本号 20（实际 " + parts[0] + "）");
        int b0 = 1 + 125;

        // ---- B) 全部改成默认值，再应用，值必须回来 ----
        _conf = Activator.CreateInstance(_settings);
        main.GetField("Conf", BindingFlags.Public | BindingFlags.Static).SetValue(null, _conf);
        p = F(_settings, _conf, "Player");
        g = F(_settings, _conf, "GlobalBox");

        string tufPayload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[b0 + 5]));
        Console.WriteLine("TUF 段 " + tufPayload.Split('\t').Length + " 项：" + tufPayload.Replace("\t", " | "));
        try
        {
            Type tuf = _ih.GetType("InfoHud.Tuf", true);
            MethodInfo ti = tuf.GetMethod("ImportPreset", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            ti.Invoke(null, new object[] { parts[b0 + 5] });
            object tufConf = F(_settings, _conf, "Tuf");
            Console.WriteLine("Tuf.ImportPreset 直接调用 OK，Enabled = " + F(tufConf.GetType(), tufConf, "Enabled"));
        }
        catch (Exception ex)
        {
            Console.WriteLine("Tuf.ImportPreset 直接调用炸了：" + (ex.InnerException ?? ex));
        }

        object[] args2 = { code, null };
        bool ok = (bool)apply.Invoke(null, args2);
        Check(ok, "v20 码应用成功" + (ok ? "" : "（" + args2[1] + "）"));
        Check(!(bool)F(_settings, _conf, "SlideOut"), "v20：SlideOut = false");
        Check((int)F(_settings, _conf, "SlideOutMs") == 620, "v20：SlideOutMs = 620");
        Check(!(bool)F(_settings, _conf, "JudgeBarRestoreWhenHidden"), "v20：JudgeBarRestoreWhenHidden = false");
        Check((bool)F(_player, p, "Enabled"), "Player.Enabled = true");
        Check(Math.Abs((float)F(_player, p, "X") - 123.5f) < 0.001f, "Player.X = 123.5");
        Check(Math.Abs((float)F(_player, p, "Y") - 456.25f) < 0.001f, "Player.Y = 456.25");
        Check(Math.Abs((float)F(_player, p, "AvatarSize") - 96f) < 0.001f, "Player.AvatarSize = 96");
        Check(Math.Abs((float)F(_player, p, "Gap") - 18f) < 0.001f, "Player.Gap = 18");
        Check((int)F(_player, p, "FontSize") == 26, "Player.FontSize = 26");
        Check(!(bool)F(_player, p, "AvatarRound"), "Player.AvatarRound = false");
        Check(!(bool)F(_player, p, "NameFollowValue"), "Player.NameFollowValue = false");
        object nc = F(_player, p, "NameColor");
        Check(Math.Abs(ColorPart(nc, "r") - 0.1f) < 0.002f && Math.Abs(ColorPart(nc, "a") - 0.4f) < 0.002f,
            "Player.NameColor 回来了（r=" + ColorPart(nc, "r") + " a=" + ColorPart(nc, "a") + "）");
        Check(!(bool)F(_player, p, "ShowShadow"), "Player.ShowShadow = false");
        Check((bool)F(_player, p, "OnlyInGame"), "Player.OnlyInGame = true");
        Check(!(bool)F(_player, p, "UseSteamName"), "Player.UseSteamName = false");
        Check(!(bool)F(_player, p, "UseSteamAvatar"), "Player.UseSteamAvatar = false");
        Check((string)F(_player, p, "PlayerName") == "", "v20：PlayerName 不随码回来（隐私）");
        Check((string)F(_player, p, "AvatarFile") == "", "v20：AvatarFile 不随码回来（隐私）");
        Check(Math.Abs((float)F(_player, p, "W") - 321f) < 0.001f, "Player.W = 321");
        Check(Math.Abs((float)F(_player, p, "H") - 78f) < 0.001f, "Player.H = 78");
        Check(!(bool)F(_gbox, g, "Round"), "GlobalBox.Round = false");
        Check(!(bool)F(_gbox, g, "Fill"), "GlobalBox.Fill = false");
        object bg = F(_gbox, g, "BgColor");
        Check(Math.Abs(ColorPart(bg, "r") - 0.9f) < 0.002f, "GlobalBox.BgColor 回来了");
        object style = F(_gbox, g, "Style");
        Check(style.ToString() == "Flat", "GlobalBox.Style 由开关反推成 Flat（实际 " + style + "）");
        object judge = F(_settings, _conf, "Judge");
        object time = F(_settings, _conf, "Time");
        Check((bool)F(judge.GetType(), judge, "Enabled"), "Judge.Enabled 回来了");
        Check((bool)F(judge.GetType(), judge, "Vertical"), "Judge.Vertical 回来了");
        Check(Math.Abs((float)F(judge.GetType(), judge, "DotSize") - 22f) < 0.001f, "Judge.DotSize = 22");
        var jbg = F(judge.GetType(), judge, "BgColor");
        Check(Math.Abs(ColorPart(jbg, "g") - 0.5f) < 0.002f, "Judge.BgColor 回来了");
        Check((bool)F(time.GetType(), time, "Enabled"), "Time.Enabled 回来了");
        Check(Math.Abs((float)F(time.GetType(), time, "X") - 88f) < 0.001f, "Time.X = 88");
        Check((bool)F(time.GetType(), time, "ShowZone"), "Time.ShowZone 回来了");
        Check(F(_settings, _conf, "SamplingMode").ToString() == "PowerSaving", "SamplingMode = PowerSaving");

        Check(!(bool)F(_settings, _conf, "SlideIn"), "SlideIn = false");
        Check((int)F(_settings, _conf, "SlideInMs") == 900, "SlideInMs = 900");
        Check(!(bool)F(_settings, _conf, "EndResultsEnabled"), "EndResultsEnabled 回来了（false）");
        Check(Math.Abs((float)F(_settings, _conf, "EndResultsY") + 40f) < 0.001f, "EndResultsY 回来了（-40）");
        var lc = F(_settings, _conf, "EndResultsLabelColor");
        var vc = F(_settings, _conf, "EndResultsValueColor");
        Check(Math.Abs(ColorPart(lc, "r") - 0.1f) < 0.002f && Math.Abs(ColorPart(lc, "b") - 0.3f) < 0.002f, "EndResultsLabelColor 回来了");
        Check(Math.Abs(ColorPart(vc, "g") - 0.8f) < 0.002f && Math.Abs(ColorPart(vc, "a") - 0.5f) < 0.002f, "EndResultsValueColor 回来了");

        object tufConf1 = F(_settings, _conf, "Tuf");
        Check((bool)F(tufConf1.GetType(), tufConf1, "Enabled"), "TUF 段真的带回来了（Enabled = true）");
        Check((int)F(tufConf1.GetType(), tufConf1, "CacheDays") == 11, "TUF 缓存天数 = 11");
        Check((string)F(tufConf1.GetType(), tufConf1, "HotkeyKeyName") == "F9", "TUF 快捷键 = F9");
        object hrConf1 = F(_settings, _conf, "Hr");
        Check(Math.Abs((float)F(hrConf1.GetType(), hrConf1, "FontSize") - 33f) < 0.001f, "心率字号 = 33");

        // 心率段第 20 位过去是桥路径；导出必须是空占位，恶意值导入不能覆盖本机桥名。
        string[] hrParts = Encoding.UTF8.GetString(Convert.FromBase64String(parts[b0 + 6])).Split('\t');
        Check(hrParts.Length > 20 && hrParts[20] == "", "心率段 BridgeName 槽位导出为空占位");
        string[] evilHrParts = (string[])hrParts.Clone();
        evilHrParts[20] = @"C:\Windows\System32\calc.exe";
        Type hrType = _ih.GetType("InfoHud.Hr", true);
        MethodInfo hrImport = hrType.GetMethod("ImportPreset", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        Set(hrConf1.GetType(), hrConf1, "BridgeName", "HrBridge.exe");
        hrImport.Invoke(null, new object[] { Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\t", evilHrParts))) });
        Check((string)F(hrConf1.GetType(), hrConf1, "BridgeName") == "HrBridge.exe", "恶意心率预设不能改写 BridgeName");

        // ---- C) 旧版本码必须被拒绝，且不改动当前设置 ----
        int b = 1 + 125;
        var v11 = new System.Collections.Generic.List<string>();
        v11.Add("11");
        for (int i = 1; i <= 55; i++) v11.Add(parts[i]);
        v11.Add(parts[b]);
        v11.Add(parts[b + 1]);
        v11.Add(parts[b + 2]);
        v11.Add(parts[b + 5]);
        v11.Add(parts[b + 6]);
        string v11code = "IH1" + Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("|", v11.ToArray())));
        Console.WriteLine("v11 码段数 " + v11.Count);

        Set(_player, p, "Enabled", false);
        Set(_player, p, "PlayerName", "keep-me");
        Set(_gbox, g, "Fill", true);
        object[] args3 = { v11code, null };
        bool ok3 = (bool)apply.Invoke(null, args3);
        Check(!ok3, "v11 旧码被拒绝");
        Check((string)F(_player, p, "PlayerName") == "keep-me", "v11 旧码不改动设置（PlayerName 保持 keep-me）");
        Check(!(bool)F(_player, p, "Enabled"), "v11 旧码不改动 Player.Enabled");
        Check((bool)F(_gbox, g, "Fill"), "v11 旧码不改动 GlobalBox.Fill");

        string[] v19Parts = (string[])parts.Clone();
        v19Parts[0] = "19";
        string v19code = "IH1" + Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("|", v19Parts)));
        object[] args3b = { v19code, null };
        bool ok3b = (bool)apply.Invoke(null, args3b);
        Check(!ok3b, "v19 旧码被拒绝（段数相同也不能放行）");
        Check((string)F(_player, p, "PlayerName") == "keep-me", "v19 旧码不改动设置（PlayerName 保持 keep-me）");

        // ---- D) 垃圾码必须被拒 ----
        object[] args4 = { "IH1" + Convert.ToBase64String(Encoding.UTF8.GetBytes("12|1|2|3")), null };
        Check(!(bool)apply.Invoke(null, args4), "段数不对的码被拒绝");
        object[] args5 = { "garbage", null };
        Check(!(bool)apply.Invoke(null, args5), "非 IH1 开头的码被拒绝");

        Console.WriteLine(_fail == 0 ? "PROBE PRESET RESULT: PASS" : "PROBE PRESET RESULT: FAIL(" + _fail + ")");
        Environment.Exit(_fail == 0 ? 0 : 1);
    }
}
