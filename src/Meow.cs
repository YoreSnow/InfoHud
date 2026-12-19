using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;

namespace InfoHud
{
    /// <summary>
    /// Runtime-only "meow" text mode. Typing the trigger phrase into the preset-code field
    /// and applying it turns InfoHud settings text, HUD text and InfoHud log output into 喵,
    /// while freezing settings until the mod is reloaded / disabled.
    /// </summary>
    internal static class Meow
    {
        internal const string TriggerCode = "喵喵喵";

        private const char MeowChar = '\u55B5';
        private const string HarmonyId = "InfoHud.Meow";
        private const string LogPrefix = "[InfoHud]";

        private static volatile bool _active;
        private static int _uiDepth;
        private static int _foldoutClickDepth;
        private static Harmony _harmony;
        private static bool _patchTried;
        private static int _patchOk;
        private static int _patchFailed;
        private static string _lastPatchError = "";
        private static UnityModManager.ModEntry.ModLogger _logger;

        private static readonly HashSet<string> RichTagNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b", "i", "u", "s", "color", "size", "material", "quad", "mark", "sub", "sup",
            "align", "allcaps", "alpha", "br", "font", "font-weight", "gradient", "indent",
            "line-height", "line-indent", "link", "lowercase", "nobr", "page", "pos",
            "position", "rotate", "smallcaps", "space", "style", "uppercase", "width",
            "height", "angle", "valign", "voffset", "cspace", "margin", "mspace", "noparse",
            "sprite", "9-slice"
        };

        internal static bool Active
        {
            get { return _active; }
        }

        internal static bool IsTriggerCode(string code)
        {
            return code != null && string.Equals(code.Trim(), TriggerCode, StringComparison.Ordinal);
        }

        internal static void Enter()
        {
            if (_active) return;
            _active = true;
            try { Main.OnMeowModeChanged(); } catch { }
            Main.Log("Meow mode enabled");
        }

        internal static void Reset()
        {
            bool was = _active;
            _active = false;
            _uiDepth = 0;
            _foldoutClickDepth = 0;
            if (was)
            {
                try { Main.OnMeowModeChanged(); } catch { }
            }
        }

        internal static void ResetForLoad()
        {
            bool was = _active;
            _active = false;
            _uiDepth = 0;
            _foldoutClickDepth = 0;
            if (was)
            {
                try { Main.OnMeowModeChanged(); } catch { }
            }
        }

        internal static void BeginUiScope()
        {
            _uiDepth++;
        }

        internal static void EndUiScope()
        {
            if (_uiDepth > 0) _uiDepth--;
        }

        internal static void BeginFoldoutClick()
        {
            _foldoutClickDepth++;
        }

        internal static void EndFoldoutClick()
        {
            if (_foldoutClickDepth > 0) _foldoutClickDepth--;
        }

        internal static string Apply(string text)
        {
            return Apply(text, true);
        }

        internal static string Apply(string text, bool preserveRichText)
        {
            return _active ? ConvertCore(text, preserveRichText) : text;
        }

        internal static string ApplyLog(string text)
        {
            return _active ? ConvertAll(text) : text;
        }

        internal static string ConvertText(string text)
        {
            return ConvertCore(text, true);
        }

        internal static string ConvertAll(string text)
        {
            return ConvertCore(text, false);
        }

        private static string ConvertCore(string text, bool preserveRichText)
        {
            if (string.IsNullOrEmpty(text)) return text;
            StringBuilder sb = null;
            int last = 0;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (preserveRichText && c == '<')
                {
                    int tagEnd = RichTagEnd(text, i);
                    if (tagEnd > i)
                    {
                        i = tagEnd;
                        continue;
                    }
                }
                int len = char.IsSurrogatePair(text, i) ? 2 : 1;
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (IsLetterCategory(category))
                {
                    if (sb == null) sb = new StringBuilder(text.Length + 8);
                    if (i > last) sb.Append(text, last, i - last);
                    sb.Append(MeowChar);
                    i += len;
                    last = i;
                }
                else
                {
                    i += len;
                }
            }
            if (sb == null) return text;
            if (last < text.Length) sb.Append(text, last, text.Length - last);
            return sb.ToString();
        }

        private static bool IsLetterCategory(UnicodeCategory category)
        {
            return category == UnicodeCategory.UppercaseLetter
                || category == UnicodeCategory.LowercaseLetter
                || category == UnicodeCategory.TitlecaseLetter
                || category == UnicodeCategory.ModifierLetter
                || category == UnicodeCategory.OtherLetter;
        }

        private static int RichTagEnd(string text, int start)
        {
            int close = text.IndexOf('>', start + 1);
            if (close < 0 || close - start > 160) return -1;
            int j = start + 1;
            if (j < close && text[j] == '/') j++;
            int nameStart = j;
            while (j < close)
            {
                char c = text[j];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-') j++;
                else break;
            }
            if (j == nameStart) return -1;
            string name = text.Substring(nameStart, j - nameStart);
            if (!RichTagNames.Contains(name)) return -1;
            return (j == close || text[j] == '=') ? close + 1 : -1;
        }

        // Replace only the GUIContent reference passed to Unity; callers keep their original text
        // (GUILayout.TextField returns the caller's content after GUI.DoTextField).
        private static void GuiContentPrefix(ref GUIContent content, GUIStyle style)
        {
            if (!_active || _uiDepth <= 0 || content == null) return;
            string text = content.text;
            string meow = ConvertCore(text, style == null || style.richText);
            if (!ReferenceEquals(text, meow) && !string.Equals(text, meow, StringComparison.Ordinal))
            {
                content = new GUIContent(meow, content.image, content.tooltip);
            }
        }

        // Return-value filters: controls stay enabled and clickable; only foldout buttons return true.
        private static void GuiButtonPostfix(ref bool __result)
        {
            if (_active && _uiDepth > 0 && _foldoutClickDepth <= 0) __result = false;
        }

        private static void GuiTogglePostfix(bool value, ref bool __result)
        {
            if (_active && _uiDepth > 0) __result = value;
        }

        private static void GuiSliderPostfix(float value, ref float __result)
        {
            if (_active && _uiDepth > 0) __result = value;
        }

        private static bool IsOwnLogger(UnityModManager.ModEntry.ModLogger logger)
        {
            return _active && logger != null && ReferenceEquals(logger, _logger);
        }

        private static void LoggerTextPrefix(UnityModManager.ModEntry.ModLogger __instance, ref string str)
        {
            if (IsOwnLogger(__instance))
            {
                str = ConvertAll(str);
            }
        }

        private static void StaticLoggerPrefix(ref string str, ref string prefix)
        {
            if (!_active || string.IsNullOrEmpty(prefix)) return;
            if (prefix.StartsWith(LogPrefix, StringComparison.Ordinal))
            {
                str = ConvertAll(str);
                prefix = ConvertAll(prefix);
            }
        }

        private static bool LoggerExceptionPrefix(UnityModManager.ModEntry.ModLogger __instance, string key, Exception e)
        {
            if (!IsOwnLogger(__instance)) return true;
            EmitMeowException(__instance, key, e);
            return false;
        }

        private static bool LoggerExceptionOnlyPrefix(UnityModManager.ModEntry.ModLogger __instance, Exception e)
        {
            if (!IsOwnLogger(__instance)) return true;
            EmitMeowException(__instance, null, e);
            return false;
        }

        private static void EmitMeowException(UnityModManager.ModEntry.ModLogger logger, string key, Exception e)
        {
            string msg = (key ?? "") + "\n" + (e == null ? "" : e.ToString());
            try { logger.Log(msg); } catch { }
        }

        internal static void EnsureInstalled(UnityModManager.ModEntry.ModLogger logger)
        {
            _logger = logger;
            if (_patchTried) return;
            _patchTried = true;
            try
            {
                _harmony = new Harmony(HarmonyId);
                MethodInfo guiPrefix = typeof(Meow).GetMethod("GuiContentPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo buttonPostfix = typeof(Meow).GetMethod("GuiButtonPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo togglePostfix = typeof(Meow).GetMethod("GuiTogglePostfix", BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo sliderPostfix = typeof(Meow).GetMethod("GuiSliderPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                Patch(typeof(GUI), "Label", new[] { typeof(Rect), typeof(GUIContent), typeof(GUIStyle) }, guiPrefix);
                Patch(typeof(GUI), "Button", new[] { typeof(Rect), typeof(GUIContent), typeof(GUIStyle) }, guiPrefix, buttonPostfix);
                Patch(typeof(GUI), "Toggle", new[] { typeof(Rect), typeof(bool), typeof(GUIContent), typeof(GUIStyle) }, guiPrefix, togglePostfix);
                Patch(typeof(GUI), "Box", new[] { typeof(Rect), typeof(GUIContent), typeof(GUIStyle) }, guiPrefix);
                Patch(typeof(GUI), "HorizontalSlider",
                    new[] { typeof(Rect), typeof(float), typeof(float), typeof(float) }, null, sliderPostfix);
                Patch(typeof(GUI), "HorizontalSlider",
                    new[] { typeof(Rect), typeof(float), typeof(float), typeof(float), typeof(GUIStyle), typeof(GUIStyle) }, null, sliderPostfix);
                Patch(typeof(GUI), "HorizontalSlider",
                    new[] { typeof(Rect), typeof(float), typeof(float), typeof(float), typeof(GUIStyle), typeof(GUIStyle), typeof(GUIStyle) }, null, sliderPostfix);
                MethodInfo doTextField = typeof(GUI).GetMethod("DoTextField", BindingFlags.Static | BindingFlags.NonPublic,
                    null, new[] { typeof(Rect), typeof(int), typeof(GUIContent), typeof(bool), typeof(int), typeof(GUIStyle) }, null);
                if (doTextField != null)
                {
                    PatchMethod(doTextField, "GUI.DoTextField", guiPrefix);
                }
                else
                {
                    _patchFailed++;
                }
                if (_logger != null)
                {
                    MethodInfo layoutRect = typeof(GUILayoutUtility).GetMethod("DoGetRect", BindingFlags.Static | BindingFlags.NonPublic,
                        null, new[] { typeof(GUIContent), typeof(GUIStyle), typeof(GUILayoutOption[]) }, null);
                    if (layoutRect != null)
                    {
                        PatchMethod(layoutRect, "GUILayoutUtility.DoGetRect", guiPrefix);
                    }
                    else
                    {
                        _patchFailed++;
                    }
                }
                Type loggerType = typeof(UnityModManager.ModEntry.ModLogger);
                MethodInfo textPrefix = typeof(Meow).GetMethod("LoggerTextPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                foreach (string name in new[] { "Log", "Error", "Critical", "Warning", "NativeLog" })
                {
                    Patch(loggerType, name, new[] { typeof(string) }, textPrefix);
                }
                MethodInfo exPrefix = typeof(Meow).GetMethod("LoggerExceptionPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo exOnlyPrefix = typeof(Meow).GetMethod("LoggerExceptionOnlyPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                Patch(loggerType, "LogException", new[] { typeof(string), typeof(Exception) }, exPrefix);
                Patch(loggerType, "LogException", new[] { typeof(Exception) }, exOnlyPrefix);
                Type staticLoggerType = typeof(UnityModManager).GetNestedType("Logger", BindingFlags.Public | BindingFlags.NonPublic);
                if (staticLoggerType != null)
                {
                    MethodInfo staticPrefix = typeof(Meow).GetMethod("StaticLoggerPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                    foreach (string name in new[] { "Log", "Error", "NativeLog" })
                    {
                        Patch(staticLoggerType, name, new[] { typeof(string), typeof(string) }, staticPrefix);
                    }
                }
                else
                {
                    _patchFailed += 3;
                }
            }
            catch (Exception e)
            {
                _patchFailed++;
                _lastPatchError = e.ToString();
                try { Main.LogErrorOnce("Meow.Install", e); } catch { }
            }
        }

        private static void Patch(Type targetType, string name, Type[] args, MethodInfo prefix, MethodInfo postfix = null)
        {
            if (prefix == null && postfix == null)
            {
                _patchFailed++;
                return;
            }
            try
            {
                MethodInfo target = targetType.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
                if (target == null)
                {
                    _patchFailed++;
                    return;
                }
                PatchMethod(target, targetType.Name + "." + name, prefix, postfix);
            }
            catch (Exception e)
            {
                _patchFailed++;
                _lastPatchError = e.ToString();
                try { Main.LogErrorOnce("Meow.Patch." + targetType.Name + "." + name, e); } catch { }
            }
        }

        private static void PatchMethod(MethodInfo target, string label, MethodInfo prefix, MethodInfo postfix = null)
        {
            try
            {
                _harmony.Patch(target,
                    prefix == null ? null : new HarmonyMethod(prefix),
                    postfix == null ? null : new HarmonyMethod(postfix));
                _patchOk++;
            }
            catch (Exception e)
            {
                _patchFailed++;
                _lastPatchError = label + ": " + e;
                try { Main.LogErrorOnce("Meow.Patch." + label, e); } catch { }
            }
        }
    }
}
