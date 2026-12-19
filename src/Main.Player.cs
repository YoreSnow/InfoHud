using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Xml.Serialization;
using ADOFAI;
using UnityEngine;
using UnityEngine.UI;
using UnityModManagerNet;

namespace InfoHud
{
    public static partial class Main
    {
        /// <summary>玩家名字（Steam 昵称 → 自定义名字 → Windows 用户名）。</summary>
        internal static string PlayerDisplayName()
        {
            PlayerSettings s = Conf.Player;
            if (s.UseSteamName)
            {
                string steam = SteamPersonaName();
                if (!string.IsNullOrEmpty(steam))
                {
                    return steam;
                }
            }
            if (!string.IsNullOrEmpty(s.PlayerName))
            {
                return s.PlayerName;
            }
            try
            {
                return Environment.UserName;
            }
            catch
            {
                return "";
            }
        }

        /// <summary>当前会显示的名字（只读）。</summary>
        public static string PlayerNameNow
        {
            get
            {
                try
                {
                    return PlayerDisplayName();
                }
                catch
                {
                    return "";
                }
            }
        }

        /// <summary>当前头像状态（本地图片 / Steam 头像 / 占位圆 + 原因）。</summary>
        public static string PlayerAvatarState
        {
            get
            {
                try
                {
                    PlayerSettings s = Conf.Player;
                    if (!string.IsNullOrEmpty(s.AvatarFile))
                    {
                        return AvatarPath(s.AvatarFile) != null
                            ? Tr("local image", "本地图片")
                            : Tr("image missing", "图片不见了");
                    }
                    if (_steamAvatarTex != null)
                    {
                        return Tr("Steam avatar", "Steam 头像");
                    }
                    if (!string.IsNullOrEmpty(_steamAvatarNote))
                    {
                        return Tr("placeholder (Steam: ", "占位圆（Steam：") + _steamAvatarNote + ")";
                    }
                    return Tr("waiting for the Steam avatar / placeholder", "等待 Steam 头像 / 占位圆");
                }
                catch
                {
                    return "";
                }
            }
        }

        /// <summary>名字的样式：字号 0 = 跟随全局字号；字体 / 字重跟随 HUD 字体。</summary>
        private static GUIStyle PlayerNameStyle(int fontSize)
        {
            GUIStyle hud = HudStyle;
            if (hud == null)
            {
                return null;
            }
            int size = Mathf.Max(8, fontSize > 0 ? fontSize : Mathf.RoundToInt(Conf.FontSize));
            if (_playerStyle == null || _playerStyleSize != size || _playerStyleFont != hud.font || _playerStyle.fontStyle != hud.fontStyle)
            {
                _playerStyle = new GUIStyle(hud);
                _playerStyle.fontSize = size;
                _playerStyle.richText = false;
                _playerStyle.wordWrap = false;
                _playerStyle.alignment = TextAnchor.MiddleLeft;
                _playerStyle.padding = new RectOffset(0, 0, 0, 0);
                _playerStyleSize = size;
                _playerStyleFont = hud.font;
            }
            return _playerStyle;
        }

        /// <summary>没有头像时那个圆里的首字母。</summary>
        private static GUIStyle PlayerInitialStyle(float size)
        {
            int px = Mathf.Max(8, Mathf.RoundToInt(size * 0.45f));
            if (_playerInitialStyle == null || _playerInitialSize != px || _playerInitialStyle.font != HudStyle.font)
            {
                GUIStyle s = new GUIStyle(HudStyle);
                s.fontSize = px;
                s.richText = false;
                s.wordWrap = false;
                s.alignment = TextAnchor.MiddleCenter;
                s.padding = new RectOffset(0, 0, 0, 0);
                _playerInitialStyle = s;
                _playerInitialSize = px;
            }
            return _playerInitialStyle;
        }

        /// <summary>每帧（OnUpdate 里）推进 Steam 头像的异步请求。</summary>
        private static void TickPlayer()
        {
            try
            {
                if (Conf == null || Conf.Player == null || !Conf.Player.Enabled || !Conf.Player.UseSteamAvatar)
                {
                    return;
                }
                if (!string.IsNullOrEmpty(Conf.Player.AvatarFile))
                {
                    return;
                }
                if (_steamAvatarTex != null)
                {
                    return;
                }
                if (!_steamAvatarStarted)
                {
                    StartSteamAvatarRequest();
                    return;
                }
                SteamAvatarTexture();
            }
            catch (Exception e)
            {
                if (_entry != null)
                {
                    Main.LogException("TickPlayer", e);
                }
            }
        }

        internal static bool InGameForBoxes()
        {
            try
            {
                scrController ctrl = scrController.instance;
                if (ctrl == null || !ctrl.gameworld)
                {
                    return false;
                }
                if (ADOBase.isLevelSelect || ADOBase.isCLS || ADOBase.isFreeroamScene)
                {
                    return false;
                }
                if (ADOBase.isLevelEditor)
                {
                    if (ctrl.paused) return false;
                    if (ADOBase.editor != null && ADOBase.editor.inStrictlyEditingMode) return false;
                }
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm == null || lm.listFloors == null || lm.listFloors.Count == 0)
                {
                    return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>只在「画 / 不画」真正切换时记一行，排查「开关没反应」时直接看日志。</summary>
        private static void LogPlayerBoxState(bool drawing, string reason)
        {
            if (_playerBoxLogged && _playerBoxLoggedValue == drawing)
            {
                return;
            }
            _playerBoxLogged = true;
            _playerBoxLoggedValue = drawing;
            try
            {
                scrController c = scrController.instance;
                scrLevelMaker lm = scrLevelMaker.instance;
                _entry.Logger.Log("player box " + (drawing ? "show" : "hide")
                    + " reason=" + reason
                    + " onlyInGame=" + Conf.Player.OnlyInGame
                    + " gameworld=" + (c != null && c.gameworld)
                    + " editor=" + ADOBase.isLevelEditor
                    + " paused=" + (c != null && c.paused)
                    + " levelSelect=" + ADOBase.isLevelSelect
                    + " floors=" + (lm != null && lm.listFloors != null ? lm.listFloors.Count : -1));
            }
            catch
            {
            }
        }

        private static void DrawPlayer(bool visible)
        {
            PlayerSettings s = Conf.Player;
            GUIStyle style = s.Enabled ? PlayerNameStyle(s.FontSize) : null;
            bool want = visible && s.Enabled && (!s.OnlyInGame || InGameForBoxes()) && style != null;
            if (!want)
            {
                LogPlayerBoxState(false, !visible ? "hud-hidden" : (!s.Enabled ? "disabled" : "only-in-game"));
                if (style == null)
                {
                    Vector2 none;
                    SlideBegin(11, false, new Rect(s.X, s.Y, 1f, 1f), out none);
                    return;
                }
            }
            else
            {
                LogPlayerBoxState(true, s.OnlyInGame ? "only-in-game" : "always");
            }

            string name = PlayerDisplayName();
            float avatar = Mathf.Clamp(Mathf.Round(s.AvatarSize), 8f, 512f);
            float gap = Mathf.Max(0f, Mathf.Round(s.Gap));
            int fontBase = Mathf.Max(8, s.FontSize > 0 ? s.FontSize : Mathf.RoundToInt(Conf.FontSize));
            float pad = Mathf.Max(6f, Mathf.Round(Mathf.Max(avatar * 0.12f, fontBase * 0.5f)));
            float nameW = string.IsNullOrEmpty(name) ? 0f : Hud.Measure(name, style).x;
            float lineH = Hud.LineHeight(style);
            float contentH = Mathf.Max(avatar, lineH);

            float autoW = pad * 2f + avatar + (nameW > 0f ? gap + nameW : 0f);
            float autoH = pad * 2f + contentH;
            float w = s.W > 0f ? Mathf.Max(24f, s.W) : Mathf.Ceil(autoW);
            float h = s.H > 0f ? Mathf.Max(12f, s.H) : Mathf.Ceil(autoH);
            float offX = (w - autoW) * 0.5f;
            float offY = (h - autoH) * 0.5f;

            Rect rect = new Rect(s.X, s.Y, w, h);
            Vector2 slide;
            if (!SlideBegin(11, want, rect, out slide))
            {
                return;
            }
            if (want)
            {
                HandleDrag(11, rect, ref s.X, ref s.Y);
            }
            if (!Hud.CanPaint)
            {
                return;
            }
            rect.position += slide;

            Hud.Texture(rect, _playerCache.Get(Hud.Px(w), Hud.Px(h), Hud.Corner(w, h, Conf.GlobalBox.Round), Conf.GlobalBox.Border, Conf.GlobalBox.Fill), Conf.GlobalBox.BgColor);

            float contentTop = rect.y + offY + pad;
            float contentLeft = rect.x + offX + pad;
            Rect avatarRect = new Rect(contentLeft, contentTop + (contentH - avatar) * 0.5f, avatar, avatar);
            Texture2D avatarTex = AvatarTexture(s.AvatarRound, Hud.Px(avatar));
            if (avatarTex != null)
            {
                Hud.Texture(avatarRect, avatarTex, Color.white, s.AvatarRound ? ScaleMode.StretchToFill : ScaleMode.ScaleAndCrop, true);
            }
            else
            {
                DrawAvatarPlaceholder(avatarRect, name);
            }

            if (!string.IsNullOrEmpty(name))
            {
                float maxW = Mathf.Max(1f, w - (avatarRect.xMax - rect.x) - pad);
                float drawW = Mathf.Min(nameW, maxW);
                Rect nameRect = new Rect(avatarRect.xMax + gap, contentTop + (contentH - lineH) * 0.5f, drawW, lineH);
                Color nameColor = s.NameFollowValue ? Conf.ValueColor : s.NameColor;
                if (s.ShowShadow)
                {
                    Hud.Label(new Rect(nameRect.x + 1f, nameRect.y + 1f, nameRect.width, nameRect.height), name, style, new Color(0f, 0f, 0f, 0.75f));
                }
                Hud.Label(nameRect, name, style, nameColor);
            }
        }

        private static void DrawAvatarPlaceholder(Rect rect, string name)
        {
            if (!Hud.CanPaint)
            {
                return;
            }
            int size = Mathf.Max(8, Hud.Px(Mathf.Min(rect.width, rect.height)));
            Hud.Texture(rect, _playerDotCache.Get(size), new Color(Conf.LabelColor.r, Conf.LabelColor.g, Conf.LabelColor.b, 0.35f));
            if (!string.IsNullOrEmpty(name))
            {
                string initial = char.IsHighSurrogate(name[0]) && name.Length > 1 ? name.Substring(0, 2) : name.Substring(0, 1);
                Hud.Label(rect, initial, PlayerInitialStyle(Mathf.Min(rect.width, rect.height)), Conf.ValueColor);
            }
        }

        /// <summary>当前该画哪张头像（本地图片 → Steam → null 让调用方画占位圆）。</summary>
        private static Texture2D AvatarTexture(bool round, int size)
        {
            Texture2D src = null;
            PlayerSettings s = Conf.Player;
            if (!string.IsNullOrEmpty(s.AvatarFile))
            {
                string path = AvatarPath(s.AvatarFile);
                if (!string.IsNullOrEmpty(path))
                {
                    src = LoadAvatarFile(path);
                }
            }
            if (src == null && s.UseSteamAvatar)
            {
                src = SteamAvatarTexture();
            }
            if (src == null)
            {
                return null;
            }
            if (!round)
            {
                return src;
            }
            return RoundAvatar(src, Mathf.Max(8, size));
        }

        private static string AvatarDir
        {
            get { return _entry != null ? Path.Combine(_entry.Path, "Avatar") : null; }
        }

        private static string AvatarPath(string fileName)
        {
            string dir = AvatarDir;
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName))
            {
                return null;
            }
            string path = Path.Combine(dir, fileName);
            return File.Exists(path) ? path : null;
        }

        /// <summary>读一张本地图片。</summary>
        private static Texture2D LoadAvatarFile(string path)
        {
            string key;
            try
            {
                key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + new FileInfo(path).Length;
            }
            catch
            {
                return null;
            }
            if (_avatarFileTex != null && _avatarFileKey == key)
            {
                return _avatarFileTex;
            }
            try
            {
                byte[] data = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                MethodInfo load = typeof(ImageConversion).GetMethod("LoadImage", new Type[] { typeof(Texture2D), typeof(byte[]) });
                if (load == null)
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                object ok = load.Invoke(null, new object[] { tex, data });
                if (!(ok is bool) || !(bool)ok)
                {
                    UnityEngine.Object.Destroy(tex);
                    _entry.Logger.Log(Main.DetailedLogEnabled
                        ? "InfoHud: cannot decode avatar image " + path
                        : "InfoHud: cannot decode avatar image");
                    return null;
                }
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                if (_avatarFileTex != null)
                {
                    UnityEngine.Object.Destroy(_avatarFileTex);
                }
                _avatarFileTex = tex;
                _avatarFileKey = key;
                _roundAvatarKey = "";
                return tex;
            }
            catch (Exception e)
            {
                Main.LogException("LoadAvatarFile", e);
                return null;
            }
        }

        /// <summary>圆形头像：按绘制尺寸重采样 + 中心正方形裁切 + 边缘抗锯齿的圆形 alpha。</summary>
        private static Texture2D RoundAvatar(Texture2D src, int size)
        {
            string key = src.GetInstanceID() + "|" + size;
            if (_roundAvatarTex != null && _roundAvatarKey == key)
            {
                return _roundAvatarTex;
            }
            try
            {
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                Color[] px = new Color[size * size];
                float r = size * 0.5f;
                float aspect = (float)src.width / Mathf.Max(1, src.height);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = x + 0.5f - r;
                        float dy = y + 0.5f - r;
                        float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                        float u = (x + 0.5f) / size;
                        float v = (y + 0.5f) / size;
                        if (aspect > 1f)
                        {
                            u = (u - 0.5f) / aspect + 0.5f;
                        }
                        else if (aspect < 1f)
                        {
                            v = (v - 0.5f) * aspect + 0.5f;
                        }
                        Color c = src.GetPixelBilinear(u, v);
                        c.a *= a;
                        px[y * size + x] = c;
                    }
                }
                tex.SetPixels(px);
                tex.Apply();
                if (_roundAvatarTex != null)
                {
                    UnityEngine.Object.Destroy(_roundAvatarTex);
                }
                _roundAvatarTex = tex;
                _roundAvatarKey = key;
                return tex;
            }
            catch (Exception e)
            {
                Main.LogException("RoundAvatar", e);
                return src;
            }
        }

        // ----- Steam（反射，取不到就当没有） -----

        /// <summary>在已加载的程序集里按类型全名找（不写死程序集名：3.1.1 / 3.4.0 都是 Facepunch.Steamworks.Win64.dll，但将来换个名字也不该让这里失效）。</summary>
        private static Type FindSteamType(string fullName)
        {
            try
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    Type t;
                    try
                    {
                        t = asms[i].GetType(fullName, false);
                    }
                    catch
                    {
                        continue;
                    }
                    if (t != null)
                    {
                        return t;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>Steam 昵称（30 秒缓存一次；Steam 没起来 / 没登录就返回空）。</summary>
        internal static string SteamPersonaName()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _steamNameNext)
            {
                return _steamName;
            }
            _steamNameNext = now + 30f;
            try
            {
                Type client = FindSteamType("Steamworks.SteamClient");
                if (client == null)
                {
                    _steamName = "";
                    return "";
                }
                System.Reflection.PropertyInfo valid = client.GetProperty("IsValid", BindingFlags.Public | BindingFlags.Static);
                object ok = valid != null ? valid.GetValue(null, null) : null;
                if (!(ok is bool) || !(bool)ok)
                {
                    _steamName = "";
                    return "";
                }
                System.Reflection.PropertyInfo nameProp = client.GetProperty("Name", BindingFlags.Public | BindingFlags.Static);
                object name = nameProp != null ? nameProp.GetValue(null, null) : null;
                _steamName = name as string ?? "";
            }
            catch
            {
                _steamName = "";
            }
            return _steamName;
        }

        private static void StartSteamAvatarRequest()
        {
            _steamAvatarStarted = true;
            _steamAvatarStartedAt = Time.realtimeSinceStartup;
            _steamAvatarNote = "";
            try
            {
                Type client = FindSteamType("Steamworks.SteamClient");
                Type friends = FindSteamType("Steamworks.SteamFriends");
                if (client == null || friends == null)
                {
                    _steamAvatarNote = "Steamworks not loaded";
                    return;
                }
                System.Reflection.PropertyInfo idProp = client.GetProperty("SteamId", BindingFlags.Public | BindingFlags.Static);
                object steamId = idProp != null ? idProp.GetValue(null, null) : null;
                if (steamId == null)
                {
                    _steamAvatarNote = "no SteamId";
                    return;
                }
                MethodInfo get = null;
                foreach (MethodInfo mi in friends.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (mi.Name == "GetMediumAvatarAsync" && mi.GetParameters().Length == 1)
                    {
                        get = mi;
                        break;
                    }
                }
                if (get == null)
                {
                    _steamAvatarNote = "no GetMediumAvatarAsync";
                    return;
                }
                _steamAvatarTask = get.Invoke(null, new object[] { steamId }) as System.Threading.Tasks.Task;
                if (_steamAvatarTask == null)
                {
                    _steamAvatarNote = "no task";
                }
            }
            catch (Exception e)
            {
                _steamAvatarNote = e.Message;
                _steamAvatarTask = null;
            }
        }

        private static Texture2D SteamAvatarTexture()
        {
            if (_steamAvatarTex != null)
            {
                return _steamAvatarTex;
            }
            if (_steamAvatarTask == null)
            {
                return null;
            }
            if (!_steamAvatarTask.IsCompleted)
            {
                if (Time.realtimeSinceStartup - _steamAvatarStartedAt > 12f)
                {
                    _steamAvatarNote = "timeout";
                    _steamAvatarTask = null;
                }
                return null;
            }
            System.Threading.Tasks.Task task = _steamAvatarTask;
            _steamAvatarTask = null;
            try
            {
                if (task.IsFaulted)
                {
                    Exception inner = task.Exception != null ? task.Exception.GetBaseException() : null;
                    _steamAvatarNote = inner != null ? inner.Message : "faulted";
                    return null;
                }
                object image = task.GetType().GetProperty("Result").GetValue(task, null);
                if (image == null)
                {
                    _steamAvatarNote = "no avatar";
                    return null;
                }
                Type it = image.GetType();
                int w = Convert.ToInt32(it.GetField("Width").GetValue(image));
                int h = Convert.ToInt32(it.GetField("Height").GetValue(image));
                byte[] data = it.GetField("Data").GetValue(image) as byte[];
                if (w <= 0 || h <= 0 || data == null || data.Length < w * h * 4)
                {
                    _steamAvatarNote = "bad image";
                    return null;
                }
                Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                Color32[] px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                {
                    int src = (h - 1 - y) * w * 4;
                    int dst = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int i = src + x * 4;
                        px[dst + x] = new Color32(data[i], data[i + 1], data[i + 2], data[i + 3]);
                    }
                }
                tex.SetPixels32(px);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.Apply();
                _steamAvatarTex = tex;
                _roundAvatarKey = "";
                return tex;
            }
            catch (Exception e)
            {
                _steamAvatarNote = e.Message;
                return null;
            }
        }

        /// <summary>设置页用：重新扫一遍 Avatar 文件夹。</summary>
        internal static void ReloadAvatarList()
        {
            _avatarFiles.Clear();
            try
            {
                string dir = AvatarDir;
                if (string.IsNullOrEmpty(dir))
                {
                    return;
                }
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    return;
                }
                string[] exts = { ".png", ".jpg", ".jpeg", ".bmp" };
                foreach (string file in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (Array.IndexOf(exts, ext) >= 0)
                    {
                        _avatarFiles.Add(file);
                    }
                }
                _avatarFiles.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                if (_entry != null)
                {
                    Main.LogException("ReloadAvatarList", e);
                }
            }
        }

        /// <summary>「重新加载头像」：丢掉已解码的图 / 已拉到的 Steam 头像，下次绘制重新来一遍。</summary>
        public static void ReloadPlayerAvatar()
        {
            _avatarFileKey = "";
            if (_avatarFileTex != null)
            {
                UnityEngine.Object.Destroy(_avatarFileTex);
                _avatarFileTex = null;
            }
            if (_roundAvatarTex != null)
            {
                UnityEngine.Object.Destroy(_roundAvatarTex);
                _roundAvatarTex = null;
            }
            _roundAvatarKey = "";
            if (_steamAvatarTex != null)
            {
                UnityEngine.Object.Destroy(_steamAvatarTex);
                _steamAvatarTex = null;
            }
            _steamAvatarStarted = false;
            _steamAvatarTask = null;
            _steamAvatarNote = "";
            ReloadAvatarList();
        }

        private static void AvatarSelectButton(string text, string fileName)
        {
            Color old = GUI.backgroundColor;
            if ((Conf.Player.AvatarFile ?? "") == fileName)
            {
                GUI.backgroundColor = new Color(0.4f, 0.9f, 0.4f, 1f);
            }
            if (UiRowButton(text, 110f))
            {
                Conf.Player.AvatarFile = fileName;
                _roundAvatarKey = "";
                _steamAvatarNote = "";
                RequestSave();
            }
            GUI.backgroundColor = old;
        }

    }
}
