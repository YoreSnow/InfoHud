using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

class ReplayTest
{
    const string ReplayExt = ".hrplay";
    static int fail = 0;

    static void Check(string label, bool ok, string detail)
    {
        if (!ok) fail++;
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + label + " -> " + detail);
    }

    // ---- copy of Hr.SaveRecord's body ----
    static string SaveLike(string dir, string song, string result, float progress,
                           List<float> recT, List<int> recBpm, float mapTotal,
                           List<int> recWall = null, long wallStartMs = 0)
    {
        JObject root = new JObject();
        root["v"] = 1;
        root["song"] = song;
        root["artist"] = "TestArtist";
        root["author"] = "TestAuthor";
        root["bpm"] = 120.0;
        root["tiles"] = 42;
        root["mapTotal"] = mapTotal;
        root["result"] = result;
        root["progress"] = progress;
        root["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bool hasWall = recWall != null && recWall.Count == recT.Count && wallStartMs > 0;
        if (hasWall) root["wallStart"] = wallStartMs;
        JArray arr = new JArray();
        for (int i = 0; i < recT.Count; i++)
        {
            JArray pair = new JArray();
            pair.Add(Math.Round(recT[i], 2));
            pair.Add(recBpm[i]);
            if (hasWall) pair.Add(recWall[i]);
            arr.Add(pair);
        }
        root["samples"] = arr;

        string fileName = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + song + ReplayExt;
        string path = Path.Combine(dir, fileName);
        File.WriteAllText(path, root.ToString(), new UTF8Encoding(false));
        return path;
    }

    // ---- copy of Hr.LoadReplay's parse ----
    static bool LoadLike(string path, out float[] ts, out int[] bpms, out string song, out string info, out bool logged,
                         out int[] walls, out long wallStartMs, out bool hasWall)
    {
        ts = new float[0]; bpms = new int[0]; song = ""; info = ""; logged = false;
        walls = new int[0]; wallStartMs = 0; hasWall = false;
        try
        {
            if (!File.Exists(path)) { info = "File not found: " + path; return false; }
            JObject root = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
            JArray samples = root["samples"] as JArray;
            if (samples == null) { info = "No samples in this file"; return false; }
            song = root["song"] != null ? (string)root["song"] : "";
            long wallStart = 0;
            try { if (root["wallStart"] != null) wallStart = (long)root["wallStart"]; }
            catch { wallStart = 0; }
            bool wall = wallStart > 0;
            List<float> t = new List<float>();
            List<int> b = new List<int>();
            List<int> w = new List<int>();
            foreach (JToken tok in samples)
            {
                JArray pair = tok as JArray;
                if (pair == null || pair.Count < 2) continue;
                t.Add((float)pair[0]);
                b.Add((int)pair[1]);
                if (pair.Count < 3) { wall = false; w.Add(0); }
                else { w.Add((int)pair[2]); }
            }
            ts = t.ToArray(); bpms = b.ToArray();
            walls = w.ToArray();
            wallStartMs = wallStart;
            hasWall = wall && ts.Length > 0 && walls.Length == ts.Length;
            bool ok = ts.Length > 0;
            info = ok ? ("Loaded: " + Path.GetFileName(path) + " (" + ts.Length + " samples)") : "No samples in this file";
            return ok;
        }
        catch (Exception e) { info = "Load failed: " + e.Message; logged = true; return false; }
    }

    // ---- copy of Hr.TryReplayClock, with Unity's Time.unscaledTime passed in as "now" ----
    static bool WallLike(float mapTime, float[] T, int[] W, long wallStartMs, float now,
                         ref float tailStart, ref long tailBase, ref float tailLast, out long wallMs,
                         bool hasWall = true)
    {
        wallMs = 0;
        int n = T.Length;
        if (!hasWall || n == 0) return false;
        if (mapTime < tailLast - 0.5f) tailStart = -1f;
        tailLast = mapTime;
        if (mapTime <= T[n - 1])
        {
            tailStart = -1f;
            if (mapTime <= T[0]) { wallMs = wallStartMs; return true; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (T[mid] <= mapTime) lo = mid; else hi = mid; }
            float span = T[hi] - T[lo];
            float k = span <= 0.0001f ? 0f : (mapTime - T[lo]) / span;
            wallMs = wallStartMs + W[lo] + (long)Math.Round((W[hi] - W[lo]) * (double)k);
            return true;
        }
        if (tailStart < 0f) { tailStart = now; tailBase = wallStartMs + W[n - 1]; }
        float passed = now - tailStart;
        if (passed < 0f) passed = 0f;
        if (passed > 180f) passed = 180f;
        wallMs = tailBase + (long)Math.Round(passed * 1000f);
        return true;
    }

    // ---- copy of Hr.ReplayBpmAt ----
    static int ReplayBpmAt(float mapTime, float[] T, int[] B)
    {
        if (T.Length == 0) return 0;
        if (mapTime <= T[0]) return B[0];
        if (mapTime >= T[T.Length - 1]) return B[B.Length - 1];
        int lo = 0, hi = T.Length - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (T[mid] <= mapTime) lo = mid; else hi = mid; }
        float span = T[hi] - T[lo];
        if (span <= 0.0001f) return B[lo];
        float k = (mapTime - T[lo]) / span;
        return (int)Math.Round(B[lo] + (B[hi] - B[lo]) * k);
    }

    // ---- convenience wrapper around WallLike (long.MinValue = "no wall clock data") ----
    static long ClockAt(float mapTime, float[] T, int[] W, long start, float now,
                        ref float tailStart, ref long tailBase, ref float tailLast, bool hasWall = true)
    {
        long ms;
        return WallLike(mapTime, T, W, start, now, ref tailStart, ref tailBase, ref tailLast, out ms, hasWall) ? ms : long.MinValue;
    }

    // Each run writes into a fresh out-<timestamp>\ directory. Reusing one fixed out\
    // and deleting it at startup is not reliable: a freshly compiled exe can be denied
    // when it deletes a non-empty directory (UnauthorizedAccessException on one of the
    // files, while the same files are deletable from PowerShell right after the process
    // exits). Stale directories are cleaned up best effort and never affect the result.
    static string PrepareOutDir(string root)
    {
        string dir = Path.Combine(root, "out-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        foreach (string stale in Directory.GetDirectories(root, "out-*"))
        {
            if (string.Equals(stale, dir, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            try
            {
                Directory.Delete(stale, true);
            }
            catch
            {
            }
        }
        return dir;
    }

    static void Main()
    {
        string dir = PrepareOutDir(AppDomain.CurrentDomain.BaseDirectory);

        // ---------- 1. write a record the way the mod does ----------
        List<float> t = new List<float>();
        List<int> b = new List<int>();
        float[] seedT = { 0f, 0.5f, 1.0f, 1.5f, 2.0f };
        int[] seedB = { 60, 80, 100, 120, 140 };
        for (int i = 0; i < seedT.Length; i++) { t.Add(seedT[i]); b.Add(seedB[i]); }
        string path = SaveLike(dir, "Test Song", "death", 0.75f, t, b, 2.0f);
        Check("record file created", File.Exists(path), Path.GetFileName(path));
        Check("extension is .hrplay", Path.GetExtension(path) == ReplayExt, Path.GetExtension(path));

        byte[] head = new byte[3];
        using (FileStream fs = File.OpenRead(path)) fs.Read(head, 0, 3);
        Check("no UTF-8 BOM", !(head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF), "first bytes " + head[0] + "," + head[1] + "," + head[2]);

        string raw = File.ReadAllText(path);
        Check("plain text, unencrypted JSON", raw.StartsWith("{") && raw.Contains("\"samples\"") && raw.Contains("\"bpm\"") && !raw.Contains("\u0000"), "first line starts with '{'");
        Check("readable (indented) JSON", raw.Contains("\r\n") || raw.Contains("\n"), "pretty-printed");

        // ---------- 2. load it back ----------
        float[] T; int[] B; string song; string info; bool logged;
        int[] TW; long TWStart; bool THas;
        bool ok = LoadLike(path, out T, out B, out song, out info, out logged, out TW, out TWStart, out THas);
        Check("load succeeds", ok, info);
        Check("sample count preserved", T.Length == 5, T.Length.ToString());
        Check("song name preserved", song == "Test Song", "'" + song + "'");
        Check("no exception logged", !logged, "logged=" + logged);
        Check("a file written before the wall-clock field has none", !THas && TWStart == 0, "hasWall=" + THas);

        // ---------- 3. interpolation ----------
        Check("t=0   -> 60", ReplayBpmAt(0f, T, B) == 60, ReplayBpmAt(0f, T, B).ToString());
        Check("t=-1  -> clamp 60", ReplayBpmAt(-1f, T, B) == 60, ReplayBpmAt(-1f, T, B).ToString());
        Check("t=0.25-> 70", ReplayBpmAt(0.25f, T, B) == 70, ReplayBpmAt(0.25f, T, B).ToString());
        Check("t=0.75-> 90", ReplayBpmAt(0.75f, T, B) == 90, ReplayBpmAt(0.75f, T, B).ToString());
        Check("t=1.25-> 110", ReplayBpmAt(1.25f, T, B) == 110, ReplayBpmAt(1.25f, T, B).ToString());
        Check("t=1.99-> 140", ReplayBpmAt(1.99f, T, B) == 140, ReplayBpmAt(1.99f, T, B).ToString());
        Check("t=9   -> clamp 140", ReplayBpmAt(9f, T, B) == 140, ReplayBpmAt(9f, T, B).ToString());

        // ---------- 4. a long realistic record (5 min @ 4 Hz = 1200 samples) ----------
        List<float> lt = new List<float>(); List<int> lb = new List<int>();
        for (int i = 0; i < 1200; i++) { lt.Add(i * 0.25f); lb.Add(70 + (i % 41)); }
        string lpathLegacy = SaveLike(dir, "Long Song Legacy", "clear", 1f, lt, lb, 300f);
        long legacySize = new FileInfo(lpathLegacy).Length;
        List<int> lw = new List<int>();
        for (int i = 0; i < 1200; i++) { lw.Add(i * 250); }
        long lwStart = 1700000000000;
        string lpath = SaveLike(dir, "Long Song", "clear", 1f, lt, lb, 300f, lw, lwStart);
        long size = new FileInfo(lpath).Length;
        Check("1200-sample (5 min) file stays small", size > 8000 && size < 80000, size + " bytes (" + (size / 1024) + " KB for 5 min of play)");
        Check("the wall clock column costs < 20 KB per 5 min run", size - legacySize > 0 && size - legacySize < 20000, (size - legacySize) + " bytes extra vs a 2-column file");
        float[] LT; int[] LB; string ls; string li; bool ll; int[] LW; long LWS; bool LHas;
        bool lok = LoadLike(lpath, out LT, out LB, out ls, out li, out ll, out LW, out LWS, out LHas);
        Check("1200 samples round-trip", lok && LT.Length == 1200, LT.Length + " samples");
        Check("last sample intact", LB[1199] == 70 + (1199 % 41), LB[1199] + " (expected " + (70 + (1199 % 41)) + ")");
        Check("the wall clock round-trips", LHas && LWS == lwStart && LW.Length == 1200 && LW[1199] == 1199 * 250,
              "hasWall=" + LHas + " start=" + LWS + " last=+" + (LHas ? LW[1199] : -1) + "ms");

        // ---------- 5. the time box's replayed clock: interpolation + the 3-minute tail ----------
        List<float> wt = new List<float> { 0f, 0.5f, 1.0f, 1.5f, 2.0f };
        List<int> wb = new List<int> { 60, 80, 100, 120, 140 };
        List<int> ww = new List<int> { 0, 250, 500, 750, 1000 };
        long wStart = 1700000000000;
        string wpath = SaveLike(dir, "Clock Song", "clear", 1f, wt, wb, 2.0f, ww, wStart);
        float[] CT; int[] CB; string cs, ci; bool cl; int[] CW; long CWS; bool CHas;
        bool cok = LoadLike(wpath, out CT, out CB, out cs, out ci, out cl, out CW, out CWS, out CHas);
        Check("clock record loads with its wall data", cok && CHas && CWS == wStart, ci + " hasWall=" + CHas);
        float tailStart = -1f; long tailBase = 0; float tailLast = -1000f;
        long c = ClockAt(0f, CT, CW, CWS, 10f, ref tailStart, ref tailBase, ref tailLast);
        Check("map time 0 -> the local time you started the run", c == wStart, (c - wStart) + " ms after start");
        c = ClockAt(0.25f, CT, CW, CWS, 11f, ref tailStart, ref tailBase, ref tailLast);
        Check("inside the record -> interpolated between samples", c == wStart + 125, (c - wStart) + " ms after start");
        c = ClockAt(2f, CT, CW, CWS, 12f, ref tailStart, ref tailBase, ref tailLast);
        Check("at the last sample -> exactly its own wall time", c == wStart + 1000, (c - wStart) + " ms after start");
        c = ClockAt(2.4f, CT, CW, CWS, 100f, ref tailStart, ref tailBase, ref tailLast);
        Check("just past the end -> tail starts at the last sample's time", c == wStart + 1000, (c - wStart) + " ms after start");
        c = ClockAt(2.6f, CT, CW, CWS, 160f, ref tailStart, ref tailBase, ref tailLast);
        Check("the tail keeps running in real time", c == wStart + 1000 + 60000, (c - wStart) + " ms after start");
        c = ClockAt(2.8f, CT, CW, CWS, 9999f, ref tailStart, ref tailBase, ref tailLast);
        Check("the tail stops after 3 minutes", c == wStart + 1000 + 180000, (c - wStart) + " ms after start");
        c = ClockAt(2.9f, CT, CW, CWS, 20000f, ref tailStart, ref tailBase, ref tailLast);
        Check("and stays frozen after that", c == wStart + 1000 + 180000, (c - wStart) + " ms after start");
        c = ClockAt(0.5f, CT, CW, CWS, 20001f, ref tailStart, ref tailBase, ref tailLast);
        Check("restarting the run rewinds the clock", c == wStart + 250, (c - wStart) + " ms after start");
        c = ClockAt(3f, CT, CW, CWS, 20002f, ref tailStart, ref tailBase, ref tailLast);
        Check("running past the end again gets a fresh tail", c == wStart + 1000, (c - wStart) + " ms after start");

        // ---------- 5b. (user ): "可以选择只记录某个数据" ----------
        List<float> ot = new List<float> { 0f, 0.5f, 1f };
        List<int> ob = new List<int> { 0, 0, 0 };
        List<int> oww = new List<int> { 0, 500, 1000 };
        string timeOnly = SaveLike(dir, "Time Only", "clear", 1f, ot, ob, 1f, oww, 1700000000000L);
        float[] OT; int[] OB; string osg, oinf; bool olg; int[] OW; long OWS; bool OHas;
        bool ook = LoadLike(timeOnly, out OT, out OB, out osg, out oinf, out olg, out OW, out OWS, out OHas);
        Check("time-only run: wall clock kept, heart-rate column all zero",
              ook && OHas && OWS == 1700000000000L && OB[0] == 0 && OB[2] == 0,
              oinf + " hasWall=" + OHas + " bpm=" + OB[0] + "/" + OB[2]);
        Check("  the replay box shows '--' for a zero heart rate", ReplayBpmAt(0.9f, OT, OB) == 0, ReplayBpmAt(0.9f, OT, OB).ToString());
        float t1 = -1f; long b1 = 0; float l1 = -1000f;
        Check("  its time line still replays the recorded clock",
              ClockAt(0.75f, OT, OW, OWS, 3f, ref t1, ref b1, ref l1) == 1700000000000L + 750, "interpolated 750 ms in");

        List<int> hb = new List<int> { 90, 100, 110 };
        string hrOnly = SaveLike(dir, "HR Only", "clear", 1f, ot, hb, 1f);
        float[] HT; int[] HB; string hsg, hinf; bool hlg; int[] HW; long HWS; bool HHas;
        bool hok = LoadLike(hrOnly, out HT, out HB, out hsg, out hinf, out hlg, out HW, out HWS, out HHas);
        Check("heart-rate-only run: heart rate kept, no wall clock in the file",
              hok && !HHas && HWS == 0 && ReplayBpmAt(0.75f, HT, HB) == 105,
              hinf + " hasWall=" + HHas + " bpm@0.75=" + ReplayBpmAt(0.75f, HT, HB));
        Check("  its time line falls back to the live local clock",
              ClockAt(0.5f, HT, HW, HWS, 5f, ref t1, ref b1, ref l1, false) == long.MinValue, "no wall data -> live clock");

        // ---------- 6. failure paths must be reported, not swallowed ----------
        string missing = Path.Combine(dir, "nope" + ReplayExt);
        float[] T2; int[] B2; string s2, i2; bool l2; int[] W2; long WS2; bool H2;
        bool ok2 = LoadLike(missing, out T2, out B2, out s2, out i2, out l2, out W2, out WS2, out H2);
        Check("missing file reported", !ok2 && i2.StartsWith("File not found:"), i2);

        string nosamp = Path.Combine(dir, "nosamples" + ReplayExt);
        File.WriteAllText(nosamp, "{\"v\":1,\"song\":\"X\",\"samples\":[]}", new UTF8Encoding(false));
        float[] T3; int[] B3; string s3, i3; bool l3; int[] W3; long WS3; bool H3;
        bool ok3 = LoadLike(nosamp, out T3, out B3, out s3, out i3, out l3, out W3, out WS3, out H3);
        Check("empty samples reported", !ok3 && i3 == "No samples in this file", i3);

        string corrupt = Path.Combine(dir, "corrupt" + ReplayExt);
        File.WriteAllText(corrupt, "{\"v\":1,\"samples\":[[0,70],[0.5,", new UTF8Encoding(false));
        float[] T4; int[] B4; string s4, i4; bool l4; int[] W4; long WS4; bool H4;
        bool ok4 = LoadLike(corrupt, out T4, out B4, out s4, out i4, out l4, out W4, out WS4, out H4);
        Check("corrupt file surfaces error (no silent swallow)", !ok4 && l4 && i4.StartsWith("Load failed:"), i4);

        Console.WriteLine();
        Console.WriteLine(fail == 0 ? "ALL CHECKS PASSED" : (fail + " CHECK(S) FAILED"));
        Console.WriteLine("artifacts in " + dir);
        Environment.Exit(fail == 0 ? 0 : 1);
    }
}
