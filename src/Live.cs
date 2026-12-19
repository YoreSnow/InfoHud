using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityModManagerNet;

namespace InfoHud
{
    /// <summary>直播弹幕框的设置。</summary>
    public class LiveSettings
    {
        /// <summary>总开关。</summary>
        public bool Enabled;

        /// <summary>直播间号，支持短号（如 6 → 7734200，由 room_init 换算）。</summary>
        public string RoomId = "";

        /// <summary>只在游玩关卡时显示。</summary>
        public bool OnlyInGame;

        // ---------- 位置与尺寸（参考单位，1080p 基准，由 Hud.Scale 缩放）----------

        public float X = 24f;
        public float Y = 700f;
        /// <summary>框宽。</summary>
        public float W = 420f;
        /// <summary>框高。</summary>
        public float H = 300f;
        public int FontSize = 15;
        /// <summary>行与行之间的间距。</summary>
        public float LineGap = 5f;
        /// <summary>框内边距。</summary>
        public float Pad = 12f;
        /// <summary>画框（关掉 = 只显示文字，半透明底也不画）。</summary>
        public bool ShowBox = true;
        /// <summary>水平居中（居中后只能上下拖，和歌词框同一约定）。</summary>
        public bool CenterX;
        public bool ShowShadow = true;

        // ---------- 内容 ----------

        /// <summary>最多显示多少条（按高度也算，这里是一道保险，防止超短弹幕把框塞满）。</summary>
        public int MaxMessages = 10;

        /// <summary>保留多少条历史（滚轮往上翻能看到的量）。</summary>
        public int HistoryLimit = 200;
        /// <summary>单条弹幕最多占几行，超出的行截断。</summary>
        public int MaxLinesPerMsg = 3;
        /// <summary>显示头像（关掉 = 文字整体左移，不留空位）。</summary>
        public bool ShowAvatar = true;
        public float AvatarSize = 28f;
        /// <summary>显示送礼物消息（礼物名 + 数量 + 图标）。</summary>
        public bool ShowGift = true;
        /// <summary>显示醒目留言（SK 置顶区）。</summary>
        public bool ShowSuperChat = true;
        /// <summary>昵称最长几个字。0 = 不限制。仅当 <see cref="AutoClipName"/> 打开时生效。</summary>
        public int MaxNameChars;

        /// <summary>是否把过长昵称截断成「前 N 字…」。关掉则始终显示完整昵称。</summary>
        public bool AutoClipName = true;

        /// <summary>显示醒目留言的价格（¥30 / ¥100）。</summary>
        public bool ShowPrice = true;

        /// <summary>框底一道横线 + 左下「看过人数」、右下「直播时长」。</summary>
        public bool ShowStatusBar = true;

        /// <summary>True incognito: never read or send SESSDATA; use an anonymous connection with masked nicknames.</summary>
        public bool Incognito = true;

        /// <summary>标题自动用直播间标题；拿不到时退回 TitleText。</summary>
        public bool AutoTitle = true;

        /// <summary>昵称前显示粉丝牌和「主播」标记。</summary>
        public bool ShowMedal = true;

        // ---------- 外观 ----------

        public Color NameColor = new Color(0.604f, 0.82f, 1f, 1f);
        public Color TextColor = Color.white;
        /// <summary>礼物行里「送出 xxx ×N」这部分的颜色。</summary>
        public Color GiftColor = new Color(1f, 0.72f, 0.23f, 1f);

        // ---------- 标题----------

        public bool TitleEnabled;
        public string TitleText = "";
        public int TitleFontSize = 17;
        public Color TitleColor = Color.white;
        /// <summary>0 = 左对齐，1 = 居中。</summary>
        public int TitleAlign;
        /// <summary>标题下面画一条淡分隔线。</summary>
        public bool TitleDivider = true;

        // ---------- 入场动画----------

        /// <summary>0 = 无，1 = 淡入，2 = 上滑入，3 = 淡入 + 上滑。</summary>
        public int AnimMode = 3;
        /// <summary>动画时长（毫秒）。</summary>
        public int AnimMs = 140;

        // ---------- 录制 / 回放 ----------

        /// <summary>把弹幕一并录进 .hrplay（跟心率 / 时间同一个文件、同一条时间轴）。</summary>
        public bool RecordDanmaku;

        // ---------- 快捷键----------

        /// <summary>Legacy flag kept for settings compatibility. The hotkey is always active.</summary>
        public bool HotkeyEnabled = true;
        public bool HotkeyCtrl = true;
        public bool HotkeyShift;
        public bool HotkeyAlt;
        public string HotkeyKeyName = "F4";

        /// <summary>启动游戏时是否自动显示弹幕框。关掉只隐藏显示，连接、接收与录制照常。</summary>
        public bool AutoShowOnStart = true;

        // ---------- 网络行为 ----------

        /// <summary>断线后自动重连（5s → 10s → 30s → 60s 退避）。</summary>
        public bool AutoReconnect = true;
        /// <summary>隐藏时断开连接（省流量；关掉则一直连着，重新显示时立刻有内容）。</summary>
        public bool DisconnectWhenHidden;
    }

    /// <summary>一条直播消息。</summary>
    internal sealed class LiveMsg
    {
        internal const int KindDanmaku = 0;
        internal const int KindGift = 1;
        internal const int KindSuperChat = 2;

        public int Kind;
        /// <summary>录制 / 回放用的谱面时间（= Hr.CurrentMapTime，和心率同一条轴）。</summary>
        public float MapTime;
        /// <summary>到达时刻（Time.realtimeSinceStartup）。</summary>
        public float ArrivedAt;

        public long Uid;
        public string User = "";
        /// <summary>头像 URL。</summary>
        public string Face = "";
        public string Text = "";

        public string GiftName = "";
        public string GiftIcon = "";
        public int GiftNum = 1;
        public int GiftPrice;

        /// <summary>SC 的到期时刻（Unix 秒）。</summary>
        public long ScEnd;
        public string ScId = "";
        public Color ScColor = new Color(0.18f, 0.36f, 0.70f, 1f);
        /// <summary>SC 的价格等级（¥）。</summary>
        public int ScPrice;

        /// <summary>佩戴的粉丝牌名字（空 = 没戴）。</summary>
        public string MedalName = "";
        /// <summary>粉丝牌等级。</summary>
        public int MedalLevel;
        /// <summary>这条是不是主播本人发的。</summary>
        public bool IsOwner;

        /// <summary>折行后的高度（参考单位），由绘制层按当前宽度算好缓存。</summary>
        public float CachedH = -1f;
        /// <summary>算 CachedH 时用的宽度，宽度变了要重算。</summary>
        public float CachedW = -1f;
        /// <summary>这条消息里是否含中日韩字符（决定用系统中文字体那套样式）。</summary>
        public bool Cjk;

        internal void Invalidate()
        {
            CachedH = -1f;
            CachedW = -1f;
        }
    }

    /// <summary>B 站直播的 HTTP 接口层。</summary>
    internal static class LiveApi
    {
        internal const string Ua =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        /// <summary>wbi 的置换表。</summary>
        private static readonly byte[] WbiTab =
        {
            46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
            27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
            37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4,
            22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52,
        };

        /// <summary>一次连接的完整凭据。</summary>
        internal sealed class Credential
        {
            public string Buvid3 = "";
            public string Buvid4 = "";
            public string WbiKey = "";
            public string Session = "";
            /// <summary>登录用户的 uid（nav 的 data.mid）。</summary>
            public long Uid;
            /// <summary>最近一次 nav 返回的 code（诊断用：0=已登录，-101=未登录/凭证无效）。</summary>
            public int NavCode;
            public long FetchedAt;
        }

        // ---------------- HTTP ----------------

        private static string Get(string url, string referer, string cookie, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = Ua;
            req.Referer = referer ?? "https://live.bilibili.com/";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = false;
            req.KeepAlive = false;
            try
            {
                req.ServicePoint.Expect100Continue = false;
            }
            catch
            {
            }
            if (!string.IsNullOrEmpty(cookie))
            {
                try
                {
                    req.Headers[HttpRequestHeader.Cookie] = cookie;
                }
                catch
                {
                }
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            {
                if (s == null)
                {
                    return "";
                }
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    return r.ReadToEnd();
                }
            }
        }

        private static JObject GetJson(string url, string referer, string cookie)
        {
            string body = Get(url, referer, cookie, 12000);
            return string.IsNullOrEmpty(body) ? null : JObject.Parse(body);
        }

        /// <summary>申请 buvid 指纹 + wbi key。</summary>
        internal static Credential FetchCredential(string session)
        {
            Credential c = new Credential();
            c.Session = session ?? "";
            c.FetchedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            try
            {
                JObject d = GetJson("https://api.bilibili.com/x/frontend/finger/spi", "https://www.bilibili.com/", "");
                if (d != null && d["data"] != null)
                {
                    c.Buvid3 = (string)d["data"]["b_3"] ?? "";
                    c.Buvid4 = (string)d["data"]["b_4"] ?? "";
                }
            }
            catch (Exception e)
            {
                Live.LogNet("finger/spi", e);
            }

            try
            {
                string ck = BuildCookie(c.Session, c.Buvid3, c.Buvid4);
                JObject nav = TryNav(ck, c);
                long uid = UidOf(nav);
                if (uid <= 0 && !string.IsNullOrEmpty(c.Session) && c.Session.IndexOf('%') >= 0)
                {
                    string alt = SafeUnescape(c.Session);
                    if (alt != c.Session)
                    {
                        JObject nav2 = TryNav(BuildCookie(alt, c.Buvid3, c.Buvid4), null);
                        long uid2 = UidOf(nav2);
                        if (uid2 > 0)
                        {
                            nav = nav2;
                            uid = uid2;
                            c.Session = alt;
                        }
                    }
                }
                c.Uid = uid;
                if (nav != null && nav["data"] != null && nav["data"]["wbi_img"] != null)
                {
                    string img = KeyOf((string)nav["data"]["wbi_img"]["img_url"]);
                    string sub = KeyOf((string)nav["data"]["wbi_img"]["sub_url"]);
                    c.WbiKey = MixinKey(img + sub);
                }
                if (!string.IsNullOrEmpty(session) && uid <= 0)
                {
                    Live.Log("nav 带 SESSDATA 没拿到 uid（code=" + c.NavCode
                             + "，长度 " + session.Length + "），这个 cookie 无效或已过期");
                }
            }
            catch (Exception e)
            {
                Live.LogNet("nav(wbi)", e);
            }
            return c;
        }

        private static string BuildCookie(string session, string buvid3, string buvid4)
        {
            string ck = string.IsNullOrEmpty(session) ? "" : "SESSDATA=" + session;
            if (!string.IsNullOrEmpty(buvid3))
            {
                ck = (ck.Length > 0 ? ck + "; " : "") + "buvid3=" + buvid3
                     + (string.IsNullOrEmpty(buvid4) ? "" : "; buvid4=" + buvid4);
            }
            return ck;
        }

        /// <summary>请求 nav。</summary>
        private static JObject TryNav(string cookie, Credential record)
        {
            JObject nav = GetJson("https://api.bilibili.com/x/web-interface/nav", "https://www.bilibili.com/", cookie);
            if (record != null && nav != null)
            {
                try
                {
                    if (nav["code"] != null) record.NavCode = (int)nav["code"];
                }
                catch
                {
                }
            }
            return nav;
        }

        private static long UidOf(JObject nav)
        {
            if (nav == null || nav["data"] == null) return 0;
            try
            {
                JToken mid = nav["data"]["mid"];
                if (mid == null) return 0;
                long v;
                if (long.TryParse(mid.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                {
                    return v > 0 ? v : 0;
                }
            }
            catch
            {
            }
            return 0;
        }

        private static string SafeUnescape(string s)
        {
            try
            {
                return Uri.UnescapeDataString(s);
            }
            catch
            {
                return s;
            }
        }

        private static string KeyOf(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return "";
            }
            int slash = url.LastIndexOf('/');
            string name = slash >= 0 ? url.Substring(slash + 1) : url;
            int dot = name.IndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        private static string MixinKey(string full)
        {
            if (string.IsNullOrEmpty(full))
            {
                return "";
            }
            char[] key = new char[32];
            for (int i = 0; i < 32; i++)
            {
                int idx = WbiTab[i];
                key[i] = idx < full.Length ? full[idx] : '0';
            }
            return new string(key);
        }

        /// <summary>wbi 签名。</summary>
        internal static string Sign(Credential c, IDictionary<string, string> query)
        {
            long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, string> kv in query)
            {
                items.Add(new KeyValuePair<string, string>(kv.Key, Clean(kv.Value)));
            }
            items.Add(new KeyValuePair<string, string>("wts", ts.ToString(CultureInfo.InvariantCulture)));
            items.Sort(delegate (KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return string.CompareOrdinal(a.Key, b.Key);
            });
            StringBuilder q = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    q.Append('&');
                }
                q.Append(Uri.EscapeDataString(items[i].Key)).Append('=')
                 .Append(Uri.EscapeDataString(items[i].Value ?? ""));
            }
            string wRid = Md5Hex(q + (c.WbiKey ?? ""));
            q.Append("&w_rid=").Append(wRid);
            return q.ToString();
        }

        private static string Clean(string v)
        {
            if (string.IsNullOrEmpty(v))
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                char ch = v[i];
                if (ch == '!' || ch == '\'' || ch == '(' || ch == ')' || ch == '*')
                {
                    continue;
                }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string Md5Hex(string text)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                StringBuilder sb = new StringBuilder(32);
                for (int i = 0; i < h.Length; i++)
                {
                    sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        // ---------------- 业务接口 ----------------

        /// <summary>短号 → 真实房间号。</summary>
        internal static bool FetchRoomInfo(long roomId, out string title, out long startUnix, out long online, out long ownerUid)
        {
            title = "";
            startUnix = 0;
            online = 0;
            ownerUid = 0;
            if (roomId <= 0)
            {
                return false;
            }
            try
            {
                JObject d = GetJson(
                    "https://api.live.bilibili.com/room/v1/Room/get_info?room_id="
                    + roomId.ToString(CultureInfo.InvariantCulture),
                    "https://live.bilibili.com/", "");
                if (d == null || d["data"] == null)
                {
                    return false;
                }
                JObject data = d["data"] as JObject;
                if (data == null)
                {
                    return false;
                }
                title = (string)data["title"] ?? "";
                long n;
                if (long.TryParse((data["online"] ?? "0").ToString(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out n))
                {
                    online = n > 0 ? n : 0;
                }
                startUnix = ParseBeijingTime((string)data["live_time"]);
                long ou;
                if (long.TryParse((data["uid"] ?? "0").ToString(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out ou))
                {
                    ownerUid = ou > 0 ? ou : 0;
                }
                return true;
            }
            catch (Exception e)
            {
                Live.LogNet("Room/get_info", e);
            }
            return false;
        }

        /// <summary>B 站返回的开播时间是北京时间字符串（yyyy-MM-dd HH:mm:ss），不是 UTC。</summary>
        private static long ParseBeijingTime(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return 0;
            }
            DateTime dt;
            if (!DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out dt))
            {
                return 0;
            }
            return new DateTimeOffset(dt, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        }

        internal static long RealRoomId(string roomId, out int liveStatus, out string error)
        {
            liveStatus = 0;
            error = "";
            long input;
            if (!long.TryParse((roomId ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out input)
                || input <= 0)
            {
                error = Main.Tr("Room id must be a number", "房间号得是数字");
                return 0;
            }
            try
            {
                JObject d = GetJson("https://api.live.bilibili.com/room/v1/Room/room_init?id="
                                    + input.ToString(CultureInfo.InvariantCulture),
                    "https://live.bilibili.com/", "");
                if (d == null)
                {
                    error = "empty response";
                    return 0;
                }
                int code = d["code"] != null ? (int)d["code"] : -1;
                if (code != 0)
                {
                    error = "code " + code;
                    return 0;
                }
                long real = d["data"]["room_id"] != null ? (long)d["data"]["room_id"] : 0;
                liveStatus = d["data"]["live_status"] != null ? (int)d["data"]["live_status"] : 0;
                return real;
            }
            catch (Exception e)
            {
                error = e.Message;
                return 0;
            }
        }

        /// <summary>拿 token + host。</summary>
        internal static bool FetchDanmuInfo(Credential c, long realRoom, out string token,
            out List<string> hosts, out string error)
        {
            token = "";
            hosts = new List<string>();
            error = "";
            try
            {
                string ck = "";
                if (!string.IsNullOrEmpty(c.Buvid3))
                {
                    ck = "buvid3=" + c.Buvid3;
                }
                if (!string.IsNullOrEmpty(c.Buvid4))
                {
                    ck = (ck.Length > 0 ? ck + "; " : "") + "buvid4=" + c.Buvid4;
                }
                if (!string.IsNullOrEmpty(c.Session))
                {
                    ck = (ck.Length > 0 ? ck + "; " : "") + "SESSDATA=" + c.Session;
                }
                Dictionary<string, string> q = new Dictionary<string, string>();
                q["id"] = realRoom.ToString(CultureInfo.InvariantCulture);
                q["type"] = "0";
                string url = "https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?"
                             + Sign(c, q);
                JObject d = GetJson(url, "https://live.bilibili.com/", ck);
                if (d == null)
                {
                    error = "empty response";
                    return false;
                }
                int code = d["code"] != null ? (int)d["code"] : -1;
                if (code != 0)
                {
                    if (code == -352)
                    {
                        error = Main.Tr("blocked by Bilibili (-352, signature rejected)",
                            "被 B 站风控拦了（-352，签名未通过）");
                    }
                    else if (code == -101)
                    {
                        error = Main.Tr("not logged in (-101)", "未登录（-101）");
                    }
                    else
                    {
                        error = "code " + code + " " + (string)d["message"];
                    }
                    return false;
                }
                token = (string)d["data"]["token"] ?? "";
                JArray hs = d["data"]["host_list"] as JArray;
                if (hs != null)
                {
                    for (int i = 0; i < hs.Count; i++)
                    {
                        string host = (string)hs[i]["host"];
                        if (!string.IsNullOrEmpty(host) && !hosts.Contains(host))
                        {
                            hosts.Add(host);
                        }
                    }
                }
                if (string.IsNullOrEmpty(token) || hosts.Count == 0)
                {
                    error = Main.Tr("no token / host in the response", "响应里没有 token 或 host");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }

    /// <summary>极简 protobuf 读取器。</summary>
    internal struct PbField
    {
        public int Num;
        public int Wire;
        public ulong Varint;
        public int Offset;
        public int Length;
    }

    internal static class LivePb
    {
        internal static bool ReadVarint(byte[] b, ref int i, int end, out ulong v)
        {
            v = 0;
            int shift = 0;
            while (i < end && shift < 64)
            {
                byte x = b[i++];
                v |= (ulong)(x & 0x7f) << shift;
                if ((x & 0x80) == 0)
                {
                    return true;
                }
                shift += 7;
            }
            return false;
        }

        /// <summary>把 [off, off+len) 解析成字段列表。</summary>
        internal static List<PbField> Parse(byte[] b, int off, int len)
        {
            List<PbField> list = new List<PbField>();
            int i = off;
            int end = off + len;
            while (i < end)
            {
                int start = i;
                ulong key;
                if (!ReadVarint(b, ref i, end, out key))
                {
                    break;
                }
                int num = (int)(key >> 3);
                int wire = (int)(key & 7);
                PbField f = new PbField();
                f.Num = num;
                f.Wire = wire;
                if (wire == 0)
                {
                    if (!ReadVarint(b, ref i, end, out f.Varint))
                    {
                        break;
                    }
                }
                else if (wire == 2)
                {
                    ulong ln;
                    if (!ReadVarint(b, ref i, end, out ln) || ln > (ulong)(end - i))
                    {
                        break;
                    }
                    f.Offset = i;
                    f.Length = (int)ln;
                    i += (int)ln;
                }
                else if (wire == 5)
                {
                    f.Offset = i;
                    f.Length = 4;
                    i += 4;
                }
                else if (wire == 1)
                {
                    f.Offset = i;
                    f.Length = 8;
                    i += 8;
                }
                else
                {
                    break;
                }
                if (i > end)
                {
                    break;
                }
                list.Add(f);
                if (i <= start)
                {
                    break;
                }
            }
            return list;
        }

        internal static PbField Find(List<PbField> list, int num)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Num == num)
                {
                    return list[i];
                }
            }
            return new PbField { Num = -1 };
        }

        internal static string Str(byte[] b, PbField f)
        {
            if (f.Num < 0 || f.Wire != 2 || f.Length <= 0)
            {
                return "";
            }
            try
            {
                return Encoding.UTF8.GetString(b, f.Offset, f.Length);
            }
            catch
            {
                return "";
            }
        }

        internal static long Int(byte[] b, PbField f)
        {
            if (f.Num < 0)
            {
                return 0;
            }
            if (f.Wire == 0)
            {
                return (long)f.Varint;
            }
            return 0;
        }

        internal static List<PbField> Sub(byte[] b, PbField f)
        {
            if (f.Num < 0 || f.Wire != 2 || f.Length <= 0)
            {
                return new List<PbField>();
            }
            return Parse(b, f.Offset, f.Length);
        }

        /// <summary>按路径取值，例如 Path(pb, 10, 35, 1) = 第 10 层的第 35 层里的第 1 个字段。</summary>
        internal static string PathStr(byte[] b, List<PbField> root, params int[] path)
        {
            List<PbField> cur = root;
            for (int i = 0; i < path.Length; i++)
            {
                PbField f = Find(cur, path[i]);
                if (f.Num < 0)
                {
                    return "";
                }
                if (i == path.Length - 1)
                {
                    return Str(b, f);
                }
                cur = Sub(b, f);
            }
            return "";
        }

        internal static long PathInt(byte[] b, List<PbField> root, params int[] path)
        {
            List<PbField> cur = root;
            for (int i = 0; i < path.Length; i++)
            {
                PbField f = Find(cur, path[i]);
                if (f.Num < 0)
                {
                    return 0;
                }
                if (i == path.Length - 1)
                {
                    return Int(b, f);
                }
                cur = Sub(b, f);
            }
            return 0;
        }
    }

    /// <summary>手写的最小 WebSocket 客户端。</summary>
    internal sealed class LiveSocket
    {
        private Socket _sock;
        private byte[] _buf = new byte[8192];
        private int _bufLen;
        private volatile bool _closed;

        internal bool Closed
        {
            get { return _closed; }
        }

        /// <summary>掩码用。</summary>
        private static readonly System.Random Rnd = new System.Random();

        /// <summary>连上并完成 HTTP Upgrade。</summary>
        internal void Connect(string host, int port, int timeoutMs)
        {
            _closed = false;
            _bufLen = 0;
            IPAddress[] addrs = Dns.GetHostAddresses(host);
            if (addrs == null || addrs.Length == 0)
            {
                throw new IOException("DNS 解析失败: " + host);
            }
            Exception last = null;
            for (int i = 0; i < addrs.Length; i++)
            {
                Socket s = null;
                try
                {
                    s = new Socket(addrs[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    s.NoDelay = true;
                    s.ReceiveTimeout = timeoutMs;
                    s.SendTimeout = timeoutMs;
                    s.Connect(addrs[i], port);
                    _sock = s;
                    break;
                }
                catch (Exception e)
                {
                    last = e;
                    try
                    {
                        if (s != null) s.Close();
                    }
                    catch
                    {
                    }
                }
            }
            if (_sock == null)
            {
                throw last ?? new IOException("无法连接到 " + host + ":" + port);
            }

            string key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
            StringBuilder sb = new StringBuilder();
            sb.Append("GET /sub HTTP/1.1\r\n");
            sb.Append("Host: ").Append(host).Append(':').Append(port).Append("\r\n");
            sb.Append("Upgrade: websocket\r\n");
            sb.Append("Connection: Upgrade\r\n");
            sb.Append("Sec-WebSocket-Key: ").Append(key).Append("\r\n");
            sb.Append("Sec-WebSocket-Version: 13\r\n");
            sb.Append("User-Agent: ").Append(LiveApi.Ua).Append("\r\n");
            sb.Append("Origin: https://live.bilibili.com\r\n");
            string cookie = Live.CurrentTransportCookie();
            if (!string.IsNullOrEmpty(cookie))
            {
                sb.Append("Cookie: ").Append(cookie).Append("\r\n");
            }
            sb.Append("\r\n");
            byte[] req = Encoding.ASCII.GetBytes(sb.ToString());
            _sock.Send(req);

            int headerEnd = -1;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (headerEnd < 0)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new IOException("握手超时");
                }
                if (!Fill(500))
                {
                    throw new IOException("握手时连接被关闭");
                }
                headerEnd = IndexOfHeaderEnd();
            }
            string head = Encoding.ASCII.GetString(_buf, 0, headerEnd);
            int status = ParseStatus(head);
            if (status != 101)
            {
                throw new IOException("握手失败 HTTP " + status);
            }
            Consume(headerEnd + 4);
        }

        private int ParseStatus(string head)
        {
            int sp = head.IndexOf(' ');
            if (sp < 0)
            {
                return 0;
            }
            int sp2 = head.IndexOf(' ', sp + 1);
            string code = sp2 > sp ? head.Substring(sp + 1, sp2 - sp - 1) : head.Substring(sp + 1);
            int v;
            return int.TryParse(code, out v) ? v : 0;
        }

        private int IndexOfHeaderEnd()
        {
            for (int i = 0; i + 3 < _bufLen; i++)
            {
                if (_buf[i] == 13 && _buf[i + 1] == 10 && _buf[i + 2] == 13 && _buf[i + 3] == 10)
                {
                    return i;
                }
            }
            return -1;
        }

        private void Consume(int n)
        {
            if (n <= 0)
            {
                return;
            }
            if (n >= _bufLen)
            {
                _bufLen = 0;
                return;
            }
            Buffer.BlockCopy(_buf, n, _buf, 0, _bufLen - n);
            _bufLen -= n;
        }

        /// <summary>等最多 <paramref name="ms"/> 毫秒，确保缓冲区里有新数据。</summary>
        private bool Fill(int ms)
        {
            if (_bufLen >= _buf.Length)
            {
                byte[] bigger = new byte[_buf.Length * 2];
                Buffer.BlockCopy(_buf, 0, bigger, 0, _bufLen);
                _buf = bigger;
            }
            if (_sock == null || _closed)
            {
                return false;
            }
            try
            {
                if (!_sock.Poll(ms * 1000, SelectMode.SelectRead))
                {
                    return false;
                }
                int n = _sock.Receive(_buf, _bufLen, _buf.Length - _bufLen, SocketFlags.None);
                if (n <= 0)
                {
                    _closed = true;
                    return false;
                }
                _bufLen += n;
                return true;
            }
            catch (SocketException)
            {
                _closed = true;
                return false;
            }
            catch (ObjectDisposedException)
            {
                _closed = true;
                return false;
            }
        }

        private bool Need(int n, int waitMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(waitMs);
            while (_bufLen < n)
            {
                int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0)
                {
                    return false;
                }
                if (!Fill(Math.Min(left, 500)))
                {
                    if (_closed)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>发一个二进制帧。</summary>
        internal void SendBinary(byte[] payload, int len)
        {
            if (_sock == null || _closed)
            {
                throw new IOException("socket 已关闭");
            }
            int total = len;
            byte[] frame;
            int headLen;
            if (total < 126)
            {
                frame = new byte[2 + 4 + total];
                frame[0] = 0x82;
                frame[1] = (byte)(0x80 | total);
                headLen = 2;
            }
            else if (total < 65536)
            {
                frame = new byte[4 + 4 + total];
                frame[0] = 0x82;
                frame[1] = 0x80 | 126;
                frame[2] = (byte)(total >> 8);
                frame[3] = (byte)(total & 0xff);
                headLen = 4;
            }
            else
            {
                frame = new byte[10 + 4 + total];
                frame[0] = 0x82;
                frame[1] = 0x80 | 127;
                long v = total;
                for (int i = 0; i < 8; i++)
                {
                    frame[2 + i] = (byte)(v >> (56 - i * 8));
                }
                headLen = 10;
            }
            byte[] mask = new byte[4];
            Rnd.NextBytes(mask);
            frame[headLen] = mask[0];
            frame[headLen + 1] = mask[1];
            frame[headLen + 2] = mask[2];
            frame[headLen + 3] = mask[3];
            for (int i = 0; i < total; i++)
            {
                frame[headLen + 4 + i] = (byte)(payload[i] ^ mask[i & 3]);
            }
            _sock.Send(frame);
        }

        /// <summary>读一个完整帧。</summary>
        internal bool ReadFrame(out int opcode, out byte[] payload, int waitMs)
        {
            opcode = 0;
            payload = null;
            if (!Need(2, waitMs))
            {
                return false;
            }
            int b0 = _buf[0];
            int b1 = _buf[1];
            bool fin = (b0 & 0x80) != 0;
            opcode = b0 & 0x0f;
            bool masked = (b1 & 0x80) != 0;
            long len = b1 & 0x7f;
            int pos = 2;
            if (len == 126)
            {
                if (!Need(4, waitMs)) return false;
                len = (_buf[2] << 8) | _buf[3];
                pos = 4;
            }
            else if (len == 127)
            {
                if (!Need(10, waitMs)) return false;
                len = 0;
                for (int i = 0; i < 8; i++)
                {
                    len = (len << 8) | _buf[2 + i];
                }
                pos = 10;
            }
            byte[] mask = null;
            if (masked)
            {
                if (!Need(pos + 4, waitMs)) return false;
                mask = new byte[4];
                Buffer.BlockCopy(_buf, pos, mask, 0, 4);
                pos += 4;
            }
            if (len > 8 * 1024 * 1024)
            {
                _closed = true;
                return false;
            }
            if (!Need(pos + (int)len, waitMs))
            {
                return false;
            }
            payload = new byte[len];
            Buffer.BlockCopy(_buf, pos, payload, 0, (int)len);
            if (mask != null)
            {
                for (int i = 0; i < payload.Length; i++)
                {
                    payload[i] ^= mask[i & 3];
                }
            }
            Consume(pos + (int)len);
            if (!fin)
            {
                payload = null;
            }
            return true;
        }

        internal void Close()
        {
            _closed = true;
            try
            {
                if (_sock != null)
                {
                    _sock.Close();
                }
            }
            catch
            {
            }
            _sock = null;
        }
    }

    /// <summary>连接状态。</summary>
    internal enum LiveState
    {
        Off = 0,
        Connecting = 1,
        Live = 2,
        Retrying = 3,
        Failed = 4
    }

    /// <summary>直播弹幕框。</summary>
    internal static class Live
    {

        private static UnityModManager.ModEntry _entry;

        internal static LiveSettings S
        {
            get
            {
                if (Main.Conf == null)
                {
                    return null;
                }
                if (Main.Conf.Live == null)
                {
                    Main.Conf.Live = new LiveSettings();
                }
                return Main.Conf.Live;
            }
        }

        internal static void Init(UnityModManager.ModEntry entry)
        {
            _entry = entry;
            // 只设置显示状态，不影响连接与录制。
            _hotkeyHidden = S != null && !S.AutoShowOnStart;
            if (_hotkeyHidden)
            {
                Log("box starts hidden (AutoShowOnStart=false); danmaku is still received and recorded");
            }
        }

        internal static void Log(string msg)
        {
            if (!Main.DetailedLogEnabled) return;
            try
            {
                if (_entry != null) _entry.Logger.Log("InfoHud 直播: " + msg);
            }
            catch
            {
            }
        }

        internal static void LogNet(string where, Exception e)
        {
            if (!Main.DetailedLogEnabled) return;
            try
            {
                if (_entry != null && e != null)
                {
                    _entry.Logger.Log("InfoHud 直播(" + where + "): " + e.GetType().Name + " " + e.Message);
                }
            }
            catch
            {
            }
        }


        private sealed class WorkerParams
        {
            public string RoomId = "";
            public string Session = "";
            public bool AutoReconnect;

            /// <summary>**每个 worker 自己的**停止标志。</summary>
            public volatile bool Stop;
        }

        private static Thread _thread;

        /// <summary>当前在跑的 worker（Stop 靠它给旧线程下停工令）。</summary>
        private static WorkerParams _worker;

        /// <summary>当前那条连接。</summary>
        private static volatile LiveSocket _activeSock;
        private static volatile string _threadCookie = "";
        private static readonly object _stateLock = new object();
        private static LiveState _state = LiveState.Off;
        private static string _stateDetail = "";
        private static int _recvMsgs;
        private static int _fullNameMsgs;
        private static long _realRoom;
        private static int _liveStatus;
        /// <summary>「看过」人数，来自 WATCHED_CHANGE 的 data.num。</summary>
        private static long _watched;
        /// <summary>开播时间（Unix 秒），来自 getInfoByRoom 的 room_info.live_start_time；0 = 未知。</summary>
        private static long _liveStart;
        /// <summary>连上的那一刻（Unix 秒）。</summary>
        private static long _connectedAt;
        /// <summary>直播间标题（来自 room/v1/Room/get_info）。</summary>
        private static string _roomTitle = "";
        /// <summary>主播本人的 uid（房间拥有者）。</summary>
        private static long _ownerUid;
        /// <summary>实时在线人数（room_info.online），由定时轮询刷新； 拿不到时状态栏退回 WATCHED_CHANGE 的「看过」累计数。</summary>
        private static long _onlineNow;
        private static float _nextInfoPoll;

        private static bool IsOwnerUid(long uid)
        {
            if (uid <= 0)
            {
                return false;
            }
            lock (_stateLock)
            {
                return _ownerUid > 0 && uid == _ownerUid;
            }
        }

        /// <summary>每 30 秒拉一次 room 信息。</summary>
        private static void PollRoomInfo()
        {
            if (S == null || !S.Enabled)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (now < _nextInfoPoll)
            {
                return;
            }
            _nextInfoPoll = now + 30f;
            long real;
            lock (_stateLock)
            {
                real = _realRoom;
            }
            if (real <= 0)
            {
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    string title;
                    long start;
                    long online;
                    long owner;
                    if (LiveApi.FetchRoomInfo(real, out title, out start, out online, out owner))
                    {
                        lock (_stateLock)
                        {
                            if (!string.IsNullOrEmpty(title))
                            {
                                _roomTitle = title;
                            }
                            if (start > 0)
                            {
                                _liveStart = start;
                            }
                            _onlineNow = online;
                            if (owner > 0)
                            {
                                _ownerUid = owner;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    LogNet("poll room", e);
                }
            });
        }

        internal static string CurrentTransportCookie()
        {
            return _threadCookie;
        }

        private static void SetState(LiveState st, string detail)
        {
            lock (_stateLock)
            {
                _state = st;
                _stateDetail = detail ?? "";
                if (st == LiveState.Failed)
                {
                    _lastError = detail ?? "";
                }
                else if (st == LiveState.Live)
                {
                    _lastError = "";
                }
            }
        }

        private static string _lastError = "";

        internal static string LastError
        {
            get
            {
                lock (_stateLock) return _lastError ?? "";
            }
        }

        /// <summary>同一条错误只记一次日志 —— 断线重连每 5~60 秒一轮，原样打会把日志刷满。</summary>
        private static string _lastLoggedError = "";

        private static void LogErrorOnce(string text)
        {
            if (string.IsNullOrEmpty(text) || text == _lastLoggedError)
            {
                return;
            }
            _lastLoggedError = text;
            Log(text);
        }

        internal static LiveState State
        {
            get
            {
                lock (_stateLock) return _state;
            }
        }

        internal static string StateDetail
        {
            get
            {
                lock (_stateLock) return _stateDetail;
            }
        }

        /// <summary>连接信息快照（设置页 / 连接测试用）。</summary>
        internal static void Snapshot(out int msgs, out int fullNames, out long realRoom, out int liveStatus)
        {
            lock (_stateLock)
            {
                msgs = _recvMsgs;
                fullNames = _fullNameMsgs;
                realRoom = _realRoom;
                liveStatus = _liveStatus;
            }
        }

        /// <summary>主线程：热键按下时切显示。</summary>
        internal static bool HotkeyHidden
        {
            get { return _hotkeyHidden; }
        }

        private static bool _hotkeyHidden;


        private static readonly object _inboxLock = new object();
        private static readonly Queue<LiveMsg> _inbox = new Queue<LiveMsg>();

        /// <summary>当前显示的消息（弹幕 + 礼物混排，从旧到新）。</summary>
        private static readonly List<LiveMsg> _msgs = new List<LiveMsg>();

        /// <summary>置顶的醒目留言（按到期时间清理）。</summary>
        private static readonly List<LiveMsg> _scs = new List<LiveMsg>();

        private static float _animT = 1f;
        private static float _animSpan;

        private static void Enqueue(LiveMsg m)
        {
            if (m == null)
            {
                return;
            }
            lock (_inboxLock)
            {
                if (_inbox.Count > 400)
                {
                    _inbox.Dequeue();
                }
                _inbox.Enqueue(m);
            }
        }


        /// <summary>配置或房间号变了之后调用：先停再起（幂等）。</summary>
        internal static void Restart()
        {
            Stop();
            if (S == null || !S.Enabled)
            {
                return;
            }
            string room = (S.RoomId ?? "").Trim();
            if (room.Length == 0)
            {
                SetState(LiveState.Off, Main.Tr("no room id", "没填房间号"));
                return;
            }
            WorkerParams p = new WorkerParams();
            p.RoomId = room;
            p.Session = S.Incognito ? "" : LoadSession();
            p.AutoReconnect = S.AutoReconnect;
            _threadCookie = "";
            if (!string.IsNullOrEmpty(p.Session))
            {
                Log("SESSDATA 已读取：长度 " + p.Session.Length + "（房间 " + p.RoomId + "）");
            }
            else
            {
                Log("未读到 SESSDATA，使用匿名连接（昵称会打码）");
            }
            _worker = p;
            _thread = new Thread(delegate ()
            {
                try
                {
                    Worker(p);
                }
                catch (Exception e)
                {
                    LogNet("worker-exit", e);
                }
            });
            _thread.IsBackground = true;
            _thread.Name = "InfoHudLive";
            _thread.Start();
        }

        internal static void Stop()
        {
            WorkerParams w = _worker;
            _worker = null;
            if (w != null)
            {
                w.Stop = true;
            }
            LiveSocket s = _activeSock;
            _activeSock = null;
            if (s != null)
            {
                try
                {
                    s.Close();
                }
                catch
                {
                }
            }
            Thread t = _thread;
            _thread = null;
            if (t != null)
            {
                try
                {
                    if (!t.Join(2000))
                    {
                        Log("worker 未在 2 秒内退出（旧线程会自行结束，不影响新连接）");
                    }
                }
                catch
                {
                }
            }
            SetState(LiveState.Off, "");
        }

        private static void Worker(WorkerParams p)
        {
            int backoff = 5;
            while (!p.Stop)
            {
                LiveSocket sock = null;
                try
                {
                    SetState(LiveState.Connecting, "step 1/4 credential");
                    LiveApi.Credential cred = LiveApi.FetchCredential(p.Session);
                    if (p.Stop) break;
                    if (!string.IsNullOrEmpty(p.Session) && cred.Uid <= 0)
                    {
                        LogErrorOnce("SESSDATA 无效或已过期（nav 没返回 mid），改用匿名连接");
                        cred = LiveApi.FetchCredential("");
                        if (p.Stop) break;
                    }
                    if (string.IsNullOrEmpty(cred.WbiKey))
                    {
                        throw new IOException("wbi key 拿不到（nav 接口没返回 wbi_img）");
                    }

                    SetState(LiveState.Connecting, "step 2/4 room");
                    int liveStatus;
                    string err;
                    long real = LiveApi.RealRoomId(p.RoomId, out liveStatus, out err);
                    if (real <= 0)
                    {
                        SetState(LiveState.Failed, err);
                        LogErrorOnce("房间号解析失败（房间 " + p.RoomId + "）: " + err);
                        if (!p.AutoReconnect) break;
                        goto retry;
                    }
                    if (p.Stop) break;

                    SetState(LiveState.Connecting, "step 3/4 token");
                    string token;
                    List<string> hosts;
                    bool gotToken = LiveApi.FetchDanmuInfo(cred, real, out token, out hosts, out err);
                    if (!gotToken && !string.IsNullOrEmpty(p.Session))
                    {
                        LogErrorOnce("带 SESSDATA 取 token 失败（" + err + "），自动改用匿名重试");
                        cred = LiveApi.FetchCredential("");
                        gotToken = LiveApi.FetchDanmuInfo(cred, real, out token, out hosts, out err);
                    }
                    if (!gotToken)
                    {
                        SetState(LiveState.Failed, err);
                        LogErrorOnce("取 token 失败（房间 " + p.RoomId + (string.IsNullOrEmpty(p.Session) ? "，未配置 SESSDATA" : "，已带 SESSDATA") + "）: " + err);
                        goto retry;
                    }
                    if (p.Stop) break;

                    _threadCookie = string.IsNullOrEmpty(cred.Buvid3) ? "" : "buvid3=" + cred.Buvid3;

                    SetState(LiveState.Connecting, "step 4/4 websocket");
                    sock = new LiveSocket();
                    string used = "";
                    Exception lastEx = null;
                    for (int i = 0; i < hosts.Count && i < 3; i++)
                    {
                        try
                        {
                            sock = new LiveSocket();
                            sock.Connect(hosts[i], 2244, 8000);
                            used = hosts[i];
                            lastEx = null;
                            break;
                        }
                        catch (Exception e)
                        {
                            lastEx = e;
                            try
                            {
                                sock.Close();
                            }
                            catch
                            {
                            }
                            if (p.Stop) break;
                        }
                    }
                    if (lastEx != null)
                    {
                        throw lastEx;
                    }
                    _activeSock = sock;

                    string auth = "{\"uid\":" + cred.Uid.ToString(CultureInfo.InvariantCulture)
                                  + ",\"roomid\":" + real.ToString(CultureInfo.InvariantCulture)
                                  + ",\"protover\":2,\"platform\":\"web\",\"type\":2"
                                  + ",\"key\":\"" + token + "\""
                                  + (string.IsNullOrEmpty(cred.Buvid3) ? "" : ",\"buvid\":\"" + cred.Buvid3 + "\"")
                                  + "}";
                    byte[] authBody = Encoding.UTF8.GetBytes(auth);
                    sock.SendBinary(Pack(7, authBody), 16 + authBody.Length);

                    lock (_stateLock)
                    {
                        _realRoom = real;
                        _liveStatus = liveStatus;
                        _recvMsgs = 0;
                        _fullNameMsgs = 0;
                        _connectedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    }
                    string roomTitle;
                    long startUnix;
                    long online;
                    long ownerUid;
                    if (LiveApi.FetchRoomInfo(real, out roomTitle, out startUnix, out online, out ownerUid))
                    {
                        lock (_stateLock)
                        {
                            if (!string.IsNullOrEmpty(roomTitle))
                            {
                                _roomTitle = roomTitle;
                            }
                            if (startUnix > 0)
                            {
                                _liveStart = startUnix;
                            }
                            if (online > 0 && _watched <= 0)
                            {
                                _watched = online;
                            }
                            if (ownerUid > 0)
                            {
                                _ownerUid = ownerUid;
                            }
                        }
                        Log("直播间: " + roomTitle + "  在线 " + online
                            + "  开播 " + (startUnix > 0
                                ? DateTimeOffset.FromUnixTimeSeconds(startUnix).ToOffset(TimeSpan.FromHours(8)).ToString("MM-dd HH:mm")
                                : "未知"));
                        if (ownerUid > 0 && cred.Uid > 0 && cred.Uid != ownerUid)
                        {
                            Log("注意：当前登录账号与房间主播不是同一个，你自己的弹幕不会带「主播」标记"
                                + "（用小号登录时是正常的）");
                        }
                    }
                    backoff = 5;
                    SetState(LiveState.Live, used + "  room " + real);
                    Log("已连接 " + used + ":2244  真实房间 " + real + "  live_status=" + liveStatus
                        + (cred.Uid > 0 ? "  (SESSDATA 生效)" : "  (匿名，昵称会打码)"));

                    ReadLoop(sock, real, p);
                }
                catch (Exception e)
                {
                    LogNet("connect", e);
                    SetState(LiveState.Failed, e.Message);
                }
                finally
                {
                    if (sock != null)
                    {
                        if (ReferenceEquals(_activeSock, sock))
                        {
                            _activeSock = null;
                        }
                        sock.Close();
                    }
                }

            retry:
                if (p.Stop || !p.AutoReconnect)
                {
                    break;
                }
                SetState(LiveState.Retrying, backoff.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < backoff * 10 && !p.Stop; i++)
                {
                    Thread.Sleep(100);
                }
                backoff = Math.Min(backoff * 2, 60);
            }
            if (p.Stop)
            {
                SetState(LiveState.Off, "");
            }
        }

        private static void ReadLoop(LiveSocket sock, long real, WorkerParams p)
        {
            DateTime lastHb = DateTime.UtcNow;
            DateTime lastRecv = DateTime.UtcNow;
            while (!p.Stop)
            {
                int op;
                byte[] payload;
                bool got = sock.ReadFrame(out op, out payload, 800);
                if (!got)
                {
                    if (sock.Closed)
                    {
                        throw new IOException("连接被服务端关闭");
                    }
                    if ((DateTime.UtcNow - lastHb).TotalSeconds >= 30)
                    {
                        lastHb = DateTime.UtcNow;
                        sock.SendBinary(Pack(2, new byte[0]), 16);
                    }
                    if ((DateTime.UtcNow - lastRecv).TotalSeconds >= 90)
                    {
                        throw new IOException("90 秒没有收到任何数据");
                    }
                    continue;
                }
                lastRecv = DateTime.UtcNow;
                if (op == 0x8)
                {
                    throw new IOException("服务端发了 close 帧");
                }
                if (op == 0x9 || op == 0xA)
                {
                    continue;
                }
                if (payload == null)
                {
                    continue;
                }
                ParsePacket(payload, payload.Length, 0);
            }
        }

        private static byte[] Pack(int op, byte[] body)
        {
            int len = 16 + (body != null ? body.Length : 0);
            byte[] b = new byte[len];
            b[0] = (byte)(len >> 24);
            b[1] = (byte)(len >> 16);
            b[2] = (byte)(len >> 8);
            b[3] = (byte)len;
            b[4] = 0;
            b[5] = 16;
            b[6] = 0;
            b[7] = 1;
            b[8] = (byte)(op >> 24);
            b[9] = (byte)(op >> 16);
            b[10] = (byte)(op >> 8);
            b[11] = (byte)op;
            b[12] = 0;
            b[13] = 0;
            b[14] = 0;
            b[15] = 1;
            if (body != null && body.Length > 0)
            {
                Buffer.BlockCopy(body, 0, b, 16, body.Length);
            }
            return b;
        }

        private static int BeInt32(byte[] b, int i)
        {
            return (int)(((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3]);
        }

        private static int BeUInt16(byte[] b, int i)
        {
            return (b[i] << 8) | b[i + 1];
        }

        /// <summary>拆 B 站的数据包。</summary>
        private static void ParsePacket(byte[] b, int len, int depth)
        {
            if (b == null || depth > 4)
            {
                return;
            }
            int i = 0;
            while (i + 16 <= len)
            {
                int plen = BeInt32(b, i);
                int hlen = BeUInt16(b, i + 4);
                int ver = BeUInt16(b, i + 6);
                int op = BeInt32(b, i + 8);
                if (plen < 16 || hlen < 16 || i + plen > len)
                {
                    break;
                }
                int bodyOff = i + hlen;
                int bodyLen = plen - hlen;
                if (ver == 2)
                {
                    byte[] inf = Inflate(b, bodyOff, bodyLen);
                    if (inf != null)
                    {
                        ParsePacket(inf, inf.Length, depth + 1);
                    }
                }
                else if (ver == 0 || ver == 1)
                {
                    if (op == 5)
                    {
                        string json = Encoding.UTF8.GetString(b, bodyOff, bodyLen);
                        HandleJson(json);
                    }
                    else if (op == 8)
                    {
                        SetState(LiveState.Live, StateDetail);
                    }
                    else if (op == 3)
                    {
                    }
                }
                i += plen;
            }
        }

        private static byte[] Inflate(byte[] b, int off, int len)
        {
            if (len <= 2)
            {
                return null;
            }
            try
            {
                using (MemoryStream ms = new MemoryStream(b, off + 2, len - 2))
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (MemoryStream outMs = new MemoryStream())
                {
                    byte[] chunk = new byte[16384];
                    int n;
                    while ((n = ds.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        outMs.Write(chunk, 0, n);
                    }
                    return outMs.ToArray();
                }
            }
            catch (Exception e)
            {
                LogNet("inflate", e);
                return null;
            }
        }


        private const int KindScDelete = 99;

        private static void HandleJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return;
            }
            JObject j;
            try
            {
                j = JObject.Parse(json);
            }
            catch
            {
                return;
            }
            string cmd = (string)j["cmd"] ?? "";
            int colon = cmd.IndexOf(':');
            string head = colon > 0 ? cmd.Substring(0, colon) : cmd;

            if (head == "DANMU_MSG")
            {
                HandleDanmaku(j);
            }
            else if (head == "SEND_GIFT_V2")
            {
                HandleGiftV2(j);
            }
            else if (head == "WATCHED_CHANGE")
            {
                JObject wd = j["data"] as JObject;
                long n = Lng(wd != null ? wd["num"] : null);
                if (n > 0)
                {
                    lock (_stateLock)
                    {
                        _watched = n;
                    }
                }
            }
            else if (head == "SEND_GIFT")
            {
                HandleGiftJson(j);
            }
            else if (head == "SUPER_CHAT_MESSAGE")
            {
                HandleSuperChat(j);
            }
            else if (head == "SUPER_CHAT_MESSAGE_DELETE")
            {
                HandleScDelete(j);
            }
        }

        private static string Str(JToken t)
        {
            try
            {
                return t == null ? "" : (t.Type == JTokenType.String ? (string)t : t.ToString());
            }
            catch
            {
                return "";
            }
        }

        private static long Lng(JToken t)
        {
            try
            {
                if (t == null) return 0;
                long v;
                return long.TryParse(t.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static void HandleDanmaku(JObject j)
        {
            JArray info = j["info"] as JArray;
            if (info == null || info.Count < 3)
            {
                return;
            }
            string text = Str(info[1]);
            if (text.Length == 0)
            {
                return;
            }
            JArray user = info[2] as JArray;
            long uid = user != null && user.Count > 0 ? Lng(user[0]) : 0;
            string name = user != null && user.Count > 1 ? Str(user[1]) : "";

            LiveMsg m = new LiveMsg();
            m.Kind = LiveMsg.KindDanmaku;
            m.Uid = uid;
            m.User = name;
            m.Text = text;
            JArray medal = info.Count > 3 ? info[3] as JArray : null;
            if (medal != null && medal.Count > 1)
            {
                m.MedalLevel = (int)Lng(medal[0]);
                m.MedalName = Str(medal[1]);
            }
            m.IsOwner = IsOwnerUid(uid);
            CountStats(uid > 0 && name.Length > 0 && name.IndexOf("***", StringComparison.Ordinal) < 0);
            Enqueue(m);
        }

        private static void HandleGiftJson(JObject j)
        {
            JObject d = j["data"] as JObject;
            if (d == null)
            {
                return;
            }
            LiveMsg m = new LiveMsg();
            m.Kind = LiveMsg.KindGift;
            m.Uid = Lng(d["uid"]);
            m.User = Str(d["uname"]);
            m.GiftName = Str(d["giftName"]);
            m.GiftNum = (int)Math.Max(1, Math.Min(9999, Lng(d["num"])));
            m.GiftPrice = (int)Math.Max(0, Lng(d["total_coin"]));
            CountStats(true);
            Enqueue(m);
        }

        /// <summary>SEND_GIFT_V2：整条消息在 data.pb 里，base64 的 protobuf。</summary>
        private static void HandleGiftV2(JObject j)
        {
            string b64 = Str(j["data"] != null ? j["data"]["pb"] : null);
            if (b64.Length < 8)
            {
                return;
            }
            byte[] pb;
            try
            {
                pb = Convert.FromBase64String(b64);
            }
            catch
            {
                return;
            }
            List<PbField> root = LivePb.Parse(pb, 0, pb.Length);
            if (root.Count == 0)
            {
                return;
            }
            LiveMsg m = new LiveMsg();
            m.Kind = LiveMsg.KindGift;
            m.User = LivePb.PathStr(pb, root, 2);
            m.Face = LivePb.PathStr(pb, root, 3);
            long uid = LivePb.PathInt(pb, root, 1);
            m.Uid = uid > 0 && uid <= 10000000000L ? uid : 0;
            m.GiftName = LivePb.PathStr(pb, root, 10, 2);
            long num = LivePb.PathInt(pb, root, 10, 11);
            m.GiftNum = (int)Math.Max(1, Math.Min(9999, num));
            m.GiftIcon = LivePb.PathStr(pb, root, 10, 35, 1);
            if (string.IsNullOrEmpty(m.GiftName))
            {
                return;
            }
            CountStats(!string.IsNullOrEmpty(m.User) && m.User.IndexOf("***", StringComparison.Ordinal) < 0);
            Enqueue(m);
        }

        private static void HandleSuperChat(JObject j)
        {
            JObject d = j["data"] as JObject;
            if (d == null)
            {
                return;
            }
            string id = Str(d["id"]);
            if (string.IsNullOrEmpty(id))
            {
                id = Str(d["message_id"]);
            }
            LiveMsg m = new LiveMsg();
            m.Kind = LiveMsg.KindSuperChat;
            m.ScId = id;
            m.Uid = Lng(d["uid"]);
            m.ScPrice = (int)Math.Max(0, Lng(d["price"]));
            m.Text = Str(d["message"]);
            m.ScEnd = Lng(d["end_time"]);
            if (m.ScEnd <= 0)
            {
                long dur = Lng(d["time"]);
                m.ScEnd = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (dur > 0 ? dur : 60);
            }
            JObject ui = d["user_info"] as JObject;
            if (ui != null)
            {
                m.User = Str(ui["uname"]);
                m.Face = Str(ui["face"]);
            }
            m.ScColor = ParseColor(Str(d["background_color"]), new Color(0.18f, 0.36f, 0.70f, 1f));
            if (m.Text.Length == 0 && m.ScPrice <= 0)
            {
                return;
            }
            CountStats(!string.IsNullOrEmpty(m.User) && m.User.IndexOf("***", StringComparison.Ordinal) < 0);
            Enqueue(m);
        }

        private static void HandleScDelete(JObject j)
        {
            JObject d = j["data"] as JObject;
            if (d == null)
            {
                return;
            }
            StringBuilder ids = new StringBuilder();
            JArray arr = d["ids"] as JArray;
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (i > 0) ids.Append(',');
                    ids.Append(Str(arr[i]));
                }
            }
            else
            {
                string one = Str(d["id"]);
                if (one.Length == 0)
                {
                    return;
                }
                ids.Append(one);
            }
            LiveMsg m = new LiveMsg();
            m.Kind = KindScDelete;
            m.ScId = ids.ToString();
            Enqueue(m);
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex))
            {
                return fallback;
            }
            string h = hex.TrimStart('#');
            if (h.Length < 6)
            {
                return fallback;
            }
            int r, g, b;
            if (!int.TryParse(h.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return fallback;
            if (!int.TryParse(h.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return fallback;
            if (!int.TryParse(h.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return fallback;
            Color c = new Color(r / 255f, g / 255f, b / 255f, 1f);
            return new Color(c.r * 0.75f, c.g * 0.75f, c.b * 0.75f, 0.92f);
        }

        private static void CountStats(bool fullName)
        {
            lock (_stateLock)
            {
                _recvMsgs++;
                if (fullName) _fullNameMsgs++;
            }
        }


        private static KeyCode _hkCode = KeyCode.None;
        private static string _hkCached = "\u0000";

        internal static void Tick()
        {
            if (S == null)
            {
                return;
            }
            TickHotkey();
            CheckSessionFile();
            DrainInbox();
            PollAvatarResults();
            PollRoomInfo();
            PollGiftResults();
            ExpireSuperChats();
            TickAnim();
            TickReplay();
            TickRestart();
        }

        private static void TickHotkey()
        {
            string name = S.HotkeyKeyName ?? "";
            if (name != _hkCached)
            {
                _hkCached = name;
                _hkCode = ParseKey(name);
            }
            if (_hkCode == KeyCode.None)
            {
                return;
            }
            bool ctrl = S.HotkeyCtrl && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            bool shift = S.HotkeyShift && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            bool alt = S.HotkeyAlt && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));
            bool ctrlOk = S.HotkeyCtrl == ctrl;
            bool shiftOk = S.HotkeyShift == shift;
            bool altOk = S.HotkeyAlt == alt;
            if (ctrlOk && shiftOk && altOk && Input.GetKeyDown(_hkCode))
            {
                _hotkeyHidden = !_hotkeyHidden;
                Log(_hotkeyHidden
                    ? "box hidden by hotkey; danmaku keeps arriving and is recorded"
                    : "box shown again");
                // 录制弹幕时隐藏不断开连接，否则隐藏期间的弹幕会丢。
                if (S.DisconnectWhenHidden && !S.RecordDanmaku)
                {
                    if (_hotkeyHidden)
                    {
                        Stop();
                    }
                    else
                    {
                        Restart();
                    }
                }
            }
        }

        private static KeyCode ParseKey(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return KeyCode.None;
            }
            try
            {
                return (KeyCode)Enum.Parse(typeof(KeyCode), name.Trim(), true);
            }
            catch
            {
                return KeyCode.None;
            }
        }

        private static void DrainInbox()
        {
            int n = 0;
            while (n < 80)
            {
                LiveMsg m = null;
                lock (_inboxLock)
                {
                    if (_inbox.Count > 0)
                    {
                        m = _inbox.Dequeue();
                    }
                }
                if (m == null)
                {
                    break;
                }
                if (!_replayOn)
                {
                    Apply(m);
                }
                n++;
            }
        }

        private static void Apply(LiveMsg m)
        {
            if (m == null)
            {
                return;
            }
            m.ArrivedAt = Time.realtimeSinceStartup;

            if (m.Kind == KindScDelete)
            {
                if (!string.IsNullOrEmpty(m.ScId))
                {
                    string[] ids = m.ScId.Split(',');
                    for (int i = 0; i < ids.Length; i++)
                    {
                        string id = ids[i].Trim();
                        if (id.Length == 0) continue;
                        _scs.RemoveAll(delegate (LiveMsg x) { return x.ScId == id; });
                    }
                }
                return;
            }

            if (m.Kind == LiveMsg.KindSuperChat)
            {
                if (!string.IsNullOrEmpty(m.ScId))
                {
                    for (int i = 0; i < _scs.Count; i++)
                    {
                        if (_scs[i].ScId == m.ScId)
                        {
                            return;
                        }
                    }
                }
            }

            RecordOne(m);

            if (m.Kind == LiveMsg.KindGift && !S.ShowGift)
            {
                return;
            }
            if (m.Kind == LiveMsg.KindSuperChat && !S.ShowSuperChat)
            {
                return;
            }

            if (m.Kind == LiveMsg.KindSuperChat)
            {
                m.Invalidate();
                _scs.Add(m);
                StartAnim();
                return;
            }

            m.Invalidate();
            _msgs.Add(m);
            if (_scrollBack > 0 && !_replayOn)
            {
                _scrollBack = Mathf.Min(_scrollBack + 1, Mathf.Max(1, _msgs.Count - 1));
            }
            StartAnim();

            int cap = Mathf.Clamp(S.HistoryLimit, 10, 500);
            while (_msgs.Count > cap)
            {
                _msgs.RemoveAt(0);
            }
        }

        private static void StartAnim()
        {
            if (S == null)
            {
                _animT = 1f;
                return;
            }
            float sec = Mathf.Clamp(S.AnimMs, 0, 600) / 1000f;
            if (S.AnimMode <= 0 || sec <= 0.001f)
            {
                _animT = 1f;
                return;
            }
            _animT = 0f;
            _animSpan = sec;
        }

        private static void TickAnim()
        {
            if (_animT >= 1f)
            {
                return;
            }
            float span = _animSpan > 0.001f ? _animSpan : 0.14f;
            _animT += Time.unscaledDeltaTime / span;
            if (_animT > 1f)
            {
                _animT = 1f;
            }
        }

        private static void ExpireSuperChats()
        {
            if (_scs.Count == 0)
            {
                return;
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int i = _scs.Count - 1; i >= 0; i--)
            {
                long end = _scs[i].ScEnd;
                if (end > 0 && now >= end)
                {
                    _scs.RemoveAt(i);
                }
            }
        }


        private static readonly List<LiveMsg> _rec = new List<LiveMsg>();
        private static readonly List<LiveMsg> _replay = new List<LiveMsg>();
        private static int _replayIdx;
        private static bool _replayOn;
        private static float _lastReplayTime = -1f;

        internal static bool ReplayActive
        {
            get { return _replayOn; }
        }

        internal static int ReplayCount
        {
            get { return _replay.Count; }
        }

        internal static int RecordCount
        {
            get { return _rec.Count; }
        }

        /// <summary>主线程：把当前这条消息连同时刻记进录制缓冲。</summary>
        private static void RecordOne(LiveMsg m)
        {
            if (S == null || !S.RecordDanmaku)
            {
                return;
            }
            if (!Hr.RecordingNow)
            {
                return;
            }
            if (_replayOn)
            {
                return;
            }
            if (_rec.Count > 40000)
            {
                return;
            }
            LiveMsg c = CloneForStore(m);
            c.MapTime = Hr.CurrentMapTime;
            _rec.Add(c);
        }

        private static LiveMsg CloneForStore(LiveMsg m)
        {
            LiveMsg c = new LiveMsg();
            c.Kind = m.Kind;
            c.Uid = m.Uid;
            c.User = m.User ?? "";
            c.Text = m.Text ?? "";
            c.Face = m.Face ?? "";
            c.GiftName = m.GiftName ?? "";
            c.GiftIcon = m.GiftIcon ?? "";
            c.GiftNum = m.GiftNum;
            c.GiftPrice = m.GiftPrice;
            c.ScId = m.ScId ?? "";
            c.ScEnd = m.ScEnd;
            c.ScPrice = m.ScPrice;
            c.ScColor = m.ScColor;
            c.MapTime = m.MapTime;
            return c;
        }

        /// <summary>新的一局开始：清空录制缓冲（由 Hr 在 _recActive 重新置位时调用）。</summary>
        internal static void BeginRecord()
        {
            _rec.Clear();
        }

        /// <summary>Hr.SaveRecord 落盘前调用：把弹幕塞进同一个 .hrplay 的 danmaku 字段。</summary>
        internal static void AppendReplayJson(JObject root)
        {
            if (root == null || _rec.Count == 0)
            {
                return;
            }
            JArray arr = new JArray();
            for (int i = 0; i < _rec.Count; i++)
            {
                LiveMsg m = _rec[i];
                JArray e = new JArray();
                e.Add(Math.Round(m.MapTime, 3));
                e.Add(m.Kind);
                e.Add(m.Uid);
                e.Add(m.User ?? "");
                if (m.Kind == LiveMsg.KindGift)
                {
                    e.Add(m.GiftName ?? "");
                    e.Add(m.GiftNum);
                    e.Add(m.GiftIcon ?? "");
                    e.Add(m.Face ?? "");
                }
                else if (m.Kind == LiveMsg.KindSuperChat)
                {
                    e.Add(m.Text ?? "");
                    e.Add(m.ScPrice);
                    e.Add(m.ScEnd);
                    e.Add(m.ScId ?? "");
                    e.Add(m.Face ?? "");
                    e.Add(m.ScColor.r);
                    e.Add(m.ScColor.g);
                    e.Add(m.ScColor.b);
                }
                else
                {
                    e.Add(m.Text ?? "");
                    e.Add(m.Face ?? "");
                }
                arr.Add(e);
            }
            root["danmaku"] = arr;
        }

        /// <summary>Hr.LoadReplay 解析完 .hrplay 后调用。</summary>
        internal static void LoadReplayJson(JObject root)
        {
            _replay.Clear();
            _replayIdx = 0;
            _lastReplayTime = -1f;
            _replayOn = false;
            _scrollBack = 0;
            if (root == null)
            {
                return;
            }
            JArray arr = root["danmaku"] as JArray;
            if (arr == null || arr.Count == 0)
            {
                return;
            }
            for (int i = 0; i < arr.Count; i++)
            {
                JArray e = arr[i] as JArray;
                if (e == null || e.Count < 4)
                {
                    continue;
                }
                LiveMsg m = new LiveMsg();
                try
                {
                    m.MapTime = (float)e[0];
                    m.Kind = (int)e[1];
                    m.Uid = (long)e[2];
                    m.User = Str(e[3]);
                    if (m.Kind == LiveMsg.KindGift)
                    {
                        m.GiftName = e.Count > 4 ? Str(e[4]) : "";
                        m.GiftNum = e.Count > 5 ? (int)e[5] : 1;
                        m.GiftIcon = e.Count > 6 ? Str(e[6]) : "";
                        m.Face = e.Count > 7 ? Str(e[7]) : "";
                    }
                    else if (m.Kind == LiveMsg.KindSuperChat)
                    {
                        m.Text = e.Count > 4 ? Str(e[4]) : "";
                        m.ScPrice = e.Count > 5 ? (int)e[5] : 0;
                        m.ScEnd = e.Count > 6 ? (long)e[6] : 0;
                        m.ScId = e.Count > 7 ? Str(e[7]) : "";
                        m.Face = e.Count > 8 ? Str(e[8]) : "";
                        if (e.Count > 11)
                        {
                            m.ScColor = new Color((float)e[9], (float)e[10], (float)e[11], 0.92f);
                        }
                    }
                    else
                    {
                        m.Text = e.Count > 4 ? Str(e[4]) : "";
                        m.Face = e.Count > 5 ? Str(e[5]) : "";
                    }
                }
                catch
                {
                    continue;
                }
                _replay.Add(m);
            }
            _replay.Sort(delegate (LiveMsg a, LiveMsg b) { return a.MapTime.CompareTo(b.MapTime); });
            _replayOn = _replay.Count > 0;
            if (_replayOn)
            {
                _msgs.Clear();
                _scs.Clear();
                Log("回放数据已加载: " + _replay.Count + " 条");
            }
        }

        /// <summary>回放时按谱面时间推进游标。</summary>
        private static void TickReplay()
        {
            if (!_replayOn)
            {
                return;
            }
            if (Main.Conf == null || !Main.Conf.Replay.Enabled)
            {
                _replayOn = false;
                _msgs.Clear();
                _scs.Clear();
                return;
            }
            float t = Hr.CurrentMapTime;

            if (t < _lastReplayTime - 0.5f)
            {
                _msgs.Clear();
                _scs.Clear();
                _replayIdx = LowerBound(t);
                _lastReplayTime = t;
                return;
            }
            _lastReplayTime = t;

            int guard = 0;
            while (_replayIdx < _replay.Count && _replay[_replayIdx].MapTime <= t)
            {
                if (guard >= 8)
                {
                    while (_replayIdx < _replay.Count && _replay[_replayIdx].MapTime <= t)
                    {
                        _replayIdx++;
                    }
                    break;
                }
                Apply(CloneForStore(_replay[_replayIdx]));
                _replayIdx++;
                guard++;
            }
        }

        private static int LowerBound(float t)
        {
            int lo = 0;
            int hi = _replay.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_replay[mid].MapTime < t) lo = mid + 1; else hi = mid;
            }
            return lo;
        }


        private static readonly Dictionary<long, Texture2D> _avatarTex = new Dictionary<long, Texture2D>();
        private static readonly Dictionary<long, Texture2D> _avatarRound = new Dictionary<long, Texture2D>();
        /// <summary>LRU 顺序（最旧在前）。</summary>
        private static readonly List<long> _avatarOrder = new List<long>();
        private const int AvatarCacheLimit = 200;

        /// <summary>把 uid 挪到 LRU 末尾，超限就淘汰最旧的那张（三张表一起清）。</summary>
        private static void TouchAvatar(long uid)
        {
            _avatarOrder.Remove(uid);
            _avatarOrder.Add(uid);
            while (_avatarOrder.Count > AvatarCacheLimit)
            {
                long old = _avatarOrder[0];
                _avatarOrder.RemoveAt(0);
                Texture2D t;
                if (_avatarTex.TryGetValue(old, out t))
                {
                    if (t != null) UnityEngine.Object.Destroy(t);
                    _avatarTex.Remove(old);
                }
                Texture2D r;
                if (_avatarRound.TryGetValue(old, out r))
                {
                    if (r != null) UnityEngine.Object.Destroy(r);
                    _avatarRound.Remove(old);
                }
            }
        }
        private static readonly HashSet<long> _avatarPending = new HashSet<long>();
        private static readonly Queue<KeyValuePair<long, byte[]>> _avatarDone = new Queue<KeyValuePair<long, byte[]>>();
        private static readonly object _avatarLock = new object();
        private static int _avatarInFlight;

        private static string AvatarDir
        {
            get
            {
                string dir = _entry != null ? Path.Combine(_entry.Path, "LiveAvatars") : null;
                if (string.IsNullOrEmpty(dir))
                {
                    return null;
                }
                try
                {
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                }
                catch
                {
                    return null;
                }
                return dir;
            }
        }

        /// <summary>Fetch avatars only by UID from Bilibili's profile API; ignore face URLs from messages / replays.</summary>
        private static Texture2D AvatarFor(long uid, string faceUrl)
        {
            if (uid <= 0 || uid >= 274877906944L)
            {
                return null;
            }
            Texture2D hit;
            if (_avatarTex.TryGetValue(uid, out hit) && hit != null)
            {
                TouchAvatar(uid);
                return hit;
            }
            string dir = AvatarDir;
            if (!string.IsNullOrEmpty(dir))
            {
                string file = Path.Combine(dir, uid.ToString(CultureInfo.InvariantCulture) + ".png");
                try
                {
                    if (File.Exists(file))
                    {
                        Texture2D tex = DecodeTex(File.ReadAllBytes(file));
                        if (tex != null)
                        {
                            _avatarTex[uid] = tex;
                            return tex;
                        }
                    }
                }
                catch
                {
                }
            }
            lock (_avatarLock)
            {
                if (!_avatarPending.Contains(uid) && _avatarInFlight < 3)
                {
                    _avatarPending.Add(uid);
                    _avatarInFlight++;
                    long id = uid;
                    ThreadPool.QueueUserWorkItem(delegate (object st) { ResolveAvatar(id); });
                }
            }
            return null;
        }

        private static void ResolveAvatar(long uid)
        {
            try
            {
                string url = "https://api.bilibili.com/x/web-interface/card?mid="
                             + uid.ToString(CultureInfo.InvariantCulture);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = LiveApi.Ua;
                req.Referer = "https://www.bilibili.com/";
                req.Timeout = 8000;
                req.AllowAutoRedirect = false;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    JObject j = JObject.Parse(r.ReadToEnd());
                    if (j["code"] != null && (int)j["code"] == 0 && j["data"] != null)
                    {
                        JObject card = j["data"]["card"] as JObject;
                        string face = card != null ? Str(card["face"]) : "";
                        if (!string.IsNullOrEmpty(face) && IsTrustedImageUrl(face))
                        {
                            byte[] png = DownloadBytes(face);
                            if (png != null)
                            {
                                lock (_avatarLock)
                                {
                                    _avatarDone.Enqueue(new KeyValuePair<long, byte[]>(uid, png));
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                LogNet("card", e);
            }
            finally
            {
                lock (_avatarLock)
                {
                    _avatarPending.Remove(uid);
                    _avatarInFlight--;
                }
            }
        }

        private static readonly string[] TrustedImageDomains = { "hdslb.com", "biliimg.com" };

        internal static bool IsTrustedImageHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            host = host.TrimEnd('.').ToLowerInvariant();
            for (int i = 0; i < TrustedImageDomains.Length; i++)
            {
                string d = TrustedImageDomains[i];
                if (host == d || host.EndsWith("." + d, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool IsPublicIPv4(byte[] b)
        {
            if (b == null || b.Length != 4) return false;
            if (b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2)) return false;
            if (b[0] == 192 && b[1] == 88 && b[2] == 99) return false;
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return false;
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return false;
            return true;
        }

        internal static bool IsPublicAddress(IPAddress ip)
        {
            if (ip == null) return false;
            byte[] b = ip.GetAddressBytes();
            if (ip.AddressFamily == AddressFamily.InterNetwork) return IsPublicIPv4(b);
            if (ip.AddressFamily != AddressFamily.InterNetworkV6 || b.Length != 16) return false;
            bool mapped = true;
            for (int i = 0; i < 10; i++) if (b[i] != 0) { mapped = false; break; }
            if (mapped && b[10] == 0xff && b[11] == 0xff)
                return IsPublicIPv4(new byte[] { b[12], b[13], b[14], b[15] });
            if ((b[0] & 0xe0) != 0x20) return false;
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return false;
            if (b[0] == 0x20 && b[1] == 0x02) return false;
            return true;
        }

        internal static bool IsTrustedImageUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo) || uri.Port != 443) return false;
            if (uri.HostNameType != UriHostNameType.Dns) return false;
            string host = uri.Host.TrimEnd('.').ToLowerInvariant();
            if (!IsTrustedImageHost(host)) return false;
            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(host);
                if (addrs == null || addrs.Length == 0) return false;
                for (int i = 0; i < addrs.Length; i++)
                    if (!IsPublicAddress(addrs[i])) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] DownloadBytes(string url)
        {
            try
            {
                if (!IsTrustedImageUrl(url)) return null;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = LiveApi.Ua;
                req.Referer = "https://live.bilibili.com/";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.KeepAlive = false;
                req.AllowAutoRedirect = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 300) return null;
                    using (Stream s = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, n);
                            if (ms.Length > 2 * 1024 * 1024)
                            {
                                return null;
                            }
                        }
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static void PollAvatarResults()
        {
            while (true)
            {
                KeyValuePair<long, byte[]> item;
                lock (_avatarLock)
                {
                    if (_avatarDone.Count == 0)
                    {
                        break;
                    }
                    item = _avatarDone.Dequeue();
                }
                Texture2D tex = DecodeTex(item.Value);
                if (tex == null)
                {
                    continue;
                }
                Texture2D old;
                if (_avatarTex.TryGetValue(item.Key, out old) && old != null)
                {
                    UnityEngine.Object.Destroy(old);
                }
                _avatarTex[item.Key] = tex;
                TouchAvatar(item.Key);
                Texture2D oldR;
                if (_avatarRound.TryGetValue(item.Key, out oldR) && oldR != null)
                {
                    UnityEngine.Object.Destroy(oldR);
                    _avatarRound.Remove(item.Key);
                }
                try
                {
                    string dir = AvatarDir;
                    if (!string.IsNullOrEmpty(dir))
                    {
                        File.WriteAllBytes(Path.Combine(dir,
                            item.Key.ToString(CultureInfo.InvariantCulture) + ".png"), item.Value);
                    }
                }
                catch
                {
                }
            }
        }

        private static Texture2D DecodeTex(byte[] data)
        {
            if (data == null || data.Length < 16)
            {
                return null;
            }
            try
            {
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                System.Reflection.MethodInfo load = typeof(ImageConversion).GetMethod(
                    "LoadImage", new Type[] { typeof(Texture2D), typeof(byte[]) });
                if (load == null)
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                object ok = load.Invoke(null, new object[] { tex, data });
                if (!(ok is bool) || !(bool)ok)
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                return tex;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>圆形头像。</summary>
        private static Texture2D RoundOf(long uid, Texture2D src, int size)
        {
            if (src == null)
            {
                return null;
            }
            Texture2D hit;
            if (_avatarRound.TryGetValue(uid, out hit) && hit != null && hit.width == size)
            {
                return hit;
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
                if (hit != null)
                {
                    UnityEngine.Object.Destroy(hit);
                }
                _avatarRound[uid] = tex;
                return tex;
            }
            catch
            {
                return src;
            }
        }

        private static readonly Main.BoxCache _boxCache = new Main.BoxCache();
        private static readonly Dictionary<string, Texture2D> _giftIcon = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> _giftPending = new HashSet<string>();
        private static readonly Queue<KeyValuePair<string, byte[]>> _giftDone =
            new Queue<KeyValuePair<string, byte[]>>();
        private static Texture2D _white;

        private static GUIStyle _msgStyle;
        private static GUIStyle _titleStyle;
        private static GUIStyle _scStyle;
        /// <summary>含中日韩字符的行使用的样式（字体为系统 CJK 字体）。</summary>
        private static GUIStyle _msgCjkStyle;
        private static GUIStyle _titleCjkStyle;
        private static GUIStyle _scCjkStyle;
        private static Font _cjkFontRef;
        private static int _styleFont = -1;
        private static int _styleTitleFs = -1;
        private static int _styleTitleAlign = -1;

        private struct Row
        {
            public LiveMsg Msg;
            public float Y;
            public float H;
        }

        private static readonly List<Row> _rows = new List<Row>(64);

        private static Texture2D White
        {
            get
            {
                if (_white == null)
                {
                    _white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                    _white.hideFlags = HideFlags.HideAndDontSave;
                    _white.SetPixel(0, 0, Color.white);
                    _white.Apply();
                    _white.wrapMode = TextureWrapMode.Clamp;
                }
                return _white;
            }
        }

        private static void EnsureStyles()
        {
            int fs = Mathf.Clamp(S.FontSize, 8, 60);
            int tfs = Mathf.Clamp(S.TitleFontSize, 8, 60);
            int talign = S.TitleAlign;
            Font font = Main.HudStyle != null ? Main.HudStyle.font : null;
            Font cjk = Main.CjkHudFont;
            if (_msgStyle != null && _styleFont == fs && _msgStyle.font == font
                && _cjkFontRef == cjk
                && _styleTitleFs == tfs && _styleTitleAlign == talign)
            {
                return;
            }
            _styleFont = fs;
            _styleTitleFs = tfs;
            _styleTitleAlign = talign;
            _cjkFontRef = cjk;
            GUIStyle basis = Main.HudStyle != null ? new GUIStyle(Main.HudStyle) : new GUIStyle(GUI.skin.label);

            GUIStyle msg = new GUIStyle(basis);
            msg.fontSize = fs;
            msg.richText = true;
            msg.wordWrap = true;
            msg.clipping = TextClipping.Clip;
            msg.alignment = TextAnchor.UpperLeft;
            msg.normal.textColor = Color.white;
            _msgStyle = msg;

            GUIStyle title = new GUIStyle(basis);
            title.fontSize = Mathf.Clamp(S.TitleFontSize, 8, 60);
            title.richText = true;
            title.wordWrap = false;
            title.clipping = TextClipping.Clip;
            title.alignment = S.TitleAlign == 1 ? TextAnchor.UpperCenter : TextAnchor.UpperLeft;
            title.normal.textColor = Color.white;
            _titleStyle = title;

            GUIStyle sc = new GUIStyle(basis);
            sc.fontSize = Mathf.Max(8, fs - 1);
            sc.richText = true;
            sc.wordWrap = true;
            sc.clipping = TextClipping.Clip;
            sc.alignment = TextAnchor.UpperLeft;
            sc.normal.textColor = Color.white;
            _scStyle = sc;

            // 含 CJK 字符的行改用系统 CJK 字体，其余行保持 HUD 字体。
            _msgCjkStyle = new GUIStyle(msg);
            _msgCjkStyle.font = cjk != null ? cjk : font;
            _titleCjkStyle = new GUIStyle(title);
            _titleCjkStyle.font = cjk != null ? cjk : font;
            _scCjkStyle = new GUIStyle(sc);
            _scCjkStyle.font = cjk != null ? cjk : font;

            try
            {
                Log("text style: hud=" + (font != null ? font.name : "<null>")
                    + " cjk=" + (cjk != null ? cjk.name : "<null>")
                    + " size=" + fs + " bold=" + msg.fontStyle
                    + " scale=" + Hud.Scale.ToString("0.###"));
            }
            catch
            {
            }

            InvalidateHeights();
        }

        /// <summary>文字中是否含 CJK 字符（统一表意文字 / 假名 / 谚文 / 全角标点）。</summary>
        private static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return false;
            }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u2E80' && c <= '\u9FFF')
                    || (c >= '\uAC00' && c <= '\uD7AF')
                    || (c >= '\u3040' && c <= '\u30FF')
                    || (c >= '\uFF00' && c <= '\uFFEF'))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>按消息是否含 CJK 选择绘制样式（量高度与绘制共用）。</summary>
        private static GUIStyle StyleOf(LiveMsg m)
        {
            if (m.Kind == LiveMsg.KindSuperChat)
            {
                return m.Cjk && _scCjkStyle != null ? _scCjkStyle : _scStyle;
            }
            return m.Cjk && _msgCjkStyle != null ? _msgCjkStyle : _msgStyle;
        }

        internal static void InvalidateHeights()
        {
            for (int i = 0; i < _msgs.Count; i++) _msgs[i].Invalidate();
            for (int i = 0; i < _scs.Count; i++) _scs[i].Invalidate();
        }

        /// <summary>「只在游玩关卡时显示」的判据。</summary>
        private static bool InLevel
        {
            get { return Main.InGameForBoxes(); }
        }

        internal static void DrawBox(bool visible)
        {
            if (S == null || !S.Enabled)
            {
                return;
            }
            bool want = visible && !_hotkeyHidden && (!S.OnlyInGame || InLevel);
            if (!want)
            {
                Vector2 none;
                Main.SlideBegin(21, false, new Rect(S.X, S.Y, 1f, 1f), out none);
                return;
            }
            try
            {
                DrawBoxCore();
            }
            catch (Exception e)
            {
                LogNet("DrawBox", e);
            }
        }

        private static void DrawBoxCore()
        {
            EnsureStyles();
            if (_msgStyle == null)
            {
                return;
            }

            float w = Mathf.Clamp(S.W, 120f, 1600f);
            float h = Mathf.Clamp(S.H, 60f, 1200f);
            float x = S.CenterX ? Mathf.Round((Hud.ScreenW - w) * 0.5f) : S.X;
            float y = S.Y;
            Rect rect = new Rect(x, y, w, h);
            float pad = Mathf.Clamp(S.Pad, 0f, 40f);

            Rect barRect = new Rect(rect.xMax - 9f, rect.y + pad, 5f, Mathf.Max(8f, h - pad * 2f));
            bool hasScroll = _msgs.Count > 0;
            bool onBar = hasScroll && barRect.Contains(Hud.Mouse);

            if (hasScroll && rect.Contains(Hud.Mouse))
            {
                Event ev = Event.current;
                if (ev != null && ev.type == EventType.ScrollWheel)
                {
                    int step = ev.delta.y < 0f ? 1 : (ev.delta.y > 0f ? -1 : 0);
                    if (step != 0)
                    {
                        _scrollBack = Mathf.Clamp(_scrollBack + step, 0, Mathf.Max(0, _msgs.Count - 1));
                        ev.Use();
                    }
                }
            }

            TickScrollbarDrag(barRect, hasScroll);

            float nx = x, ny = y;
            if (!onBar && !_sbDrag)
            {
                Main.HandleDrag(21, rect, ref nx, ref ny);
            }
            if (S.CenterX)
            {
                if (Mathf.Abs(ny - y) > 0.01f)
                {
                    S.Y = ny;
                    Main.RequestSave();
                    y = ny;
                }
            }
            else if (Mathf.Abs(nx - x) > 0.01f || Mathf.Abs(ny - y) > 0.01f)
            {
                S.X = nx;
                S.Y = ny;
                Main.RequestSave();
                x = nx;
                y = ny;
            }

            if (!Hud.CanPaint)
            {
                return;
            }

            rect = new Rect(x, y, w, h);
            barRect = new Rect(rect.xMax - 9f, rect.y + pad, 5f, Mathf.Max(8f, h - pad * 2f));

            Vector2 slide;
            if (!Main.SlideBegin(21, true, rect, out slide))
            {
                return;
            }
            rect.position += slide;
            barRect.position += slide;

            if (S.ShowBox)
            {
                Hud.Texture(rect, _boxCache.Get(Hud.Px(w), Hud.Px(h),
                    Hud.Corner(w, h, Main.Conf.GlobalBox.Round),
                    Main.Conf.GlobalBox.Border, Main.Conf.GlobalBox.Fill),
                    Main.Conf.GlobalBox.BgColor);
            }

            float innerX = rect.x + pad;
            float innerW = Mathf.Max(20f, w - pad * 2f - 6f);
            float top = rect.y + pad;
            float statusH = S.ShowStatusBar ? StatusBarHeight() : 0f;
            float bottom = rect.yMax - pad - statusH;

            // ---- 标题 ----
            string titleNow = TitleTextNow();
            if (S.TitleEnabled && !string.IsNullOrEmpty(titleNow))
            {
                GUIStyle tstyle = HasCjk(titleNow) && _titleCjkStyle != null ? _titleCjkStyle : _titleStyle;
                float th = Hud.LineHeight(tstyle);
                if (top + th > bottom)
                {
                    return;
                }
                Hud.Label(new Rect(innerX, top, innerW, th), titleNow, tstyle, S.TitleColor);
                top += th;
                if (S.TitleDivider)
                {
                    top += 4f;
                    Hud.Texture(new Rect(innerX, top, innerW, 1f), White, new Color(1f, 1f, 1f, 0.14f));
                    top += 7f;
                }
                else
                {
                    top += 6f;
                }
            }

            // ---- 醒目留言（置顶，不滚动；有几条显示几条，但最多占 60% 高）----
            if (S.ShowSuperChat && _scs.Count > 0 && bottom > top)
            {
                float limit = rect.y + h * 0.6f;
                for (int i = 0; i < _scs.Count; i++)
                {
                    LiveMsg sc = _scs[i];
                    float sh = HeightOf(sc, innerW);
                    if (top + sh > limit || top + sh > bottom)
                    {
                        break;
                    }
                    DrawSc(sc, new Rect(innerX, top, innerW, sh));
                    top += sh + 5f;
                }
                top += 2f;
            }

            // ---- 弹幕 / 礼物：**顶部对齐**向下排，装不下就把最旧的挤掉 ----
            _rows.Clear();
            float gap = Mathf.Clamp(S.LineGap, 0f, 40f);
            int cap = Mathf.Clamp(S.MaxMessages, 1, 60);
            float avail = bottom - top;
            if (avail > 2f)
            {
                _scrollBack = Mathf.Clamp(_scrollBack, 0, Mathf.Max(0, _msgs.Count - 1));
                int end = _msgs.Count - _scrollBack;

                int start = end;
                float sum = 0f;
                for (int i = end - 1; i >= 0 && (end - i) <= cap; i--)
                {
                    float mh = HeightOf(_msgs[i], innerW);
                    float need = mh + (start < end ? gap : 0f);
                    if (sum + need > avail)
                    {
                        break;
                    }
                    sum += need;
                    start = i;
                }
                if (start == end && end > 0)
                {
                    start = end - 1;
                }

                float yCur = top;
                for (int i = start; i < end; i++)
                {
                    float mh = HeightOf(_msgs[i], innerW);
                    Row row = new Row();
                    row.Msg = _msgs[i];
                    row.Y = yCur;
                    row.H = mh;
                    _rows.Add(row);
                    yCur += mh + gap;
                }
                _rowsSqueezed = _scrollBack <= 0 && start > 0;
            }
            else
            {
                _rowsSqueezed = false;
            }

            // ---- 入场动画 ----
            float shift = 0f;
            float newAlpha = 1f;
            if (_animT < 1f && _rows.Count > 0)
            {
                int mode = S.AnimMode;
                float lastH = _rows[_rows.Count - 1].H;
                if (mode == 1)
                {
                    newAlpha = _animT;
                }
                else if (mode >= 2)
                {
                    if (_rowsSqueezed)
                    {
                        shift = -(1f - _animT) * (lastH + gap);
                    }
                    if (mode == 3)
                    {
                        newAlpha = _animT;
                    }
                }
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                Row row = _rows[i];
                float alpha = 1f;
                if (i == _rows.Count - 1)
                {
                    alpha = newAlpha;
                }
                if (shift < 0f && i == 0 && _rows.Count > 1)
                {
                    alpha = Mathf.Clamp01(1f + shift / (_rows[0].H + gap));
                }
                DrawRow(row.Msg, innerX, row.Y + shift, innerW, row.H, alpha);
            }

            DrawScrollbar(barRect);

            if (S.ShowStatusBar && statusH > 0f)
            {
                DrawStatusBar(innerX, rect.yMax - pad - statusH + 4f, innerW, statusH);
            }
        }

        /// <summary>能自动跟直播间标题，拿不到就退回自己填的那个。</summary>
        private static string TitleTextNow()
        {
            if (S != null && S.AutoTitle)
            {
                string t;
                lock (_stateLock)
                {
                    t = _roomTitle;
                }
                if (!string.IsNullOrEmpty(t))
                {
                    return t;
                }
            }
            return S != null ? (S.TitleText ?? "") : "";
        }

        /// <summary>Bottom status bar: shows the live/broadcast icon only; the divider line stays above it.</summary>
        private static void DrawStatusBar(float x, float y, float w, float h)
        {
            Hud.Texture(new Rect(x, y - 5f, w, 1f), White, new Color(1f, 1f, 1f, 0.13f));

            float icon = StatusIconSize();
            float iy = y + (h - icon) * 0.5f;
            Texture2D ico = BroadcastIcon();
            if (ico != null)
            {
                Hud.Texture(new Rect(x, iy, icon, icon), ico, Color.white, ScaleMode.ScaleToFit, true);
            }
        }

        /// <summary>Status-bar icon size, scaled from the message line height.</summary>
        private static float StatusIconSize()
        {
            float line = Hud.LineHeight(_msgStyle);
            return Mathf.Clamp(line * 1.8f, 24f, 48f);
        }

        /// <summary>Status-bar height, tall enough for the icon.</summary>
        private static float StatusBarHeight()
        {
            return Mathf.Max(Hud.LineHeight(_msgStyle) + 10f, StatusIconSize() + 4f);
        }

        private static Texture2D _icoBroadcast;
        private static bool _icoBroadcastTried;

        /// <summary>
        /// Status-bar icon (embedded resource InfoHud.Icons.broadcast.png).
        /// If the resource is missing or fails to decode, no icon is drawn.
        /// Keep the resource name in sync with the /resource: entry in build.ps1.
        /// </summary>
        private static Texture2D BroadcastIcon()
        {
            if (_icoBroadcast != null || _icoBroadcastTried)
            {
                return _icoBroadcast;
            }
            _icoBroadcastTried = true;
            try
            {
                using (Stream stream = typeof(Live).Assembly.GetManifestResourceStream("InfoHud.Icons.broadcast.png"))
                {
                    if (stream == null)
                    {
                        Log("broadcast icon resource missing");
                        return null;
                    }
                    byte[] data = new byte[stream.Length];
                    stream.Read(data, 0, data.Length);
                    Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    MethodInfo load = typeof(ImageConversion).GetMethod("LoadImage", new Type[] { typeof(Texture2D), typeof(byte[]) });
                    object ok = load != null ? load.Invoke(null, new object[] { tex, data }) : null;
                    if (!(ok is bool) || !(bool)ok)
                    {
                        UnityEngine.Object.Destroy(tex);
                        Log("broadcast icon decode failed");
                        return null;
                    }
                    tex.hideFlags = HideFlags.HideAndDontSave;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    _icoBroadcast = tex;
                }
            }
            catch (Exception e)
            {
                Log("broadcast icon: " + e.Message);
            }
            return _icoBroadcast;
        }

        private static bool _rowsSqueezed;

        /// <summary>往回翻了几条（0 = 跟着最新走）。</summary>
        private static int _scrollBack;
        /// <summary>正在拖右侧滑条。</summary>
        private static bool _sbDrag;
        /// <summary>上一帧画出来的可见条数。</summary>
        private static int _sbVisible;

        private static float ScrollThumbH(Rect barRect)
        {
            int total = Mathf.Max(1, _msgs.Count);
            int vis = Mathf.Clamp(_sbVisible > 0 ? _sbVisible : 1, 1, total);
            return Mathf.Max(18f, barRect.height * vis / total);
        }

        private static void TickScrollbarDrag(Rect barRect, bool active)
        {
            Event e = Event.current;
            if (e == null || !active)
            {
                _sbDrag = false;
                return;
            }
            Vector2 m = Hud.Mouse;
            if (e.type == EventType.MouseDown && e.button == 0 && barRect.Contains(m))
            {
                _sbDrag = true;
                e.Use();
            }
            if (_sbDrag && (e.type == EventType.MouseDrag || e.type == EventType.MouseDown))
            {
                float thumbH = ScrollThumbH(barRect);
                float track = Mathf.Max(1f, barRect.height - thumbH);
                float rel = Mathf.Clamp01((m.y - barRect.y - thumbH * 0.5f) / track);
                int total = Mathf.Max(1, _msgs.Count);
                int vis = Mathf.Clamp(_sbVisible > 0 ? _sbVisible : 1, 1, total);
                int maxBack = Mathf.Max(0, total - vis);
                _scrollBack = Mathf.Clamp(Mathf.RoundToInt((1f - rel) * maxBack), 0, maxBack);
                e.Use();
            }
            if (e.type == EventType.MouseUp && e.button == 0)
            {
                _sbDrag = false;
            }
        }

        private static void DrawScrollbar(Rect barRect)
        {
            int total = _msgs.Count;
            int vis = _rows.Count;
            if (total <= vis || vis <= 0)
            {
                _sbVisible = Mathf.Max(1, vis);
                return;
            }
            _sbVisible = vis;
            int maxBack = Mathf.Max(1, total - vis);
            float thumbH = Mathf.Max(18f, barRect.height * vis / total);
            float t = 1f - Mathf.Clamp01((float)_scrollBack / maxBack);
            float thumbY = barRect.y + (barRect.height - thumbH) * t;
            bool hot = barRect.Contains(Hud.Mouse) || _sbDrag;
            Hud.Texture(barRect, White, new Color(1f, 1f, 1f, hot ? 0.10f : 0.05f));
            Hud.Texture(new Rect(barRect.x, thumbY, barRect.width, thumbH), White,
                new Color(1f, 1f, 1f, hot ? 0.55f : 0.32f));
        }

        /// <summary>一条消息占多高（参考单位）。</summary>
        private static float HeightOf(LiveMsg m, float width)
        {
            if (m.CachedH > 0f && Mathf.Abs(m.CachedW - width) < 0.5f)
            {
                return m.CachedH;
            }
            string rich = RichOf(m);
            m.Cjk = HasCjk(rich);
            GUIStyle style = StyleOf(m);
            float indent = m.Kind == LiveMsg.KindSuperChat ? 0f : IndentOf();
            float textW = Mathf.Max(16f, width - indent);
            float h = Hud.CalcHeight(rich, style, textW);
            float line = Hud.LineHeight(style);
            if (h < line)
            {
                h = line;
            }
            if (m.Kind != LiveMsg.KindSuperChat)
            {
                if (S.ShowAvatar)
                {
                    h = Mathf.Max(h, Mathf.Clamp(S.AvatarSize, 8f, 128f) + 2f);
                }
                int maxLines = S.MaxLinesPerMsg;
                if (maxLines > 0)
                {
                    float limit = line * maxLines + 1f;
                    if (h > limit)
                    {
                        h = limit;
                    }
                }
            }
            m.CachedH = h;
            m.CachedW = width;
            return h;
        }

        private static float IndentOf()
        {
            return S.ShowAvatar ? Mathf.Clamp(S.AvatarSize, 8f, 128f) + 8f : 0f;
        }

        private static string Hex(Color c)
        {
            return ColorUtility.ToHtmlStringRGBA(c);
        }

        private static string ClipName(string name)
        {
            string s = name ?? "";
            if (!S.AutoClipName)
            {
                return s;
            }
            int max = S.MaxNameChars;
            if (max > 0 && s.Length > max)
            {
                s = s.Substring(0, max) + "…";
            }
            return s;
        }

        /// <summary>拼成一行富文本：昵称上色，正文跟随全局文字色。</summary>
        private static string RichOf(LiveMsg m)
        {
            string name = ClipName(m.User);
            StringBuilder sb = new StringBuilder(96);
            if (S.ShowMedal)
            {
                if (!string.IsNullOrEmpty(m.MedalName))
                {
                    sb.Append("<color=#8FB8FF>[").Append(Esc(m.MedalName)).Append("]</color> ");
                }
                if (m.IsOwner)
                {
                    sb.Append("<color=#FF6B6B>").Append(Main.Tr("Streamer", "主播")).Append("</color> ");
                }
            }
            if (name.Length > 0)
            {
                sb.Append("<color=#").Append(Hex(S.NameColor)).Append('>').Append(name).Append("</color>: ");
            }
            if (m.Kind == LiveMsg.KindGift)
            {
                sb.Append("<color=#").Append(Hex(S.GiftColor)).Append(">送出 </color>");
                sb.Append("<color=#").Append(Hex(S.GiftColor)).Append('>').Append(m.GiftName ?? "");
                sb.Append(" ×").Append(m.GiftNum.ToString(CultureInfo.InvariantCulture));
                sb.Append("</color>");
            }
            else if (m.Kind == LiveMsg.KindSuperChat)
            {
                if (S.ShowPrice && m.ScPrice > 0)
                {
                    sb.Append("<color=#").Append(Hex(S.GiftColor)).Append(">¥")
                      .Append(m.ScPrice.ToString(CultureInfo.InvariantCulture)).Append("</color> ");
                }
                sb.Append("<color=#").Append(Hex(S.TextColor)).Append('>').Append(Esc(m.Text)).Append("</color>");
            }
            else
            {
                sb.Append("<color=#").Append(Hex(S.TextColor)).Append('>').Append(Esc(m.Text)).Append("</color>");
            }
            return sb.ToString();
        }

        /// <summary>Unity 的富文本会吃掉尖括号，弹幕里出现 &lt; &gt; 必须转义，否则整行渲染错乱。</summary>
        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            string t = s;
            if (t.IndexOf('<') >= 0 || t.IndexOf('>') >= 0)
            {
                t = t.Replace("<", "<\u200b").Replace(">", "\u200b>");
            }
            return BreakLongRuns(t);
        }

        /// <summary>在超长的连续英数串里插零宽空格，给 Unity 的自动折行制造断点。</summary>
        private static string BreakLongRuns(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 16)
            {
                return s;
            }
            StringBuilder sb = null;
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (sb != null)
                {
                    sb.Append(c);
                }
                bool ascii = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                if (ascii)
                {
                    run++;
                    if (run >= 10)
                    {
                        if (sb == null)
                        {
                            sb = new StringBuilder(s.Length + 8);
                            sb.Append(s, 0, i + 1);
                        }
                        sb.Append('\u200b');
                        run = 0;
                    }
                }
                else
                {
                    run = 0;
                }
            }
            return sb != null ? sb.ToString() : s;
        }

        private static void DrawRow(LiveMsg m, float x, float y, float width, float h, float alpha)
        {
            GUIStyle style = StyleOf(m);
            float indent = m.Kind == LiveMsg.KindSuperChat ? 0f : IndentOf();
            float size = Mathf.Clamp(S.AvatarSize, 8f, 128f);
            float line = Hud.LineHeight(style);
            // 取整，避免文字落在半像素上。
            float down = indent > 0f ? Mathf.Round(Mathf.Max(0f, (size - line) * 0.5f)) : 0f;

            if (indent > 0f)
            {
                Rect ar = new Rect(x, y + 1f, size, size);
                Texture2D raw = AvatarFor(m.Uid, m.Face);
                Texture2D tex = raw != null ? RoundOf(m.Uid, raw, Hud.Px(size)) : null;
                if (tex != null)
                {
                    Hud.Texture(ar, tex, new Color(1f, 1f, 1f, alpha), ScaleMode.StretchToFill, true);
                }
                else
                {
                    DrawPlaceholder(ar, m.User, alpha);
                }
            }

            float tx = x + indent;
            float tw = Mathf.Max(16f, width - indent);
            float ty = y + down;
            float th = Mathf.Max(line, h - down);

            float oneLineMax = Mathf.Max(line, indent > 0f ? size + 2f : line) + 3f;
            if (m.Kind == LiveMsg.KindGift && !string.IsNullOrEmpty(m.GiftIcon) && h <= oneLineMax)
            {
                if (DrawGiftInline(m, tx, ty, tw, th, alpha, line, style))
                {
                    return;
                }
            }

            string rich = RichOf(m);
            Rect tr = new Rect(tx, ty, tw, th);
            if (S.ShowShadow)
            {
                Hud.Label(new Rect(tr.x + 1f, tr.y + 1f, tr.width, tr.height), rich, style,
                    new Color(0f, 0f, 0f, 0.55f * alpha));
            }
            Hud.Label(tr, rich, style, new Color(1f, 1f, 1f, alpha));
        }

        /// <summary>礼物行：`头像 昵称: 送出 [图标] 礼物名 ×N`。</summary>
        private static bool DrawGiftInline(LiveMsg m, float tx, float ty, float tw, float th,
            float alpha, float line, GUIStyle style)
        {
            string name = ClipName(m.User);
            string pre = name + ": 送出 ";
            Vector2 sz = Hud.Measure(pre, style);
            float iconS = Mathf.Max(12f, line);
            if (sz.x + iconS + 12f + 36f > tw)
            {
                return false;
            }

            string preRich = "<color=#" + Hex(S.NameColor) + ">" + name
                             + "</color>: <color=#" + Hex(S.GiftColor) + ">送出</color> ";
            Rect preRect = new Rect(tx, ty, sz.x + 4f, th);
            if (S.ShowShadow)
            {
                Hud.Label(new Rect(preRect.x + 1f, preRect.y + 1f, preRect.width, preRect.height),
                    preRich, style, new Color(0f, 0f, 0f, 0.55f * alpha));
            }
            Hud.Label(preRect, preRich, style, new Color(1f, 1f, 1f, alpha));

            float ix = tx + sz.x + 2f;
            Texture2D icon = GiftIconFor(m.GiftIcon);
            if (icon != null)
            {
                Hud.Texture(new Rect(ix, ty + (line - iconS) * 0.5f, iconS, iconS), icon,
                    new Color(1f, 1f, 1f, alpha), ScaleMode.ScaleToFit, true);
            }
            ix += iconS + 5f;

            string postRich = "<color=#" + Hex(S.GiftColor) + ">" + (m.GiftName ?? "")
                              + " ×" + m.GiftNum.ToString(CultureInfo.InvariantCulture) + "</color>";
            Rect postRect = new Rect(ix, ty, Mathf.Max(16f, tx + tw - ix), th);
            if (S.ShowShadow)
            {
                Hud.Label(new Rect(postRect.x + 1f, postRect.y + 1f, postRect.width, postRect.height),
                    postRich, style, new Color(0f, 0f, 0f, 0.55f * alpha));
            }
            Hud.Label(postRect, postRich, style, new Color(1f, 1f, 1f, alpha));
            return true;
        }

        /// <summary>没有头像时画一个首字母圆（和玩家框的占位同一观感）。</summary>
        private static void DrawPlaceholder(Rect r, string name, float alpha)
        {
            Texture2D t = PlaceholderTex(r.width, name);
            if (t != null)
            {
                Hud.Texture(r, t, new Color(1f, 1f, 1f, alpha), ScaleMode.StretchToFill, true);
            }
        }

        private static readonly Dictionary<int, Texture2D> _phCache = new Dictionary<int, Texture2D>();

        private static Texture2D PlaceholderTex(float size, string name)
        {
            int px = Mathf.Max(8, Hud.Px(size));
            int key = px * 131 + Mathf.Abs((name ?? "").Length == 0 ? 0 : name[0]) % 131;
            Texture2D hit;
            if (_phCache.TryGetValue(key, out hit) && hit != null)
            {
                return hit;
            }
            try
            {
                Texture2D tex = new Texture2D(px, px, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                Color[] c = new Color[px * px];
                float r = px * 0.5f;
                for (int y = 0; y < px; y++)
                {
                    for (int x = 0; x < px; x++)
                    {
                        float dx = x + 0.5f - r;
                        float dy = y + 0.5f - r;
                        float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                        c[y * px + x] = new Color(1f, 1f, 1f, 0.12f * a);
                    }
                }
                tex.SetPixels(c);
                tex.Apply();
                _phCache[key] = tex;
                return tex;
            }
            catch
            {
                return null;
            }
        }

        private static void DrawSc(LiveMsg sc, Rect r)
        {
            Hud.Texture(r, White, sc.ScColor);
            Hud.Texture(new Rect(r.x, r.y, 3f, r.height), White,
                new Color(1f, 0.72f, 0.23f, 0.95f));
            float padx = 8f;
            Rect tr = new Rect(r.x + padx, r.y + 4f, Mathf.Max(16f, r.width - padx * 2f), r.height - 8f);
            string rich = RichOf(sc);
            GUIStyle style = StyleOf(sc);
            if (S.ShowShadow)
            {
                Hud.Label(new Rect(tr.x + 1f, tr.y + 1f, tr.width, tr.height), rich, style,
                    new Color(0f, 0f, 0f, 0.5f));
            }
            Hud.Label(tr, rich, style, Color.white);
        }

        private static Texture2D GiftIconFor(string url)
        {
            if (string.IsNullOrEmpty(url) || !IsTrustedImageUrl(url))
            {
                return null;
            }
            Texture2D hit;
            if (_giftIcon.TryGetValue(url, out hit) && hit != null)
            {
                return hit;
            }
            bool go = false;
            lock (_avatarLock)
            {
                if (!_giftPending.Contains(url) && _avatarInFlight < 4)
                {
                    _giftPending.Add(url);
                    _avatarInFlight++;
                    go = true;
                }
            }
            if (go)
            {
                string u = url;
                ThreadPool.QueueUserWorkItem(delegate (object st)
                {
                    try
                    {
                        byte[] png = DownloadBytes(u);
                        if (png != null)
                        {
                            lock (_avatarLock)
                            {
                                _giftDone.Enqueue(new KeyValuePair<string, byte[]>(u, png));
                            }
                        }
                    }
                    finally
                    {
                        lock (_avatarLock)
                        {
                            _giftPending.Remove(u);
                            _avatarInFlight--;
                        }
                    }
                });
            }
            return null;
        }

        private static void PollGiftResults()
        {
            while (true)
            {
                KeyValuePair<string, byte[]> item;
                lock (_avatarLock)
                {
                    if (_giftDone.Count == 0)
                    {
                        break;
                    }
                    item = _giftDone.Dequeue();
                }
                Texture2D tex = DecodeTex(item.Value);
                if (tex != null)
                {
                    _giftIcon[item.Key] = tex;
                }
            }
        }


        private static string _sessionShown = "";
        private static bool _sessionLoaded;

        internal static string SessionPath
        {
            get
            {
                return _entry != null ? Path.Combine(_entry.Path, "live_session.txt") : "";
            }
        }

        private static long _sessionStamp = -1;
        private static float _nextSessionCheck;

        /// <summary>live_session.txt 改动后自动重连（不用手动点「重新读取并重连」）。</summary>
        private static void CheckSessionFile()
        {
            if (S == null || S.Incognito)
            {
                return;
            }
            if (Time.realtimeSinceStartup < _nextSessionCheck)
            {
                return;
            }
            _nextSessionCheck = Time.realtimeSinceStartup + 2f;
            try
            {
                string path = SessionPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return;
                }
                long stamp = File.GetLastWriteTimeUtc(path).Ticks;
                if (_sessionStamp < 0)
                {
                    _sessionStamp = stamp;
                    return;
                }
                if (stamp == _sessionStamp)
                {
                    return;
                }
                _sessionStamp = stamp;
                Log("live_session.txt changed -> reload & reconnect");
                ReloadSession();
            }
            catch (Exception e)
            {
                Log("session watch: " + e.Message);
            }
        }

        /// <summary>读 Mods\InfoHud\live_session.txt 里的 SESSDATA : xxx。</summary>
        internal static string LoadSession()
        {
            string path = SessionPath;
            if (string.IsNullOrEmpty(path))
            {
                return "";
            }
            try
            {
                if (!File.Exists(path))
                {
                    WriteSessionTemplate(path);
                    return "";
                }
                string text = ReadLoose(path);
                if (string.IsNullOrEmpty(text))
                {
                    return "";
                }
                string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == '/' || line[0] == ';')
                    {
                        continue;
                    }
                    if (line.Length < 8)
                    {
                        continue;
                    }
                    if (!line.StartsWith("SESSDATA", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    int colon = line.IndexOf(':');
                    if (colon < 0)
                    {
                        continue;
                    }
                    StringBuilder val = new StringBuilder();
                    val.Append(line.Substring(colon + 1));
                    for (int j = i + 1; j < lines.Length; j++)
                    {
                        string nxt = lines[j].Trim();
                        if (nxt.Length == 0 || nxt[0] == '#' || nxt[0] == '/' || nxt[0] == ';')
                        {
                            break;
                        }
                        val.Append(nxt);
                    }
                    string v = NoSpace(val.ToString());
                    if (v.StartsWith("SESSDATA=", StringComparison.OrdinalIgnoreCase))
                    {
                        v = v.Substring(9);
                    }
                    if (v.StartsWith("SESSDATA", StringComparison.OrdinalIgnoreCase))
                    {
                        v = v.Substring(8).TrimStart('=');
                    }
                    v = v.Trim('"', '\'', '\u3000');
                    if (v.Length > 8)
                    {
                        return v;
                    }
                }
            }
            catch (Exception e)
            {
                LogNet("LoadSession", e);
            }
            return "";
        }

        /// <summary>清洗 SESSDATA：只留 ASCII 可见字符。</summary>
        private static string NoSpace(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x21 || c > 0x7e)
                {
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string ReadLoose(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length == 0)
            {
                return "";
            }
            string s;
            try
            {
                s = new UTF8Encoding(false, true).GetString(b);
            }
            catch
            {
                s = Encoding.Default.GetString(b);
            }
            return s.TrimStart('\uFEFF');
        }

        private static void WriteSessionTemplate(string path)
        {
            const string template =
                "# 填写后弹幕姬将会显示头像与昵称\n" +
                "#\n" +
                "# 获取方法：\n" +
                "#   1. 浏览器打开 live.bilibili.com 并登录\n" +
                "#   2. 按 F12 →「应用 / Application」→「Cookie」→ https://www.bilibili.com\n" +
                "#   3. 找到名为 SESSDATA 的那一行，复制\n" +
                "#   4. 粘贴到下面冒号后面，保存本文件\n" +
                "#\n" +
                "# 警告：\n" +
                "#   · 这个值等于你的登录凭证，一定不要把他发给别人\n" +
                "#   · 强烈建议用小号，不要用主号\n" +
                "#   · 不要把本文件发给任何人，也不要截图\n" +
                "#   · 约 30 天过期，过期后回来重新复制一次\n" +
                "#   · 本文件不会被写进日志，也不会进预设码\n" +
                "#\n" +
                "SESSDATA :";
            try
            {
                File.WriteAllText(path, template, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                LogNet("WriteSessionTemplate", e);
            }
        }

        internal static string SessionMask
        {
            get
            {
                if (S != null && S.Incognito)
                {
                    return Main.Tr("incognito (SESSDATA is not used)", "隐身模式（不使用 SESSDATA）");
                }
                if (!_sessionLoaded)
                {
                    _sessionShown = LoadSession();
                    _sessionLoaded = true;
                }
                if (string.IsNullOrEmpty(_sessionShown))
                {
                    return Main.Tr("not configured (nicknames will be masked)", "未配置（昵称会打码）");
                }
                return Main.Tr("configured (full nicknames)", "已配置（昵称完整）");
            }
        }

        internal static void ReloadSession()
        {
            if (S != null && S.Incognito)
            {
                _sessionShown = "";
                _sessionLoaded = true;
                Restart();
                return;
            }
            _sessionShown = LoadSession();
            _sessionLoaded = true;
            Restart();
        }


        private static volatile bool _testing;
        private static volatile string _testResult = "";

        internal static void StartConnectionTest()
        {
            if (_testing || S == null)
            {
                return;
            }
            _testing = true;
            _testResult = Main.Tr("testing...", "测试中…");
            string room = (S.RoomId ?? "").Trim();
                string session = S.Incognito ? "" : LoadSession();
            ThreadPool.QueueUserWorkItem(delegate (object st)
            {
                StringBuilder sb = new StringBuilder();
                try
                {
                    if (room.Length == 0)
                    {
                        _testResult = Main.Tr("room id is empty", "房间号是空的");
                        return;
                    }
                    LiveApi.Credential cred = LiveApi.FetchCredential(session);
                    sb.Append(Main.Tr("credential: ", "凭据："))
                      .Append(string.IsNullOrEmpty(cred.WbiKey)
                          ? Main.Tr("FAILED (no wbi key)", "失败（没有 wbi key）")
                          : "OK");

                    int ls;
                    string err;
                    long real = LiveApi.RealRoomId(room, out ls, out err);
                    sb.Append('\n').Append(Main.Tr("room: ", "房间："));
                    if (real <= 0)
                    {
                        sb.Append(Main.Tr("FAILED ", "失败 ")).Append(err);
                        _testResult = sb.ToString();
                        return;
                    }
                    sb.Append(real.ToString(CultureInfo.InvariantCulture))
                      .Append(ls == 1 ? Main.Tr("  (live)", "（直播中）") : Main.Tr("  (not live)", "（未开播）"));

                    string token;
                    List<string> hosts;
                    sb.Append('\n').Append(Main.Tr("token: ", "token："));
                    if (!LiveApi.FetchDanmuInfo(cred, real, out token, out hosts, out err))
                    {
                        sb.Append(Main.Tr("FAILED ", "失败 ")).Append(err);
                        _testResult = sb.ToString();
                        return;
                    }
                    sb.Append("OK");

                    bool tcp = false;
                    try
                    {
                        using (TcpClient c = new TcpClient())
                        {
                            c.ReceiveTimeout = 4000;
                            IAsyncResult ar = c.BeginConnect(hosts[0], 2244, null, null);
                            tcp = ar.AsyncWaitHandle.WaitOne(4000, false) && c.Connected;
                        }
                    }
                    catch
                    {
                        tcp = false;
                    }
                    sb.Append('\n').Append(Main.Tr("server: ", "服务器：")).Append(hosts[0]).Append(":2244 ")
                      .Append(tcp ? "OK" : Main.Tr("unreachable", "连不上"));

                    sb.Append('\n').Append(Main.Tr("login: ", "登录："));
                    if (cred.Uid > 0)
                    {
                        sb.Append(Main.Tr("signed in (full nicknames)", "已登录（昵称完整）"));
                    }
                    else if (!string.IsNullOrEmpty(cred.Session))
                    {
                        sb.Append(Main.Tr(
                            "configured but invalid or expired (nav code ",
                            "已配置，但无效或已过期（nav code "))
                          .Append(cred.NavCode.ToString(CultureInfo.InvariantCulture))
                          .Append(Main.Tr(", falling back to anonymous)", "，会自动改用匿名）"));
                    }
                    else
                    {
                        sb.Append(Main.Tr("anonymous (nicknames masked)", "匿名（昵称会打码）"));
                    }
                    _testResult = sb.ToString();
                }
                catch (Exception e)
                {
                    _testResult = Main.Tr("failed: ", "失败：") + e.Message;
                }
                finally
                {
                    _testing = false;
                }
            });
        }

        private static string StateText()
        {
            if (_testing)
            {
                return Main.Tr("testing…", "测试中…");
            }
            switch (State)
            {
                case LiveState.Connecting:
                    return Main.Tr("connecting… ", "连接中… ") + StateDetail;
                case LiveState.Live:
                {
                    int msgs, full;
                    long real;
                    int ls;
                    Snapshot(out msgs, out full, out real, out ls);
                    return Main.Tr("connected  ", "已连接  ") + StateDetail
                           + Main.Tr("  |  received ", "  |  已收到 ") + msgs
                           + Main.Tr("  |  full names ", "  |  完整昵称 ") + full;
                }
                case LiveState.Retrying:
                {
                    string txt = Main.Tr("reconnecting in ", "将在 ") + StateDetail + Main.Tr(" s", " 秒后重连");
                    string e = LastError;
                    if (!string.IsNullOrEmpty(e))
                    {
                        txt += "\n" + Main.Tr("last error: ", "上次失败：") + e;
                    }
                    return txt;
                }
                case LiveState.Failed:
                    return Main.Tr("failed: ", "失败：") + StateDetail;
                default:
                    return Main.Tr("not connected", "未连接");
            }
        }

        private static bool _pendingRestart;
        private static float _restartAt;

        private static void TouchRestart()
        {
            _pendingRestart = true;
            _restartAt = Time.realtimeSinceStartup + 0.8f;
        }

        internal static void TickRestart()
        {
            if (!_pendingRestart)
            {
                return;
            }
            if (Time.realtimeSinceStartup < _restartAt)
            {
                return;
            }
            _pendingRestart = false;
            Restart();
        }


        internal static void DrawSettings()
        {
            if (S == null)
            {
                return;
            }

            bool before = S.Enabled;
            S.Enabled = GUILayout.Toggle(S.Enabled, " " + Main.Tr(
                "Enable the live danmaku box", "启用直播弹幕框"), Main.UiToggle);
            if (S.Enabled != before)
            {
                TouchRestart();
            }
            if (!S.Enabled)
            {
                GUILayout.Label(Main.Tr(
                    "Connects to a Bilibili live room and shows danmaku in a HUD box. "
                    + "Nicknames are masked unless you put a SESSDATA in live_session.txt (see below).",
                    "连接 B 站直播间，把弹幕画进一个 HUD 框。不配置 SESSDATA 时昵称会被打码（见下面的说明）。"),
                    Main.UiLabel);
                return;
            }

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Connection ——", "—— 连接 ——"), Main.UiLabel);

            GUILayout.Label(Main.Tr("Room id", "直播间号"), Main.UiLabel);
            string room = GUILayout.TextField(S.RoomId ?? "", Main.UiTextField);
            if (room != (S.RoomId ?? ""))
            {
                S.RoomId = room;
                TouchRestart();
            }

            GUILayout.Label(StateText(), Main.UiLabel);

            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Test connection", "测试连接"), 120f))
            {
                StartConnectionTest();
            }
            if (Main.UiRowButton(Main.Tr("Reconnect now", "立即重连"), 110f))
            {
                Restart();
            }
            Main.EndUiRow();

            if (!string.IsNullOrEmpty(_testResult))
            {
                GUILayout.Label(_testResult, Main.UiLabel);
            }

            GUILayout.Label(Main.Tr("Login (SESSDATA)", "登录（SESSDATA）") + ": " + SessionMask, Main.UiLabel);
            bool beforeIncognito = S.Incognito;
            S.Incognito = GUILayout.Toggle(S.Incognito, " " + Main.Tr(
                "Incognito (anonymous connection, SESSDATA is not used)",
                "真正隐身（不走登录，不使用 SESSDATA）"), Main.UiToggle);
            if (S.Incognito != beforeIncognito)
            {
                TouchRestart();
            }
            GUILayout.Label(Main.Tr(
                "Incognito uses only an anonymous connection: saved SESSDATA is neither read nor sent, "
                + "so nicknames are masked and avatars are unavailable.",
                "真正隐身只建立匿名弹幕连接：不读取也不发送已保存的 SESSDATA，昵称由 B 站打码、没有头像。"), Main.UiLabel);
            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Open live_session.txt", "打开 live_session.txt"), 170f))
            {
                OpenSessionFile();
            }
            if (Main.UiRowButton(Main.Tr("Reload and reconnect", "重新读取并重连"), 150f))
            {
                ReloadSession();
            }
            Main.EndUiRow();
            GUILayout.Label(Main.Tr(
                "This mod only reads danmaku — it never sends anything, uploads nothing, and does not proxy your requests. "
                + "The box works without SESSDATA too, only with masked nicknames.",
                "本 mod 只读弹幕：不发任何消息、不上传任何数据、不代理你的请求。"
                + "不填 SESSDATA 也能用，只是昵称会打码。"), Main.UiLabel);

            S.AutoReconnect = GUILayout.Toggle(S.AutoReconnect, " " + Main.Tr(
                "Auto reconnect (5s → 10s → 30s → 60s)", "断线自动重连（5s → 10s → 30s → 60s）"), Main.UiToggle);
            S.DisconnectWhenHidden = GUILayout.Toggle(S.DisconnectWhenHidden, " " + Main.Tr(
                "Disconnect while hidden by the hotkey (only applied when danmaku recording is off)",
                "被快捷键隐藏时断开连接（只在关闭「录制弹幕」时生效）"), Main.UiToggle);
            if (S.DisconnectWhenHidden && S.RecordDanmaku)
            {
                GUILayout.Label(Main.Tr(
                    "Recording is on, so the connection stays up while the box is hidden.",
                    "「录制弹幕」开着，所以隐藏期间会保持连接。"), Main.UiLabel);
            }

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Content ——", "—— 内容 ——"), Main.UiLabel);
            GUILayout.Label(Main.Tr("Max messages", "最多显示条数") + ": " + S.MaxMessages, Main.UiLabel);
            S.MaxMessages = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.MaxMessages, 1f, 40f));
            GUILayout.Label(Main.Tr("Max lines per message (0 = no limit)", "单条最多几行（0 = 不限制）") + ": "
                            + S.MaxLinesPerMsg, Main.UiLabel);
            S.MaxLinesPerMsg = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.MaxLinesPerMsg, 0f, 10f));
            bool clipBefore = S.AutoClipName;
            S.AutoClipName = GUILayout.Toggle(S.AutoClipName, " " + Main.Tr(
                "Truncate long nicknames with \"…\"", "自动省略过长的昵称（加「…」）"), Main.UiToggle);
            if (S.AutoClipName != clipBefore)
            {
                InvalidateHeights();
            }
            if (S.AutoClipName)
            {
                GUILayout.Label(Main.Tr("Max name length (0 = no limit)", "昵称最多字数（0 = 不限制）") + ": "
                                + S.MaxNameChars, Main.UiLabel);
                int nameCharsBefore = S.MaxNameChars;
                S.MaxNameChars = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.MaxNameChars, 0f, 40f));
                if (S.MaxNameChars != nameCharsBefore)
                {
                    InvalidateHeights();
                }
            }

            S.ShowAvatar = GUILayout.Toggle(S.ShowAvatar, " " + Main.Tr("Show avatars", "显示头像"), Main.UiToggle);
            if (S.ShowAvatar)
            {
                GUILayout.Label(Main.Tr("Avatar size", "头像大小") + ": "
                                + Mathf.RoundToInt(S.AvatarSize), Main.UiLabel);
                S.AvatarSize = Mathf.Round(GUILayout.HorizontalSlider(S.AvatarSize, 12f, 96f));
                InvalidateHeights();
            }
            S.ShowGift = GUILayout.Toggle(S.ShowGift, " " + Main.Tr(
                "Show gift messages (with the gift icon)", "显示礼物消息（带礼物图标）"), Main.UiToggle);
            S.ShowStatusBar = GUILayout.Toggle(S.ShowStatusBar, " " + Main.Tr(
                "Show viewer count and stream time at the bottom",
                "底部显示看过人数和直播时长"), Main.UiToggle);
            S.ShowMedal = GUILayout.Toggle(S.ShowMedal, " " + Main.Tr(
                "Show fan medal and \"Streamer\" tag before the name",
                "昵称前显示粉丝牌和「主播」标记"), Main.UiToggle);
            S.ShowSuperChat = GUILayout.Toggle(S.ShowSuperChat, " " + Main.Tr(
                "Show Super Chat pinned on top", "醒目留言置顶显示"), Main.UiToggle);
            if (S.ShowSuperChat)
            {
                S.ShowPrice = GUILayout.Toggle(S.ShowPrice, " " + Main.Tr(
                    "Show the price (¥) on Super Chat", "醒目留言显示价格（¥）"), Main.UiToggle);
            }
            S.OnlyInGame = GUILayout.Toggle(S.OnlyInGame, " " + Main.Tr(
                "Only show inside a level", "只在游玩关卡时显示"), Main.UiToggle);
            S.CenterX = GUILayout.Toggle(S.CenterX, " " + Main.Tr(
                "Center horizontally (only Y can be dragged)", "水平居中（只能上下拖）"), Main.UiToggle);
            S.ShowBox = GUILayout.Toggle(S.ShowBox, " " + Main.Tr(
                "Draw the box (off = text only)", "画框（关掉 = 只显示文字）"), Main.UiToggle);
            S.ShowShadow = GUILayout.Toggle(S.ShowShadow, " " + Main.Tr("Text shadow", "文字阴影"), Main.UiToggle);

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Title ——", "—— 标题 ——"), Main.UiLabel);
            S.TitleEnabled = GUILayout.Toggle(S.TitleEnabled, " " + Main.Tr(
                "Show a title at the top of the box", "在框顶部显示标题"), Main.UiToggle);
            if (S.TitleEnabled)
            {
                S.AutoTitle = GUILayout.Toggle(S.AutoTitle, " " + Main.Tr(
                    "Use the live-room title automatically", "自动获取直播间标题"), Main.UiToggle);
                S.TitleText = GUILayout.TextField(S.TitleText ?? "", Main.UiTextField);
                GUILayout.Label(Main.Tr("Title size", "标题字号") + ": " + S.TitleFontSize, Main.UiLabel);
                S.TitleFontSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.TitleFontSize, 8f, 48f));
                int ta = GUILayout.Toolbar(Mathf.Clamp(S.TitleAlign, 0, 1), new string[]
                {
                    Main.Tr("Left", "左对齐"), Main.Tr("Center", "居中")
                }, Main.UiButton);
                if (ta != S.TitleAlign)
                {
                    S.TitleAlign = ta;
                    _styleFont = -1;
                }
                S.TitleDivider = GUILayout.Toggle(S.TitleDivider, " " + Main.Tr(
                    "Divider line under the title", "标题下面画分隔线"), Main.UiToggle);
                Main.ColorSetting(Main.Tr("Title color", "标题颜色"), ref S.TitleColor);
                _styleFont = -1;
            }

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Layout ——", "—— 布局 ——"), Main.UiLabel);
            GUILayout.Label(Main.Tr("Font size", "字号") + ": " + S.FontSize, Main.UiLabel);
            int fs = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.FontSize, 8f, 48f));
            if (fs != S.FontSize)
            {
                S.FontSize = fs;
                _styleFont = -1;
            }
            GUILayout.Label(Main.Tr("Line gap", "行距") + ": " + Mathf.RoundToInt(S.LineGap), Main.UiLabel);
            S.LineGap = Mathf.Round(GUILayout.HorizontalSlider(S.LineGap, 0f, 30f));
            GUILayout.Label(Main.Tr("Padding", "内边距") + ": " + Mathf.RoundToInt(S.Pad), Main.UiLabel);
            S.Pad = Mathf.Round(GUILayout.HorizontalSlider(S.Pad, 0f, 40f));
            GUILayout.Label(Main.Tr("Box width", "框宽") + ": " + Mathf.RoundToInt(S.W), Main.UiLabel);
            S.W = Mathf.Round(GUILayout.HorizontalSlider(S.W, 160f, 900f));
            GUILayout.Label(Main.Tr("Box height", "框高") + ": " + Mathf.RoundToInt(S.H), Main.UiLabel);
            S.H = Mathf.Round(GUILayout.HorizontalSlider(S.H, 80f, 800f));
            GUILayout.Label(Main.Tr("Position", "位置") + ": " + Mathf.RoundToInt(S.X) + ", "
                            + Mathf.RoundToInt(S.Y), Main.UiLabel);
            Main.BeginUiRow();
            if (Main.UiRowButton(Main.Tr("Snap to top-right", "移到右上角"), 130f))
            {
                S.CenterX = false;
                S.X = Mathf.Round(Hud.ScreenW - S.W - 24f);
                S.Y = 24f;
                Main.RequestSave();
            }
            Main.EndUiRow();
            InvalidateHeights();

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Colors ——", "—— 颜色 ——"), Main.UiLabel);
            Main.ColorSetting(Main.Tr("Nickname", "昵称"), ref S.NameColor);
            Main.ColorSetting(Main.Tr("Text", "正文"), ref S.TextColor);
            Main.ColorSetting(Main.Tr("Gift / price", "礼物 / 价格"), ref S.GiftColor);
            InvalidateHeights();

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Entrance animation ——", "—— 入场动画 ——"), Main.UiLabel);
            S.AnimMode = GUILayout.Toolbar(Mathf.Clamp(S.AnimMode, 0, 3), new string[]
            {
                Main.Tr("None", "无"), Main.Tr("Fade", "淡入"),
                Main.Tr("Slide up", "上滑"), Main.Tr("Both", "滑动+淡入")
            }, Main.UiButton);
            if (S.AnimMode < 0 || S.AnimMode > 3)
            {
                S.AnimMode = 3;
            }
            if (S.AnimMode > 0)
            {
                GUILayout.Label(Main.Tr("Duration (ms)", "时长（毫秒）") + ": " + S.AnimMs, Main.UiLabel);
                S.AnimMs = Mathf.RoundToInt(GUILayout.HorizontalSlider(S.AnimMs, 40f, 400f));
            }

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Startup ——", "—— 启动 ——"), Main.UiLabel);
            bool autoBefore = S.AutoShowOnStart;
            S.AutoShowOnStart = GUILayout.Toggle(S.AutoShowOnStart, " " + Main.Tr(
                "Show the box automatically when the game starts",
                "启动游戏时自动显示"), Main.UiToggle);
            if (S.AutoShowOnStart != autoBefore && S.AutoShowOnStart)
            {
                _hotkeyHidden = false;
            }
            GUILayout.Label(Main.Tr("Current: ", "当前：")
                            + (_hotkeyHidden
                                ? Main.Tr("hidden (still receiving / recording)", "隐藏中（仍在接收 / 录制）")
                                : Main.Tr("shown", "显示中")), Main.UiLabel);

            GUILayout.Space(4f);
            GUILayout.Label(Main.Tr("—— Hotkey ——", "—— 快捷键 ——"), Main.UiLabel);
            // The hotkey is always active; only the key combination is configurable.
            Main.BeginUiRow();
            S.HotkeyCtrl = GUILayout.Toggle(S.HotkeyCtrl, " Ctrl", Main.UiToggle, GUILayout.Width(70f));
            S.HotkeyShift = GUILayout.Toggle(S.HotkeyShift, " Shift", Main.UiToggle, GUILayout.Width(76f));
            S.HotkeyAlt = GUILayout.Toggle(S.HotkeyAlt, " Alt", Main.UiToggle, GUILayout.Width(64f));
            Main.EndUiRow();
            S.HotkeyKeyName = GUILayout.TextField(S.HotkeyKeyName ?? "", Main.UiTextField);
            GUILayout.Label(Main.Tr("Key name, e.g. F4 (Unity KeyCode)", "键名，例如 F4（Unity 的 KeyCode）")
                            + "  ·  " + (_hotkeyHidden ? Main.Tr("currently hidden", "当前已隐藏") : ""), Main.UiLabel);
        }

        internal static void DrawRecordSettings()
        {
            S.RecordDanmaku = GUILayout.Toggle(S.RecordDanmaku, " " + Main.Tr(
                "Record danmaku into the .hrplay file (replays with the heart-rate replay)",
                "把弹幕一并录进 .hrplay（跟着心率回放一起重放）"), Main.UiToggle);
            GUILayout.Label(Main.Tr("Recorded this session: ", "本次已录：") + RecordCount
                            + Main.Tr("   Replay data: ", "   回放数据：") + ReplayCount, Main.UiLabel);
        }

        private static void OpenSessionFile()
        {
            string path = SessionPath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                if (!File.Exists(path))
                {
                    WriteSessionTemplate(path);
                }
                System.Diagnostics.Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception e)
            {
                LogNet("OpenSessionFile", e);
            }
        }


        /// <summary>直播弹幕设置导出成预设段；分享码不带房间号。</summary>
        internal static string ExportPreset()
        {
            if (Main.Conf == null)
            {
                return "";
            }
            LiveSettings s = Main.Conf.Live;
            List<string> parts = new List<string>();
            parts.Add(s.Enabled ? "1" : "0");
            parts.Add("");
            parts.Add(s.OnlyInGame ? "1" : "0");
            parts.Add(R(s.X)); parts.Add(R(s.Y)); parts.Add(R(s.W)); parts.Add(R(s.H));
            parts.Add(s.FontSize.ToString(CultureInfo.InvariantCulture));
            parts.Add(R(s.LineGap)); parts.Add(R(s.Pad));
            parts.Add(s.ShowBox ? "1" : "0");
            parts.Add(s.CenterX ? "1" : "0");
            parts.Add(s.ShowShadow ? "1" : "0");
            parts.Add(s.MaxMessages.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.MaxLinesPerMsg.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.ShowAvatar ? "1" : "0");
            parts.Add(R(s.AvatarSize));
            parts.Add(s.ShowGift ? "1" : "0");
            parts.Add(s.ShowSuperChat ? "1" : "0");
            parts.Add(s.MaxNameChars.ToString(CultureInfo.InvariantCulture));
            parts.Add(R(s.NameColor.r)); parts.Add(R(s.NameColor.g)); parts.Add(R(s.NameColor.b)); parts.Add(R(s.NameColor.a));
            parts.Add(R(s.TextColor.r)); parts.Add(R(s.TextColor.g)); parts.Add(R(s.TextColor.b)); parts.Add(R(s.TextColor.a));
            parts.Add(R(s.GiftColor.r)); parts.Add(R(s.GiftColor.g)); parts.Add(R(s.GiftColor.b)); parts.Add(R(s.GiftColor.a));
            parts.Add(s.TitleEnabled ? "1" : "0");
            parts.Add("");
            parts.Add(s.TitleFontSize.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.TitleAlign.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.TitleDivider ? "1" : "0");
            parts.Add(R(s.TitleColor.r)); parts.Add(R(s.TitleColor.g)); parts.Add(R(s.TitleColor.b)); parts.Add(R(s.TitleColor.a));
            parts.Add(s.AnimMode.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.AnimMs.ToString(CultureInfo.InvariantCulture));
            parts.Add(s.RecordDanmaku ? "1" : "0");
            parts.Add(s.HotkeyEnabled ? "1" : "0");
            parts.Add(s.HotkeyCtrl ? "1" : "0");
            parts.Add(s.HotkeyShift ? "1" : "0");
            parts.Add(s.HotkeyAlt ? "1" : "0");
            parts.Add((s.HotkeyKeyName ?? "").Replace("\t", " "));
            parts.Add(s.AutoReconnect ? "1" : "0");
            parts.Add(s.DisconnectWhenHidden ? "1" : "0");
            parts.Add(s.ShowPrice ? "1" : "0");
            parts.Add(s.ShowStatusBar ? "1" : "0");
            parts.Add(s.AutoTitle ? "1" : "0");
            parts.Add(s.ShowMedal ? "1" : "0");
            parts.Add(s.AutoClipName ? "1" : "0");
            parts.Add(s.AutoShowOnStart ? "1" : "0");
            string raw = string.Join("\t", parts.ToArray());
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
        }

        private static string R(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        internal static void ImportPreset(string b64)
        {
            if (string.IsNullOrEmpty(b64) || Main.Conf == null)
            {
                return;
            }
            try
            {
                string raw = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                string[] p = raw.Split('\t');
                if (p.Length < 8)
                {
                    return;
                }
                LiveSettings s = Main.Conf.Live;
                s.Enabled = p[0] == "1";
                s.OnlyInGame = p[2] == "1";
                s.X = F(p[3], s.X); s.Y = F(p[4], s.Y); s.W = F(p[5], s.W); s.H = F(p[6], s.H);
                s.FontSize = Mathf.Clamp(I(p[7], s.FontSize), 8, 48);
                if (p.Length > 9) s.LineGap = Mathf.Clamp(F(p[8], s.LineGap), 0f, 30f);
                if (p.Length > 10) s.Pad = Mathf.Clamp(F(p[9], s.Pad), 0f, 40f);
                if (p.Length > 11) s.ShowBox = p[10] == "1";
                if (p.Length > 12) s.CenterX = p[11] == "1";
                if (p.Length > 13) s.ShowShadow = p[12] == "1";
                if (p.Length > 14) s.MaxMessages = Mathf.Clamp(I(p[13], s.MaxMessages), 1, 40);
                if (p.Length > 15) s.MaxLinesPerMsg = Mathf.Clamp(I(p[14], s.MaxLinesPerMsg), 0, 10);
                if (p.Length > 16) s.ShowAvatar = p[15] == "1";
                if (p.Length > 17) s.AvatarSize = Mathf.Clamp(F(p[16], s.AvatarSize), 12f, 96f);
                if (p.Length > 18) s.ShowGift = p[17] == "1";
                if (p.Length > 19) s.ShowSuperChat = p[18] == "1";
                if (p.Length > 20) s.MaxNameChars = Mathf.Clamp(I(p[19], s.MaxNameChars), 0, 40);
                if (p.Length > 24) s.NameColor = Col(p[20], p[21], p[22], p[23], s.NameColor);
                if (p.Length > 28) s.TextColor = Col(p[24], p[25], p[26], p[27], s.TextColor);
                if (p.Length > 32) s.GiftColor = Col(p[28], p[29], p[30], p[31], s.GiftColor);
                if (p.Length > 33) s.TitleEnabled = p[32] == "1";
                if (p.Length > 35) s.TitleFontSize = Mathf.Clamp(I(p[34], s.TitleFontSize), 8, 48);
                if (p.Length > 36) s.TitleAlign = Mathf.Clamp(I(p[35], s.TitleAlign), 0, 1);
                if (p.Length > 37) s.TitleDivider = p[36] == "1";
                if (p.Length > 41) s.TitleColor = Col(p[37], p[38], p[39], p[40], s.TitleColor);
                if (p.Length > 42) s.AnimMode = Mathf.Clamp(I(p[41], s.AnimMode), 0, 3);
                if (p.Length > 43) s.AnimMs = Mathf.Clamp(I(p[42], s.AnimMs), 40, 400);
                if (p.Length > 44) s.RecordDanmaku = p[43] == "1";
                if (p.Length > 45) s.HotkeyEnabled = p[44] == "1";
                if (p.Length > 46) s.HotkeyCtrl = p[45] == "1";
                if (p.Length > 47) s.HotkeyShift = p[46] == "1";
                if (p.Length > 48) s.HotkeyAlt = p[47] == "1";
                if (p.Length > 49) s.HotkeyKeyName = p[48] ?? "F4";
                if (p.Length > 50) s.AutoReconnect = p[49] == "1";
                if (p.Length > 51) s.DisconnectWhenHidden = p[50] == "1";
                if (p.Length > 52) s.ShowPrice = p[51] == "1";
                if (p.Length > 53) s.ShowStatusBar = p[52] == "1";
                if (p.Length > 54) s.AutoTitle = p[53] == "1";
                if (p.Length > 55) s.ShowMedal = p[54] == "1";
                if (p.Length > 55) s.AutoClipName = p[55] != "0";
                if (p.Length > 56) s.AutoShowOnStart = p[56] != "0";
                _styleFont = -1;
                InvalidateHeights();
                TouchRestart();
            }
            catch (Exception e)
            {
                LogNet("ImportPreset", e);
            }
        }

        private static float F(string s, float fallback)
        {
            float v;
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static int I(string s, int fallback)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static Color Col(string r, string g, string b, string a, Color fallback)
        {
            try
            {
                return new Color(Mathf.Clamp01(F(r, fallback.r)), Mathf.Clamp01(F(g, fallback.g)),
                    Mathf.Clamp01(F(b, fallback.b)), Mathf.Clamp01(F(a, fallback.a)));
            }
            catch
            {
                return fallback;
            }
        }
    }
}
