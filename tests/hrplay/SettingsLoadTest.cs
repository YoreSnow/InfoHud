using System;
using System.IO;
using System.Text;
using System.Xml.Serialization;

public class HrSettings
{
    public bool Enabled;
    public float X = 24f;
    public float Y = 760f;
    public float FontSize = 20f;
    public bool ShowHearts = true;
    public bool RecordEnabled;
    public bool RecordBpm;
    public bool RecordWall;
    public bool AutoSaveOnClear;
    public bool AutoSaveOnDeath;
    public float AutoSaveDeathPercent = 0f;
    public bool OnlyInGame;
    public string ReplayFile = "";
    public bool ReplayEnabled;
    public bool AutoConnect;
    public string DeviceMac = "";
    public string DeviceName = "";
}

public class TimeSettings
{
    public bool Enabled;
    public float X = 24f;
    public float Y = 820f;
    public int FontSize = 18;
    public float W;
    public float H;
    public bool ShowZone = true;
    public bool OnlyInGame;
}

public class ReplaySettings
{
    public bool Enabled;
}

public class LiveSettings
{
    public bool Enabled;
    public float X = 24f;
    public float Y = 700f;
    public float W = 420f;
    public float H = 300f;
    public int FontSize = 15;
}

public class Settings
{
    public int Version = 1;
    public string Language = "Chinese";
    public HrSettings Hr = new HrSettings();
    public TimeSettings Time = new TimeSettings();
    public ReplaySettings Replay = new ReplaySettings();
    public LiveSettings Live = new LiveSettings();
}

class SettingsLoadTest
{
    static int fail = 0;
    static void Check(string label, bool ok, string detail)
    {
        if (!ok) fail++;
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + label + " -> " + detail);
    }

    static Settings Load(string xml)
    {
        XmlSerializer ser = new XmlSerializer(typeof(Settings));
        using (StringReader sr = new StringReader(xml)) return (Settings)ser.Deserialize(sr);
    }

    static void Main()
    {
        // --- case 1: the OLD deployed Settings.xml, which had no <Hr> node at all ---
        Settings a = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version><Language>Chinese</Language></Settings>");
        Check("absent <Hr> -> object still created", a.Hr != null, a.Hr == null ? "null" : "ok");
        Check("  RecordEnabled defaults FALSE (opt in)", !a.Hr.RecordEnabled, a.Hr.RecordEnabled.ToString());
        Check("  AutoSaveDeathPercent defaults 0 (save wherever you die)", a.Hr.AutoSaveDeathPercent == 0f, a.Hr.AutoSaveDeathPercent.ToString());
        Check("  AutoSaveOnDeath defaults false", !a.Hr.AutoSaveOnDeath, a.Hr.AutoSaveOnDeath.ToString());
        Check("  OnlyInGame defaults false", !a.Hr.OnlyInGame, a.Hr.OnlyInGame.ToString());
        Check("  ReplayFile defaults empty", a.Hr.ReplayFile == "", "'" + a.Hr.ReplayFile + "'");
        Check("  Enabled defaults false (must be switched on)", !a.Hr.Enabled, a.Hr.Enabled.ToString());

        // --- case 2: the currently deployed <Hr> block, which only has Enabled/X/Y/FontSize/ShowHearts ---
        Settings b = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version><Hr><Enabled>true</Enabled><X>24</X><Y>760</Y><FontSize>20</FontSize><ShowHearts>true</ShowHearts></Hr></Settings>");
        Check("partial <Hr>: Enabled honoured", b.Hr.Enabled, b.Hr.Enabled.ToString());
        Check("partial <Hr>: RecordEnabled still FALSE", !b.Hr.RecordEnabled, b.Hr.RecordEnabled.ToString());
        Check("partial <Hr>: AutoSaveDeathPercent still 0", b.Hr.AutoSaveDeathPercent == 0f, b.Hr.AutoSaveDeathPercent.ToString());
        Check("partial <Hr>: ShowHearts honoured", b.Hr.ShowHearts, b.Hr.ShowHearts.ToString());

        // --- case 3: full round-trip after the user changes settings ---
        Settings c = new Settings();
        c.Hr.Enabled = true;
        c.Hr.RecordEnabled = true;
        c.Hr.OnlyInGame = true;
        c.Hr.AutoSaveDeathPercent = 55f;
        c.Hr.ReplayFile = @"D:\somewhere\my run.hrplay";
        string xml;
        XmlSerializer ser = new XmlSerializer(typeof(Settings));
        using (StringWriter sw = new StringWriter()) { ser.Serialize(sw, c); xml = sw.ToString(); }
        Check("save writes an <Hr> node", xml.Contains("<Hr>") && xml.Contains("<RecordEnabled>true</RecordEnabled>"), xml.Contains("<RecordEnabled>true</RecordEnabled>") ? "<Hr> block present" : xml);
        Settings d = Load(xml);
        Check("reload keeps OnlyInGame", d.Hr.OnlyInGame, d.Hr.OnlyInGame.ToString());
        Check("reload keeps AutoSaveDeathPercent", d.Hr.AutoSaveDeathPercent == 55f, d.Hr.AutoSaveDeathPercent.ToString());
        Check("reload keeps ReplayFile path with spaces", d.Hr.ReplayFile == @"D:\somewhere\my run.hrplay", "'" + d.Hr.ReplayFile + "'");

        // --- case 4: a Settings.xml written by has no <Time> node at all ---
        Settings e = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version><Language>Chinese</Language><Hr><Enabled>true</Enabled></Hr></Settings>");
        Check("absent <Time> -> object still created", e.Time != null, e.Time == null ? "null" : "ok");
        Check("  Time.Enabled defaults FALSE (opt in)", !e.Time.Enabled, e.Time.Enabled.ToString());
        Check("  Time.ShowZone defaults true", e.Time.ShowZone, e.Time.ShowZone.ToString());
        Check("  Time.OnlyInGame defaults false (visible in menus too)", !e.Time.OnlyInGame, e.Time.OnlyInGame.ToString());
        Check("  Time position defaults to 24/820", e.Time.X == 24f && e.Time.Y == 820f, e.Time.X + "/" + e.Time.Y);

        // --- case 5: a Settings.xml written by has <Time> (in the old shape) but no <Replay> ---
        Settings f = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version><Language>Chinese</Language>"
            + "<Hr><Enabled>true</Enabled><RecordEnabled>true</RecordEnabled></Hr>"
            + "<Time><Enabled>true</Enabled><X>24</X><Y>820</Y><ShowZone>true</ShowZone></Time></Settings>");
        Check("old <Time> without FontSize/W/H: FontSize defaults 18", f.Time.FontSize == 18, f.Time.FontSize.ToString());
        Check("old <Time> without W/H: both default 0 (auto size)", f.Time.W == 0f && f.Time.H == 0f, f.Time.W + "/" + f.Time.H);
        Check("old <Hr> without RecordBpm/RecordWall: both default FALSE", !f.Hr.RecordBpm && !f.Hr.RecordWall, f.Hr.RecordBpm + "/" + f.Hr.RecordWall);
        Check("absent <Replay> -> object still created", f.Replay != null, f.Replay == null ? "null" : "ok");
        Check("  Replay.Enabled defaults FALSE (opt in)", !f.Replay.Enabled, f.Replay.Enabled.ToString());

        // --- case 6: a Settings.xml written by has the box-shaped <Replay> node (X/Y/ShowHr/...) ---
        Settings g = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version>"
            + "<Replay><Enabled>true</Enabled><X>24</X><Y>940</Y><FontSize>18</FontSize><W>0</W><H>0</H>"
            + "<ShowZone>true</ShowZone><ShowHr>true</ShowHr><ShowTime>true</ShowTime><OnlyInGame>false</OnlyInGame></Replay></Settings>");
        Check("box-shaped <Replay> still loads (unknown elements ignored)", g.Replay != null && g.Replay.Enabled, g.Replay == null ? "null" : g.Replay.Enabled.ToString());

        // --- case 7: a Settings.xml written by (or older) has no <AutoConnect> at all ---
        Check("absent <AutoConnect> defaults FALSE", !a.Hr.AutoConnect, a.Hr.AutoConnect.ToString());
        Check("  ...but DeviceMac stays empty -> nothing is auto-connected", a.Hr.DeviceMac == "", "'" + a.Hr.DeviceMac + "'");
        Settings h = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version>"
            + "<Hr><Enabled>true</Enabled><DeviceMac>12:34:56:78:9A:BC</DeviceMac><AutoConnect>false</AutoConnect></Hr></Settings>");
        Check("explicit <AutoConnect>false</AutoConnect> honoured", !h.Hr.AutoConnect, h.Hr.AutoConnect.ToString());
        Check("  picked device still remembered", h.Hr.DeviceMac == "12:34:56:78:9A:BC", "'" + h.Hr.DeviceMac + "'");

        // --- case 8: an older Settings.xml has <Live><WindowScale> (field removed) ---
        Settings i = Load("<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Version>3</Version>"
            + "<Live><WindowScale>1</WindowScale><Enabled>true</Enabled><X>30</X><FontSize>18</FontSize></Live></Settings>");
        Check("old <Live> with removed <WindowScale> still loads (unknown elements ignored)",
            i.Live != null && i.Live.Enabled && i.Live.FontSize == 18 && i.Live.X == 30f,
            i.Live == null ? "null" : ("enabled=" + i.Live.Enabled + " fs=" + i.Live.FontSize + " x=" + i.Live.X));

        Console.WriteLine();
        Console.WriteLine(fail == 0 ? "ALL CHECKS PASSED" : (fail + " CHECK(S) FAILED"));
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
