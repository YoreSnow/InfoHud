using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace InfoHud
{
    /// <summary>
    /// Blocks the game's own mouse and keyboard input while a self-drawn window is open.
    ///
    /// The game reads input in two independent ways: uGUI (<see cref="EventSystem"/> input
    /// modules) and direct calls to <see cref="Input"/> from game code. This class covers both:
    /// Harmony prefixes on the <see cref="Input"/> getters return "nothing pressed" while the
    /// gate is on, and the current <see cref="EventSystem"/> input modules are disabled so uGUI
    /// controls and input fields do not react.
    /// </summary>
    internal static class InputBlock
    {
        private const string HarmonyId = "InfoHud.InputBlock";

        private static Harmony _harmony;
        private static bool _installTried;
        private static int _patchCount;
        private static readonly List<string> _patchFailed = new List<string>();

        /// <summary>Gate state: true = the game sees no input.</summary>
        private static bool _active;
        /// <summary>Greater than 0 while this mod reads real input for itself.</summary>
        private static int _bypass;

        private static EventSystem _mutedEs;
        private static readonly List<BaseInputModule> _mutedModules = new List<BaseInputModule>();
        private static bool _navSaved;
        private static bool _navValue;

        private static bool _cursorSaved;
        private static bool _cursorVisible;
        private static CursorLockMode _cursorLock = CursorLockMode.None;

        /// <summary>Mouse position reported while blocked (outside the screen).</summary>
        private static readonly Vector3 OffscreenMouse = new Vector3(-10000f, -10000f, 0f);

        private static bool Blocked
        {
            get { return _active && _bypass == 0; }
        }

        /// <summary>Reads a held key regardless of the gate (used for this mod's own hotkeys).</summary>
        internal static bool GetKey(KeyCode key)
        {
            _bypass++;
            try { return Input.GetKey(key); }
            finally { _bypass--; }
        }

        /// <summary>Reads a key press regardless of the gate.</summary>
        internal static bool GetKeyDown(KeyCode key)
        {
            _bypass++;
            try { return Input.GetKeyDown(key); }
            finally { _bypass--; }
        }

        /// <summary>Called once per frame with the window's open state; keeps the gate in sync.</summary>
        internal static void Enforce(bool shouldBlock)
        {
            try
            {
                if (shouldBlock)
                {
                    if (!_active)
                    {
                        SetActive(true);
                    }
                    else
                    {
                        MuteEventSystem();
                    }
                }
                else if (_active)
                {
                    SetActive(false);
                }
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("InputBlock.Enforce", e);
            }
        }

        internal static void SetActive(bool on)
        {
            if (on == _active)
            {
                return;
            }
            if (on)
            {
                try { EnsureInstalled(); } catch (Exception e) { Main.LogErrorOnce("InputBlock.Install", e); }
                _active = true;
                SaveCursor();
                MuteEventSystem();
                Main.Log("[input] game input blocked (harmony patches=" + _patchCount
                         + (_patchFailed.Count > 0 ? ", failed=" + string.Join(",", _patchFailed.ToArray()) : "")
                         + ")");
            }
            else
            {
                _active = false;
                _bypass = 0;
                RestoreEventSystem();
                RestoreCursor();
                Main.Log("[input] game input restored");
            }
        }

        /// <summary>Installs the Harmony patches once. Safe to call repeatedly.</summary>
        internal static void EnsureInstalled()
        {
            if (_installTried)
            {
                return;
            }
            _installTried = true;
            try
            {
                _harmony = new Harmony(HarmonyId);

                MethodInfo boolPrefix = PrefixOf("BoolPrefix");
                MethodInfo floatPrefix = PrefixOf("FloatPrefix");
                MethodInfo vec2Prefix = PrefixOf("Vector2Prefix");
                MethodInfo vec3Prefix = PrefixOf("Vector3Prefix");
                MethodInfo stringPrefix = PrefixOf("StringPrefix");

                Patch("GetKey", new[] { typeof(KeyCode) }, boolPrefix);
                Patch("GetKeyDown", new[] { typeof(KeyCode) }, boolPrefix);
                Patch("GetKeyUp", new[] { typeof(KeyCode) }, boolPrefix);
                Patch("GetKey", new[] { typeof(string) }, boolPrefix);
                Patch("GetKeyDown", new[] { typeof(string) }, boolPrefix);
                Patch("GetKeyUp", new[] { typeof(string) }, boolPrefix);

                Patch("GetMouseButton", new[] { typeof(int) }, boolPrefix);
                Patch("GetMouseButtonDown", new[] { typeof(int) }, boolPrefix);
                Patch("GetMouseButtonUp", new[] { typeof(int) }, boolPrefix);

                Patch("GetButton", new[] { typeof(string) }, boolPrefix);
                Patch("GetButtonDown", new[] { typeof(string) }, boolPrefix);
                Patch("GetButtonUp", new[] { typeof(string) }, boolPrefix);

                Patch("GetAxis", new[] { typeof(string) }, floatPrefix);
                Patch("GetAxisRaw", new[] { typeof(string) }, floatPrefix);

                Patch("get_anyKey", Type.EmptyTypes, boolPrefix);
                Patch("get_anyKeyDown", Type.EmptyTypes, boolPrefix);
                Patch("get_mousePosition", Type.EmptyTypes, vec3Prefix);
                Patch("get_mouseScrollDelta", Type.EmptyTypes, vec2Prefix);
                Patch("get_inputString", Type.EmptyTypes, stringPrefix);
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("InputBlock.Install", e);
            }
            Main.Log("[input] install: patches=" + _patchCount
                     + (_patchFailed.Count > 0 ? ", failed=" + string.Join(",", _patchFailed.ToArray()) : ""));
        }

        private static MethodInfo PrefixOf(string name)
        {
            return typeof(InputBlock).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
        }

        private static void Patch(string name, Type[] args, MethodInfo prefix)
        {
            MethodInfo target = null;
            try
            {
                target = typeof(Input).GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null);
            }
            catch
            {
            }
            if (target == null || prefix == null)
            {
                _patchFailed.Add(name);
                return;
            }
            try
            {
                _harmony.Patch(target, new HarmonyMethod(prefix));
                _patchCount++;
            }
            catch (Exception e)
            {
                _patchFailed.Add(name);
                Main.LogErrorOnce("InputBlock.Patch." + name, e);
            }
        }

        private static bool BoolPrefix(ref bool __result)
        {
            if (!Blocked) return true;
            __result = false;
            return false;
        }

        private static bool FloatPrefix(ref float __result)
        {
            if (!Blocked) return true;
            __result = 0f;
            return false;
        }

        private static bool Vector2Prefix(ref Vector2 __result)
        {
            if (!Blocked) return true;
            __result = Vector2.zero;
            return false;
        }

        private static bool Vector3Prefix(ref Vector3 __result)
        {
            if (!Blocked) return true;
            __result = OffscreenMouse;
            return false;
        }

        private static bool StringPrefix(ref string __result)
        {
            if (!Blocked) return true;
            __result = "";
            return false;
        }

        /// <summary>Disables the current EventSystem's input modules; re-applied every frame.</summary>
        private static void MuteEventSystem()
        {
            EventSystem es = EventSystem.current;
            if (es == null)
            {
                return;
            }
            if (es != _mutedEs)
            {
                RestoreEventSystem();
                _mutedEs = es;
                try
                {
                    _mutedModules.Clear();
                    es.GetComponents(_mutedModules);
                    for (int i = _mutedModules.Count - 1; i >= 0; i--)
                    {
                        // Only remember modules that were enabled, so restoring does not
                        // enable something the game or another mod had turned off.
                        BaseInputModule m = _mutedModules[i];
                        if (m == null || !m.enabled) _mutedModules.RemoveAt(i);
                    }
                    _navSaved = true;
                    _navValue = es.sendNavigationEvents;
                    es.sendNavigationEvents = false;
                }
                catch (Exception e)
                {
                    Main.LogErrorOnce("InputBlock.Mute", e);
                }
            }
            for (int i = 0; i < _mutedModules.Count; i++)
            {
                BaseInputModule m = _mutedModules[i];
                if (m != null && m.enabled)
                {
                    m.enabled = false;
                }
            }
        }

        private static void RestoreEventSystem()
        {
            for (int i = 0; i < _mutedModules.Count; i++)
            {
                BaseInputModule m = _mutedModules[i];
                if (m != null)
                {
                    m.enabled = true;
                }
            }
            _mutedModules.Clear();
            try
            {
                if (_navSaved && _mutedEs != null)
                {
                    _mutedEs.sendNavigationEvents = _navValue;
                }
            }
            catch
            {
            }
            _navSaved = false;
            _mutedEs = null;
        }

        private static void SaveCursor()
        {
            if (_cursorSaved)
            {
                return;
            }
            _cursorSaved = true;
            try
            {
                _cursorVisible = Cursor.visible;
                _cursorLock = Cursor.lockState;
                Cursor.visible = true;
                if (Cursor.lockState != CursorLockMode.None)
                {
                    Cursor.lockState = CursorLockMode.None;
                }
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("InputBlock.Cursor", e);
            }
        }

        private static void RestoreCursor()
        {
            if (!_cursorSaved)
            {
                return;
            }
            _cursorSaved = false;
            try
            {
                Cursor.visible = _cursorVisible;
                Cursor.lockState = _cursorLock;
            }
            catch (Exception e)
            {
                Main.LogErrorOnce("InputBlock.CursorRestore", e);
            }
        }
    }
}
