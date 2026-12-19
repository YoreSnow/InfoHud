using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;

// Offline checks for TUF same-chart variant selection.
// Invokes Tuf.IsSameChartVariant on the built assembly with representative API fields:
//   - HALL U13/U16 share a TUF creator id even though the local author differs from the TUF name.
//   - The Limit Does Not Exist still rejects versions whose TUF creator is different.
//   - An empty local author still accepts the candidate.
//   - Version rows show only the TUF id and forum title.
internal static class ProbeTufVariants
{
    private static int _fail;
    private static Type _tuf;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  [ok]   " : "  [FAIL] ") + what);
        if (!ok) _fail++;
    }

    private static void SetStatic(string field, object value)
    {
        FieldInfo f = _tuf.GetField(field, BindingFlags.NonPublic | BindingFlags.Static);
        if (f == null) throw new Exception("missing field " + field);
        f.SetValue(null, value);
    }

    private static bool SameVariant(JObject candidate, JObject autoLevel)
    {
        MethodInfo m = _tuf.GetMethod("IsSameChartVariant", BindingFlags.NonPublic | BindingFlags.Static, null,
            new[] { typeof(JObject), typeof(JObject) }, null);
        if (m == null) throw new Exception("missing IsSameChartVariant(JObject, JObject)");
        return (bool)m.Invoke(null, new object[] { candidate, autoLevel });
    }

    private static void Main(string[] args)
    {
        string dll = args.Length > 0 ? args[0] : Path.Combine("..", "build", "InfoHud.dll");
        string managed = args.Length > 1 ? args[1] : Path.Combine("..", "refs", "Managed");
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
            catch { }
            return null;
        };

        Assembly ih = Assembly.Load(File.ReadAllBytes(dll));
        _tuf = ih.GetType("InfoHud.Tuf", true);

        SetStatic("_curTiles", 8062);
        SetStatic("_curTilesNew", 7945);
        SetStatic("_curBpm", 210.0);
        SetStatic("_curAuto", 0);
        SetStatic("_curMid", 117);
        SetStatic("_curLenMs", 370062.0);
        SetStatic("_curAuthor", "hangazi");

        JObject hallU13 = JObject.Parse(
            "{\"id\":9156,\"tilecount\":7944,\"bpm\":210,\"midspinCount\":117,\"levelLengthInMs\":369178.0575239267," +
            "\"levelCredits\":[{\"creator\":{\"id\":11,\"name\":\"한가지\",\"creatorAliases\":[]}}]}");
        JObject hallU16 = JObject.Parse(
            "{\"id\":5376,\"tilecount\":7944,\"bpm\":210,\"midspinCount\":117,\"levelLengthInMs\":369178.0575239267," +
            "\"levelCredits\":[{\"creator\":{\"id\":11,\"name\":\"한가지\",\"creatorAliases\":[]}}]}");

        Check(!SameVariant(hallU16, null), "HALL U16 alone is not matched by the local author name");
        Check(SameVariant(hallU16, hallU13), "HALL U16 is accepted with autoLevel through the shared TUF creator id");
        Check(SameVariant(hallU13, hallU13), "HALL U13 passes the variant check");

        Type altType = _tuf.GetNestedType("AltEntry", BindingFlags.NonPublic);
        MethodInfo altLabel = _tuf.GetMethod("AltRowLabel", BindingFlags.NonPublic | BindingFlags.Static);
        if (altType == null || altLabel == null)
        {
            Check(false, "AltEntry / AltRowLabel not found");
        }
        else
        {
            object alt13 = Activator.CreateInstance(altType, true);
            altType.GetField("Id").SetValue(alt13, 9156L);
            altType.GetField("Name").SetValue(alt13, "HALL (No Judgement Limit)");
            altType.GetField("Suffix").SetValue(alt13, "(No Judgement Limit)");
            altType.GetField("Specials").SetValue(alt13, "");
            object alt16 = Activator.CreateInstance(altType, true);
            altType.GetField("Id").SetValue(alt16, 5376L);
            altType.GetField("Name").SetValue(alt16, "HALL");
            altType.GetField("Suffix").SetValue(alt16, "");
            altType.GetField("Specials").SetValue(alt16, "HP bar, 10-key limit, detailed judgement");
            Check((string)altLabel.Invoke(null, new[] { alt13 }) == "#9156 HALL (No Judgement Limit)",
                "HALL U13 row displays #9156 and the forum title");
            Check((string)altLabel.Invoke(null, new[] { alt16 }) == "#5376 HALL",
                "HALL U16 row displays only #5376 HALL without special tags");
        }

        SetStatic("_curTiles", 1361);
        SetStatic("_curTilesNew", 1361);
        SetStatic("_curBpm", 260.0);
        SetStatic("_curAuto", 0);
        SetStatic("_curMid", 0);
        SetStatic("_curLenMs", 114457.0);
        SetStatic("_curAuthor", "kbamgoesn");

        JObject limitAuto = JObject.Parse(
            "{\"id\":3072,\"tilecount\":1360,\"bpm\":260,\"midspinCount\":0,\"levelLengthInMs\":113707.26513478196," +
            "\"levelCredits\":[{\"creator\":{\"id\":58,\"name\":\"-K\",\"creatorAliases\":[]}},{\"creator\":{\"id\":862,\"name\":\"BamgoeSN\",\"creatorAliases\":[]}}]}");
        JObject limitStranger = JObject.Parse(
            "{\"id\":15412,\"tilecount\":1360,\"bpm\":260,\"midspinCount\":0,\"levelLengthInMs\":113711.53846154072," +
            "\"levelCredits\":[{\"creator\":{\"id\":2889,\"name\":\"포로비\",\"creatorAliases\":[]}}]}");

        Check(SameVariant(limitAuto, null), "The Limit #3072 is accepted by the local author");
        Check(!SameVariant(limitStranger, null), "The Limit #15412 is rejected by the local author rule");
        Check(!SameVariant(limitStranger, limitAuto), "The Limit #15412 is rejected by a different TUF creator id");

        SetStatic("_curAuthor", "");
        Check(SameVariant(limitStranger, null), "An empty local author still accepts the candidate");

        Console.WriteLine(_fail == 0 ? "PROBE TUF VARIANTS RESULT: PASS" : "PROBE TUF VARIANTS RESULT: FAIL(" + _fail + ")");
        Environment.Exit(_fail == 0 ? 0 : 1);
    }
}
