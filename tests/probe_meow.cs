using System;
using System.IO;
using System.Reflection;

// Offline checks for the "meow" text mode.
// Loads the built InfoHud.dll and exercises Meow.ConvertText / IsTriggerCode / Apply / Reset,
// the real Main.ApplyImportCode trigger branch, and verifies all Harmony targets are found.
internal static class ProbeMeow
{
    private static int _fail;
    private static Type _meow;
    private static Type _main;
    private static Type _settings;
    private static FieldInfo _confField;
    private static MethodInfo _convert;
    private static MethodInfo _convertAll;
    private static MethodInfo _trigger;
    private static MethodInfo _apply;
    private static MethodInfo _enter;
    private static MethodInfo _reset;
    private static PropertyInfo _active;
    private static MethodInfo _ensure;
    private static MethodInfo _applyCode;
    private static MethodInfo _save;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  [ok]   " : "  [FAIL] ") + what);
        if (!ok) _fail++;
    }

    private const BindingFlags StaticAny = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static string Convert(string text)
    {
        return (string)_convert.Invoke(null, new object[] { text });
    }

    private static bool Trigger(string text)
    {
        return (bool)_trigger.Invoke(null, new object[] { text });
    }

    private static string Apply(string text)
    {
        return (string)_apply.Invoke(null, new object[] { text });
    }

    private static bool Active()
    {
        return (bool)_active.GetValue(null, null);
    }

    private static void Reset()
    {
        _reset.Invoke(null, null);
    }

    private static object NewConf()
    {
        object conf = Activator.CreateInstance(_settings);
        _confField.SetValue(null, conf);
        return conf;
    }

    private static object GetField(object obj, string name)
    {
        return obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(obj);
    }

    private static void SetField(object obj, string name, object value)
    {
        obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(obj, value);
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
                foreach (string dir in new[] { managed, Path.Combine(managed, "UnityModManager") })
                {
                    string f = Path.Combine(dir, simple + ".dll");
                    if (File.Exists(f)) return Assembly.Load(File.ReadAllBytes(f));
                }
            }
            catch { }
            return null;
        };

        Assembly ih = Assembly.Load(File.ReadAllBytes(dll));
        _meow = ih.GetType("InfoHud.Meow", true);
        _main = ih.GetType("InfoHud.Main", true);
        _settings = ih.GetType("InfoHud.Settings", true);
        _confField = _main.GetField("Conf", BindingFlags.Static | BindingFlags.Public);
        _convert = _meow.GetMethod("ConvertText", StaticAny);
        _convertAll = _meow.GetMethod("ConvertAll", StaticAny);
        _trigger = _meow.GetMethod("IsTriggerCode", StaticAny);
        _apply = _meow.GetMethod("Apply", StaticAny, null, new[] { typeof(string) }, null);
        _enter = _meow.GetMethod("Enter", StaticAny);
        _reset = _meow.GetMethod("Reset", StaticAny);
        _active = _meow.GetProperty("Active", StaticAny);
        _ensure = _meow.GetMethod("EnsureInstalled", StaticAny);
        _applyCode = _main.GetMethod("ApplyImportCode", StaticAny);
        foreach (MethodInfo method in _settings.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            if (method.Name == "Save" && method.GetParameters().Length == 1)
            {
                _save = method;
                break;
            }
        }
        if (_convert == null || _convertAll == null || _trigger == null || _apply == null || _reset == null || _active == null || _ensure == null || _applyCode == null)
        {
            throw new Exception("Meow probe target method missing");
        }

        // Text conversion
        Check(Convert(null) == null, "null is returned unchanged");
        Check(Convert("") == "", "empty string is returned unchanged");
        Check(Convert("abcXYZ 123 !?") == "喵喵喵喵喵喵 123 !?", "ASCII letters become one 喵 each; digits / spaces / punctuation stay");
        Check(Convert("启用心率框") == "喵喵喵喵喵", "five Chinese characters -> five 喵");
        Check(Convert("TUF 框 2 个") == "喵喵喵 喵 2 喵", "mixed text: one 喵 per letter / Han character");
        Check(Convert("偏移 +0.05s") == "喵喵 +0.05喵", "units: letters become 喵, numbers and signs stay");
        Check(Convert("φ1.0.0 αβ") == "喵1.0.0 喵喵", "Greek letters (including version φ) become 喵");
        Check(Convert("こんにちは 한글") == "喵喵喵喵喵 喵喵", "kana / Hangul are Unicode letters too");
        string ext = char.ConvertFromUtf32(0x20000);
        Check(Convert(ext + "A") == "喵喵", "a supplementary-plane Han character is one code point -> one 喵");
        Check(Convert("abc_123-+-😺") == "喵喵喵_123-+-😺", "symbols / emoji / digits stay");

        string rich = "<color=#A0FF4E>Perfect</color> <size=20>XACC 98%</size>";
        string richWant = "<color=#A0FF4E>喵喵喵喵喵喵喵</color> <size=20>喵喵喵喵 98%</size>";
        Check(Convert(rich) == richWant, "rich-text tags stay intact; only visible letters change");
        Check(Convert(richWant) == richWant, "transforming twice is idempotent");
        Check(Convert("x<y>z") == "喵<喵>喵", "unknown tags / comparison text are not treated as rich text");
        string sample = "InfoHud φ1.0.0 loaded <color=#fff>喵</color>";
        Check(Convert(sample) == Convert(Convert(sample)), "mixed text is idempotent");
        string logged = (string)_convertAll.Invoke(null, new object[] { rich });
        bool noLatinLeft = true;
        foreach (char ch in logged)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) noLatinLeft = false;
        }
        Check(noLatinLeft && logged.IndexOf("喵喵喵喵喵", StringComparison.Ordinal) >= 0 && logged.IndexOf("98%", StringComparison.Ordinal) >= 0,
            "log conversion also replaces letters inside tag-like text; digits and punctuation stay");

        // Trigger
        Check(Trigger("喵喵喵"), "exact trigger phrase is recognized");
        Check(Trigger("  喵喵喵\r\n"), "leading / trailing whitespace is ignored");
        Check(!Trigger("喵喵"), "two characters do not trigger");
        Check(!Trigger("喵喵喵喵"), "four characters do not trigger");
        Check(!Trigger("喵喵喵IH1"), "trigger phrase plus extra content does not trigger");
        Check(!Trigger("IH1abc"), "a normal share code is not a trigger");
        Check(!Trigger(null), "null is not a trigger");

        // Entry point / Active / Reset / freeze
        object oldConf = _confField.GetValue(null);
        object conf = NewConf();
        SetField(conf, "PresetImportCode", "喵喵喵");
        SetField(conf, "ShowBox1", true);
        SetField(conf, "FontSize", 23f);
        Reset();
        Check(!Active(), "initial state is inactive");
        string inactiveText = "abc";
        Check(ReferenceEquals(Apply(inactiveText), inactiveText), "inactive Apply returns the original string reference");

        bool hit;
        try
        {
            hit = (bool)_applyCode.Invoke(null, new object[] { false });
        }
        catch (TargetInvocationException ex)
        {
            Check(false, "trigger entry threw: " + ex.InnerException);
            hit = false;
        }
        Check(hit, "ApplyImportCode returns true when the field is exactly the trigger phrase");
        Check(Active(), "Meow.Active is true after the trigger");
        Check((bool)GetField(conf, "ShowBox1") && Math.Abs((float)GetField(conf, "FontSize") - 23f) < 0.01f,
            "trigger leaves existing settings unchanged (ShowBox1 / FontSize)");
        Check((string)GetField(conf, "PresetImportCode") == "喵喵喵", "trigger does not clear the input buffer");
        Check(Apply("abc 123") == "喵喵喵 123", "active Apply converts by the documented rule");
        try
        {
            bool second = (bool)_applyCode.Invoke(null, new object[] { true });
            Check(!second, "a second ApplyImportCode while active is rejected (no preset / setting change)");
        }
        catch (TargetInvocationException ex)
        {
            Check(false, "a second ApplyImportCode threw: " + ex.InnerException);
        }
        bool saveFailed = false;
        try
        {
            _save.Invoke(conf, new object[] { null });
        }
        catch (TargetInvocationException ex)
        {
            saveFailed = true;
            Console.WriteLine("    Save active exception: " + ex.InnerException);
        }
        Check(!saveFailed, "Settings.Save is a no-op while active (null ModEntry does not throw)");

        // Controls remain enabled; return-value postfixes make them clickable without changing values.
        MethodInfo beginUi = _meow.GetMethod("BeginUiScope", StaticAny);
        MethodInfo endUi = _meow.GetMethod("EndUiScope", StaticAny);
        MethodInfo beginFold = _meow.GetMethod("BeginFoldoutClick", StaticAny);
        MethodInfo endFold = _meow.GetMethod("EndFoldoutClick", StaticAny);
        MethodInfo buttonPost = _meow.GetMethod("GuiButtonPostfix", StaticAny);
        MethodInfo togglePost = _meow.GetMethod("GuiTogglePostfix", StaticAny);
        MethodInfo sliderPost = _meow.GetMethod("GuiSliderPostfix", StaticAny);
        beginUi.Invoke(null, null);
        object[] toggleArgs = new object[] { true, false };
        togglePost.Invoke(null, toggleArgs);
        Check((bool)toggleArgs[1], "Active + settings UI: Toggle returns its original value (cannot be checked)");
        object[] buttonArgs = new object[] { true };
        buttonPost.Invoke(null, buttonArgs);
        Check(!(bool)buttonArgs[0], "Active + settings UI: a normal Button click returns false (callback does not run)");
        beginFold.Invoke(null, null);
        buttonArgs = new object[] { true };
        buttonPost.Invoke(null, buttonArgs);
        endFold.Invoke(null, null);
        Check((bool)buttonArgs[0], "Active + settings UI: a Foldout button click is allowed (sections expand / collapse)");
        object[] sliderArgs = new object[] { 5.5f, 7.75f };
        sliderPost.Invoke(null, sliderArgs);
        Check(Math.Abs((float)sliderArgs[1] - 5.5f) < 0.001f, "Active + settings UI: Slider returns its original value (dragging has no effect)");
        endUi.Invoke(null, null);
        Reset();
        Check(!Active(), "Meow.Active is false after Reset");
        Check(Apply("abc") == "abc", "Apply no longer changes text after Reset");
        beginUi.Invoke(null, null);
        buttonArgs = new object[] { true };
        buttonPost.Invoke(null, buttonArgs);
        endUi.Invoke(null, null);
        Check((bool)buttonArgs[0], "after Reset, a normal Button click works again");

        // Harmony targets
        try
        {
            _ensure.Invoke(null, new object[] { null });
        }
        catch (TargetInvocationException ex)
        {
            Check(false, "EnsureInstalled threw: " + ex.InnerException);
        }
        FieldInfo failedField = _meow.GetField("_patchFailed", BindingFlags.Static | BindingFlags.NonPublic);
        FieldInfo okField = _meow.GetField("_patchOk", BindingFlags.Static | BindingFlags.NonPublic);
        int failed = failedField != null ? (int)failedField.GetValue(null) : -1;
        int ok = okField != null ? (int)okField.GetValue(null) : -1;
        FieldInfo errorField = _meow.GetField("_lastPatchError", BindingFlags.Static | BindingFlags.NonPublic);
        string patchError = errorField != null ? (string)errorField.GetValue(null) : "";
        if (!string.IsNullOrEmpty(patchError)) Console.WriteLine("    last patch error: " + patchError);
        Console.WriteLine("    meow patches: ok=" + ok + " failed=" + failed);
        Check(failed == 0 && ok >= 18, "all offline-verifiable GUI text / click filters / logger targets installed (layout patch is game-only)");

        Reset();
        _confField.SetValue(null, oldConf);
        Console.WriteLine(_fail == 0 ? "PROBE MEOW RESULT: PASS" : ("PROBE MEOW RESULT: FAIL (" + _fail + ")"));
        Environment.Exit(_fail == 0 ? 0 : 1);
    }
}
