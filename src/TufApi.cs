using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityModManagerNet;


namespace InfoHud
{

    /// <summary>TUF 客户端：网络请求 / JSON 解析 / 缓存读写 / 算分。</summary>
    public static partial class Tuf
    {

        private static void LoadCache()
        {
            if (_cacheLoaded)
            {
                return;
            }
            _cacheLoaded = true;
            try
            {
                if (!File.Exists(CachePath))
                {
                    return;
                }
                JArray arr = JArray.Parse(File.ReadAllText(CachePath, Encoding.UTF8));
                foreach (JToken token in arr)
                {
                    if (token["v"] == null || token["v"].Type != JTokenType.Integer || (int)token["v"] < 8)
                    {
                        continue;
                    }
                    Entry e = new Entry
                    {
                        Fp = (string)token["fp"],
                        Id = token["id"] != null && token["id"].Type != JTokenType.Null ? (long)token["id"] : 0,
                        Song = (string)token["song"],
                        Artist = (string)token["artist"],
                        DiffName = (string)token["diff"],
                        DiffId = token["diffId"] != null && token["diffId"].Type != JTokenType.Null ? (int)token["diffId"] : 0,
                        BaseScore = token["base"] != null && token["base"].Type != JTokenType.Null ? (double)token["base"] : 0,
                        PpBaseScore = token["ppBase"] != null && token["ppBase"].Type != JTokenType.Null ? (double)token["ppBase"] : 0,
                        DiffBaseScore = token["diffBase"] != null && token["diffBase"].Type != JTokenType.Null ? (double)token["diffBase"] : 0,
                        XaccCurveMeta = (string)token["curve"],
                        CheckedAt = token["t"] != null && token["t"].Type != JTokenType.Null ? (long)token["t"] : 0,
                        Tiles = token["tiles"] != null && token["tiles"].Type != JTokenType.Null ? (int)token["tiles"] : 0,
                        NoHoldTap = token["nohold"] != null && token["nohold"].Type == JTokenType.Boolean && (bool)token["nohold"],
                        Path = (string)token["path"],
                        Url = (string)token["url"],
                        Suffix = (string)token["suffix"],
                        Specials = (string)token["specials"],
                        AltBound = token["altBound"] != null && token["altBound"].Type == JTokenType.Boolean && (bool)token["altBound"]
                    };
                    if (!string.IsNullOrEmpty(e.Fp))
                    {
                        _cache[e.Fp] = e;
                        JArray altArr = token["alts"] as JArray;
                        if (altArr != null && altArr.Count > 1)
                        {
                            List<AltEntry> altList = new List<AltEntry>();
                            foreach (JToken at in altArr)
                            {
                                JObject ao = at as JObject;
                                if (ao == null) continue;
                                long aid = ao["id"] != null && ao["id"].Type != JTokenType.Null ? (long)ao["id"] : 0;
                                if (aid <= 0) continue;
                                altList.Add(new AltEntry
                                {
                                    Id = aid,
                                    Name = (string)ao["name"],
                                    Suffix = (string)ao["suffix"],
                                    Specials = (string)ao["specials"]
                                });
                            }
                            if (altList.Count > 1)
                            {
                                _altCache[e.Fp] = altList;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.LoadCache", ex);
            }
        }

        private static void SaveCache()
        {
            try
            {
                JArray arr = new JArray();
                foreach (Entry e in _cache.Values)
                {
                    JObject o = new JObject();
                    o["fp"] = e.Fp;
                    o["id"] = e.Id;
                    o["song"] = e.Song;
                    o["artist"] = e.Artist;
                    o["diff"] = e.DiffName;
                    o["diffId"] = e.DiffId;
                    o["base"] = e.BaseScore;
                    o["ppBase"] = e.PpBaseScore;
                    o["diffBase"] = e.DiffBaseScore;
                    o["curve"] = e.XaccCurveMeta;
                    o["t"] = e.CheckedAt;
                    o["v"] = 8;
                    o["tiles"] = e.Tiles;
                    o["nohold"] = e.NoHoldTap;
                    o["path"] = e.Path;
                    o["url"] = e.Url;
                    o["suffix"] = e.Suffix;
                    o["specials"] = e.Specials;
                    o["altBound"] = e.AltBound;
                    List<AltEntry> saveAlts;
                    if (!string.IsNullOrEmpty(e.Fp) && _altCache.TryGetValue(e.Fp, out saveAlts) && saveAlts != null && saveAlts.Count > 1)
                    {
                        JArray altArr = new JArray();
                        for (int i = 0; i < saveAlts.Count; i++)
                        {
                            JObject ao = new JObject();
                            ao["id"] = saveAlts[i].Id;
                            ao["name"] = saveAlts[i].Name;
                            ao["suffix"] = saveAlts[i].Suffix;
                            ao["specials"] = saveAlts[i].Specials;
                            altArr.Add(ao);
                        }
                        o["alts"] = altArr;
                    }
                    arr.Add(o);
                }
                SafeIo.WriteAllText(CachePath, arr.ToString());
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.SaveCache", ex);
            }
        }

        private static bool CacheValid(Entry e)
        {
            if (e == null) return false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (e.Id <= 0)
            {
                return now - e.CheckedAt < 21600;
            }
            int days = Main.Conf.Tuf.CacheDays <= 0 ? 7 : Main.Conf.Tuf.CacheDays;
            return now - e.CheckedAt < (long)days * 86400;
        }

        private static string CurrentLevelPath()
        {
            try
            {
                string p = ADOBase.levelPath;
                return p ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static string LevelUrl(long id)
        {
            return id > 0 ? "https://tuforums.com/levels/" + id : "";
        }

        private static string BuildFingerprint(out double bpm, out int tiles, out long lenMs, out int auto, out int midspin, out string song, out string artist, out string author, out string audio)
        {
            bpm = 0;
            tiles = 0;
            lenMs = 0;
            auto = 0;
            midspin = 0;
            song = "";
            artist = "";
            author = "";
            audio = "";
            scnGame game = scnGame.instance;
            scrLevelMaker lm = scrLevelMaker.instance;
            if (game == null || game.levelData == null || lm == null || lm.listFloors == null || lm.listFloors.Count == 0)
            {
                return "";
            }
            ADOFAI.LevelData data = game.levelData;
            song = Main.StripTagsInternal(data.song);
            artist = Main.StripTagsInternal(data.artist);
            author = Main.StripTagsInternal(data.author);
            audio = Path.GetFileNameWithoutExtension(data.songFilename ?? "");
            bpm = data.bpm;
            tiles = lm.listFloors.Count;
            lenMs = (long)Math.Round((lm.listFloors[tiles - 1].entryTime) * 1000.0);
            double totalAngle = 0;
            for (int i = 0; i < tiles; i++)
            {
                scrFloor f = lm.listFloors[i];
                if (f == null) continue;
                totalAngle += f.angleLength;
                if (f.auto) auto++;
                if (f.midSpin) midspin++;
            }
            double rotations = totalAngle / (Math.PI * 2.0);
            return song.ToLowerInvariant()
                 + "|" + bpm.ToString("0.###", CultureInfo.InvariantCulture)
                 + "|" + tiles
                 + "|" + lenMs
                 + "|" + auto
                 + "|" + midspin
                 + "|" + rotations.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>只有「格子序列一致、只是限制设置不同」的才算同一张谱的变体；本地谱师名对不上时，也接受与自动匹配关卡属于同一 TUF 谱师的候选。</summary>
        private static bool IsSameChartVariant(JObject o, JObject autoLevel)
        {
            long lTiles = GetLong(o, "tilecount", -1);
            if (lTiles < 0)
            {
                return false;
            }
            if (_curBpm > 0 && Math.Abs(GetDouble(o, "bpm", -1) - _curBpm) >= 0.05)
            {
                return false;
            }
            long refTiles = _curTilesNew > 0 ? _curTilesNew : _curTiles;
            long allow = Math.Max(2L, refTiles / 1000L);
            long dist = Math.Min(Math.Abs(lTiles - _curTiles), Math.Abs(lTiles - _curTilesNew));
            if (dist > allow)
            {
                return false;
            }
            if (!SameCharter(o) && !SharesTufCharter(o, autoLevel))
            {
                return false;
            }
            long lMid = GetLong(o, "midspinCount", -1);
            if (lMid >= 0 && lMid != _curMid)
            {
                return false;
            }
            double lLen = GetDouble(o, "levelLengthInMs", -1);
            if (lLen > 0 && _curLenMs > 0 && Math.Abs(lLen - _curLenMs) > Math.Max(500.0, _curLenMs * 0.01))
            {
                return false;
            }
            return true;
        }

        /// <summary>是不是「同一个谱师写的」。</summary>
        private static bool SameCharter(JObject o)
        {
            string target = _curAuthor;
            if (string.IsNullOrEmpty(target))
            {
                return true;
            }
            JArray arr = o["levelCredits"] as JArray;
            if (arr == null || arr.Count == 0)
            {
                return true;
            }
            bool anyName = false;
            foreach (JToken t in arr)
            {
                JObject c = (t as JObject)?["creator"] as JObject;
                if (c == null) continue;
                if (AnyAliasMatches(c["creatorAliases"], target)) return true;
                string n = Norm((string)c["name"]);
                if (n.Length == 0) continue;
                anyName = true;
                if (n == target) return true;
                if (n.Length >= 3 && target.Length >= 3 && (target.Contains(n) || n.Contains(target))) return true;
            }
            if (!anyName)
            {
                return true;
            }
            return false;
        }

        /// <summary>读取 TUF 关卡的谱师身份键：creator id 与规范化名字。</summary>
        private static HashSet<string> TufCharterKeys(JObject o)
        {
            HashSet<string> keys = new HashSet<string>();
            JArray arr = o == null ? null : o["levelCredits"] as JArray;
            if (arr == null)
            {
                return keys;
            }
            foreach (JToken t in arr)
            {
                JObject credit = t as JObject;
                JObject c = credit == null ? null : credit["creator"] as JObject;
                if (c == null)
                {
                    continue;
                }
                long id = GetLong(c, "id", 0);
                if (id > 0)
                {
                    keys.Add("id:" + id.ToString(CultureInfo.InvariantCulture));
                }
                string n = Norm((string)c["name"]);
                if (n.Length > 0)
                {
                    keys.Add("name:" + n);
                }
            }
            return keys;
        }

        /// <summary>两条 TUF 关卡是否有共同的谱师。</summary>
        private static bool SharesTufCharter(JObject a, JObject b)
        {
            if (a == null || b == null)
            {
                return false;
            }
            HashSet<string> left = TufCharterKeys(a);
            if (left.Count == 0)
            {
                return false;
            }
            HashSet<string> right = TufCharterKeys(b);
            if (right.Count == 0)
            {
                return false;
            }
            foreach (string key in left)
            {
                if (right.Contains(key))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>songId 的 levels[] 就是「同一首曲子的所有版本」。</summary>
        private static void HandleSongResponse(UnityWebRequest req)
        {
            try
            {
                JObject root = JObject.Parse(req.downloadHandler.text);
                JArray levels = root["levels"] as JArray;
                if (levels == null || levels.Count == 0)
                {
                    Log("TUF song " + _songReqId + ": 没有关联关卡");
                    return;
                }
                JObject autoLevel = null;
                if (_entry != null && _entry.Id > 0)
                {
                    foreach (JToken token in levels)
                    {
                        JObject candidate = token as JObject;
                        if (candidate != null && GetLong(candidate, "id", 0) == _entry.Id)
                        {
                            autoLevel = candidate;
                            break;
                        }
                    }
                }
                List<KeyValuePair<int, AltEntry>> found = new List<KeyValuePair<int, AltEntry>>();
                foreach (JToken token in levels)
                {
                    JObject o = token as JObject;
                    if (o == null) continue;
                    long id = GetLong(o, "id", 0);
                    long lTiles = GetLong(o, "tilecount", -1);
                    if (id <= 0 || lTiles < 0) continue;
                    if (!IsSameChartVariant(o, autoLevel)) continue;
                    int dist = (int)Math.Min(Math.Abs(lTiles - _curTiles), Math.Abs(lTiles - _curTilesNew));
                    string sfx = (string)o["suffix"];
                    string nm = (string)o["song"];
                    found.Add(new KeyValuePair<int, AltEntry>(dist, new AltEntry
                    {
                        Id = id,
                        Name = nm == null ? "" : nm.Trim(),
                        Suffix = sfx == null ? "" : sfx.Trim(),
                        Specials = BuildSpecials(o["tags"])
                    }));
                }
                found.Sort(delegate (KeyValuePair<int, AltEntry> a, KeyValuePair<int, AltEntry> b)
                {
                    return a.Key.CompareTo(b.Key);
                });
                List<AltEntry> list = new List<AltEntry>();
                for (int i = 0; i < found.Count && list.Count < 8; i++)
                {
                    list.Add(found[i].Value);
                }
                if (_entry != null && _entry.Id > 0)
                {
                    int at = -1;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i].Id == _entry.Id)
                        {
                            at = i;
                            break;
                        }
                    }
                    if (at < 0)
                    {
                        list.Insert(0, new AltEntry { Id = _entry.Id, Name = _entry.Song ?? "", Suffix = _entry.Suffix ?? "", Specials = _entry.Specials ?? "" });
                        if (list.Count > 8)
                        {
                            list.RemoveAt(list.Count - 1);
                        }
                    }
                    else if (at > 0)
                    {
                        AltEntry first = list[at];
                        list.RemoveAt(at);
                        list.Insert(0, first);
                    }
                }
                _alts.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    _alts.Add(list[i]);
                }
                _ambiguous = _alts.Count > 1;
                if (_ambiguous)
                {
                    _altCache[_fingerprint] = new List<AltEntry>(_alts);
                    Log("TUF song " + _songReqId + ": 关联关卡里符合本谱的有 " + _alts.Count + " 个（" + AltIdList() + "），信息框提示去设置里选");
                }
                else
                {
                    _altCache.Remove(_fingerprint);
                    Log("TUF song " + _songReqId + ": 关联关卡里符合本谱的只有 " + _alts.Count + " 个，不提示");
                }
                SaveCache();
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.HandleSongResponse", ex);
            }
        }

        private static string AltIdList()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _alts.Count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append('#').Append(_alts[i].Id);
            }
            return sb.ToString();
        }

        private static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        private static long GetLong(JObject o, string key, long def)
        {
            JToken t = o[key];
            if (t == null || t.Type == JTokenType.Null) return def;
            try
            {
                return (long)t;
            }
            catch
            {
                return def;
            }
        }

        private static double GetDouble(JObject o, string key, double def)
        {
            JToken t = o[key];
            if (t == null || t.Type == JTokenType.Null) return def;
            try
            {
                return (double)t;
            }
            catch
            {
                return def;
            }
        }

        private static IEnumerable<string> SplitNames(string s)
        {
            if (string.IsNullOrEmpty(s)) yield break;
            string[] parts = s.Split(new char[] { '&', '|', ',', '/', ';', '+', '@' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Replace("feat.", " ").Replace("ft.", " ").Trim();
                if (t.Length > 0)
                {
                    yield return t;
                }
            }
        }

        private static IEnumerable<string> FileNameParts(string name)
        {
            if (string.IsNullOrEmpty(name)) yield break;
            string n = name.Replace('_', ' ').Trim();
            string stripped = StripSuffix(n);
            if (stripped.Length >= 2 && stripped != n) yield return stripped;
            if (n.Length >= 2) yield return n;
            string[] parts = n.Split(new string[] { " - ", " – ", " — ", " ~ " }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i].Trim();
                    if (t.Length >= 2) yield return t;
                }
            }
        }

        private static string StripSuffix(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string t = s.Trim();
            bool changed = true;
            while (changed && t.Length > 0)
            {
                changed = false;
                int end = t.Length - 1;
                while (end >= 0 && char.IsWhiteSpace(t[end])) end--;
                if (end >= 0 && (t[end] == ')' || t[end] == ']' || t[end] == '}'))
                {
                    char open = t[end] == ')' ? '(' : (t[end] == ']' ? '[' : '{');
                    int o = t.LastIndexOf(open, end);
                    if (o >= 0)
                    {
                        t = t.Substring(0, o).Trim();
                        changed = true;
                    }
                }
            }
            return t;
        }

        private static string RemoveBrackets(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            StringBuilder sb = new StringBuilder(s.Length);
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '(' || c == '[' || c == '{')
                {
                    depth++;
                    continue;
                }
                if (c == ')' || c == ']' || c == '}')
                {
                    if (depth > 0) depth--;
                    continue;
                }
                if (depth == 0) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static IEnumerable<string> DashParts(string s)
        {
            if (string.IsNullOrEmpty(s)) yield break;
            string[] parts = s.Split(new string[] { " - ", " – ", " — ", " ~ " }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length >= 2) yield return t;
            }
        }

        private static IEnumerable<string> SongVariants(string song)
        {
            if (string.IsNullOrEmpty(song)) yield break;
            string raw = song.Trim();
            if (raw.Length >= 2) yield return raw;
            string noBr = RemoveBrackets(raw);
            if (noBr.Length >= 2 && noBr != raw) yield return noBr;
            foreach (string p in DashParts(noBr))
            {
                if (p.Length >= 2 && p != noBr) yield return p;
            }
        }

        private static bool AnyAliasMatches(JToken aliases, string target)
        {
            if (string.IsNullOrEmpty(target) || aliases == null || aliases.Type != JTokenType.Array) return false;
            foreach (JToken t in aliases)
            {
                string a = t is JObject o ? (string)o["alias"] : (string)t;
                if (!string.IsNullOrEmpty(a) && Norm(a) == target) return true;
            }
            return false;
        }

        private static bool SongMatches(JObject o, string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string cs = Norm((string)o["song"]);
            if (cs.Length > 0 && (cs == target || cs.Contains(target) || target.Contains(cs))) return true;
            JToken so = o["songObject"];
            if (so != null)
            {
                if (Norm((string)so["name"]) == target) return true;
                if (AnyAliasMatches(so["aliases"], target)) return true;
            }
            return false;
        }

        private static bool ArtistMatches(JObject o, string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string ca = Norm((string)o["artist"]);
            if (ca.Length > 0 && (ca == target || ca.Contains(target) || target.Contains(ca))) return true;
            JToken arr = o["artists"];
            if (arr != null && arr.Type == JTokenType.Array)
            {
                foreach (JToken t in arr)
                {
                    JObject a = t as JObject;
                    if (a == null) continue;
                    if (Norm((string)a["name"]) == target) return true;
                    if (AnyAliasMatches(a["aliases"], target)) return true;
                }
            }
            return false;
        }

        private static bool CreatorMatches(JObject o, string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            JToken arr = o["levelCredits"];
            if (arr != null && arr.Type == JTokenType.Array)
            {
                foreach (JToken t in arr)
                {
                    JObject c = (t as JObject)?["creator"] as JObject;
                    if (c == null) continue;
                    string n = Norm((string)c["name"]);
                    if (n.Length >= 3 && (n == target || target.Contains(n) || n.Contains(target))) return true;
                    if (AnyAliasMatches(c["creatorAliases"], target)) return true;
                }
            }
            return false;
        }

        /// <summary>是不是「同一张谱的另一个版本」：把曲名尾部的 (...) / [...] / {...} 后缀剥掉后完全相同。</summary>
        private static bool SameBaseSong(JObject o, string baseTarget)
        {
            if (string.IsNullOrEmpty(baseTarget)) return false;
            string cs = Norm(StripSuffix((string)o["song"]));
            return cs.Length >= 2 && cs == baseTarget;
        }

        private static bool Match(JArray results)
        {
            double bpm;
            int tiles;
            long lenMs;
            int auto;
            int midspin;
            string song;
            string artist;
            string author;
            string audio;
            string fp = BuildFingerprint(out bpm, out tiles, out lenMs, out auto, out midspin, out song, out artist, out author, out audio);
            if (string.IsNullOrEmpty(fp))
            {
                return false;
            }
            string songTarget = Norm(StripSuffix(song));
            string songTargetRaw = Norm(song);
            string songTargetNoBr = Norm(RemoveBrackets(song));
            string artistTarget = Norm(artist);
            string authorTarget = Norm(author);
            int tilesNew = tiles - midspin;
            _curTiles = tiles;
            _curTilesNew = tilesNew;
            _curBpm = bpm;
            _curAuto = auto;
            _curMid = midspin;
            _curLenMs = lenMs;
            _curAuthor = authorTarget;
            JObject best = null;
            int bestDist = int.MaxValue;
            int bestTie = int.MinValue;
            int bpmCandidates = 0;
            _alts.Clear();
            string baseSong = Norm(StripSuffix(song));
            Log("TUF fp: tiles=" + tiles + "(new=" + tilesNew + ") auto=" + auto + " mid=" + midspin + " bpm=" + bpm + " len=" + lenMs + " song=" + song + " artist=" + artist + " author=" + author);
            foreach (JToken token in results)
            {
                JObject o = token as JObject;
                if (o == null) continue;
                long lTiles = GetLong(o, "tilecount", -1);
                long lAuto = GetLong(o, "autoTileCount", -1);
                long lMid = GetLong(o, "midspinCount", -1);
                double lBpm = GetDouble(o, "bpm", -1);
                double lLen = GetDouble(o, "levelLengthInMs", -1);
                if (lTiles < 0)
                {
                    continue;
                }
                int dist = (int)Math.Min(Math.Abs(lTiles - tiles), Math.Abs(lTiles - tilesNew));
                bool bpmOk = Math.Abs(lBpm - bpm) < 0.05;
                bool lenOk = lLen > 0 && Math.Abs(lLen - lenMs) <= Math.Max(500.0, lenMs * 0.01);
                bool songHit = SongMatches(o, songTarget) || SongMatches(o, songTargetRaw) || SongMatches(o, songTargetNoBr);
                if (!songHit && !string.IsNullOrEmpty(audio))
                {
                    foreach (string part in FileNameParts(audio))
                    {
                        if (SongMatches(o, Norm(part)))
                        {
                            songHit = true;
                            break;
                        }
                    }
                }
                bool artistHit = ArtistMatches(o, artistTarget);
                bool creatorSim = CreatorMatches(o, authorTarget);
                int tie = 0;
                if (bpmOk) tie += 4;
                if (songHit) tie += 3;
                if (artistHit) tie += 2;
                if (creatorSim) tie += 1;
                if (lenOk) tie += 2;
                if (lMid == midspin) tie += 1;
                if (lAuto == auto) tie += 1;
                if (Main.Conf.Tuf.DebugLog)
                {
                    Log("TUF cand #" + o["id"] + " tiles=" + lTiles + " dist=" + dist + " bpmOk=" + bpmOk + " lenOk=" + lenOk + " song=" + songHit + " artist=" + artistHit + " creator=" + creatorSim + " tie=" + tie);
                }
                if (!bpmOk)
                {
                    continue;
                }
                bpmCandidates++;
                if (dist < bestDist || (dist == bestDist && tie > bestTie))
                {
                    best = o;
                    bestDist = dist;
                    bestTie = tie;
                }
            }
            if (best == null)
            {
                Log(bpmCandidates == 0 ? "TUF rejected: no candidate with matching BPM" : "TUF rejected: no candidates");
                return false;
            }
            int allow = Math.Max(10, (int)(tiles * 0.04));
            if (bestDist > allow)
            {
                Log("TUF rejected: bestDist=" + bestDist + " allow=" + allow);
                return false;
            }
            JObject b = best;
            Entry e = BuildEntry(b, fp);
            foreach (JToken token in results)
            {
                JObject o = token as JObject;
                if (o != null && IsSameChartVariant(o, b) && SameBaseSong(o, baseSong))
                {
                    AddAlt(o);
                }
            }
            int bestIdx = -1;
            for (int i = 0; i < _alts.Count; i++)
            {
                if (_alts[i].Id == e.Id)
                {
                    bestIdx = i;
                    break;
                }
            }
            if (bestIdx < 0)
            {
                string bsfx = (string)b["suffix"];
                string bsong = (string)b["song"];
                _alts.Insert(0, new AltEntry
                {
                    Id = e.Id,
                    Name = bsong == null ? "" : bsong.Trim(),
                    Suffix = bsfx == null ? "" : bsfx.Trim(),
                    Specials = BuildSpecials(b["tags"])
                });
                if (_alts.Count > 8)
                {
                    _alts.RemoveAt(_alts.Count - 1);
                }
            }
            else if (bestIdx > 0)
            {
                AltEntry first = _alts[bestIdx];
                _alts.RemoveAt(bestIdx);
                _alts.Insert(0, first);
            }
            _entry = e;
            _hasEntry = true;
            _searchDone = true;
            _cache[fp] = e;
            _status = "";
            _ambiguous = _alts.Count > 1;
            if (_ambiguous)
            {
                _altCache[fp] = new List<AltEntry>(_alts);
                Log("TUF multi-version: #" + e.Id + " 匹配到 " + _alts.Count + " 个同曲版本（dist=" + bestDist + " tie=" + bestTie + "），信息框提示去设置里选");
            }
            else
            {
                _altCache.Remove(fp);
            }
            if (e.SongId > 0)
            {
                StartSongQuery(e.SongId);
            }
            Log("TUF matched #" + e.Id + " diff=" + e.DiffName + " base=" + e.BaseScore + " ppBase=" + e.PpBaseScore + " diffBase=" + e.DiffBaseScore + " curve=" + (e.XaccCurveMeta ?? "null") + " path=" + (e.Path ?? "") + " url=" + (e.Url ?? ""));
            return true;
        }

        private static Entry BuildEntry(JObject b, string fp)
        {
            JObject diff = b["difficulty"] as JObject;
            Entry e = new Entry();
            e.Fp = fp;
            e.Id = GetLong(b, "id", 0);
            e.SongId = GetLong(b, "songId", 0);
            e.Song = (string)b["song"];
            e.Artist = (string)b["artist"];
            e.DiffName = diff != null && diff["name"] != null && diff["name"].Type != JTokenType.Null ? (string)diff["name"] : "";
            e.DiffId = diff != null ? (int)GetLong(diff, "id", 0) : 0;
            e.BaseScore = GetDouble(b, "baseScore", 0);
            e.PpBaseScore = GetDouble(b, "ppBaseScore", 0);
            e.DiffBaseScore = diff != null ? GetDouble(diff, "baseScore", 0) : 0;
            JToken curve = b["xaccCurveMeta"];
            e.XaccCurveMeta = curve != null && curve.Type != JTokenType.Null ? curve.ToString() : null;
            e.CheckedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            e.Tiles = (int)GetLong(b, "tilecount", 0);
            JToken nht = b["isNoHoldTap"];
            e.NoHoldTap = nht != null && nht.Type == JTokenType.Boolean && (bool)nht;
            e.Path = CurrentLevelPath();
            e.Url = LevelUrl(e.Id);
            string sfx = (string)b["suffix"];
            e.Suffix = sfx == null ? "" : sfx.Trim();
            e.Specials = BuildSpecials(b["tags"]);
            return e;
        }

        /// <summary>把 TUF 的 tags 数组压成一行「判定限制 · 血条 · 10键限制」这样的短标签；只留限制类标记，玩法 / VFX 噪音全部丢掉。</summary>
        private static string BuildSpecials(JToken tags)
        {
            JArray arr = tags as JArray;
            if (arr == null)
            {
                return "";
            }
            List<string> list = new List<string>();
            foreach (JToken t in arr)
            {
                JObject o = t as JObject;
                if (o == null)
                {
                    continue;
                }
                string label = SpecialLabel((string)o["name"], (string)o["group"]);
                if (!string.IsNullOrEmpty(label) && !list.Contains(label))
                {
                    list.Add(label);
                }
            }
            return string.Join(" · ", list.ToArray());
        }

        /// <summary>单个 tag → 显示用短标签，返回 null 表示这条不显示。</summary>
        private static string SpecialLabel(string name, string group)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            string n = name.ToLowerInvariant();
            if (n.Contains("hp bar") || n.Contains("health bar")) return Main.Tr("HP bar", "血条");
            if (n.Contains("judgement limit") || n.Contains("judgment limit")) return Main.Tr("Judgement limit", "判定限制");
            if (n.Contains("detailed judge")) return Main.Tr("Detailed judge", "详细判定");
            if (n.Contains("timing window")) return Main.Tr("Timing window", "判定窗口缩放");
            if (n.Contains("key limit"))
            {
                StringBuilder num = new StringBuilder();
                for (int i = 0; i < name.Length; i++)
                {
                    if (char.IsDigit(name[i]))
                    {
                        num.Append(name[i]);
                    }
                }
                if (num.Length > 0)
                {
                    return num.ToString() + Main.Tr("-key limit", "键限制");
                }
                return Main.Tr("Variable key limit", "可变键数限制");
            }
            if (n == "hold") return Main.Tr("Hold (DLC)", "长按(DLC)");
            if (n == "multi planet") return Main.Tr("Multi planet (DLC)", "多星球(DLC)");
            if (!string.IsNullOrEmpty(group) && group.ToLowerInvariant() == "required mods")
            {
                return Main.Tr("Needs mod: ", "需模组：") + name;
            }
            return null;
        }

        /// <summary>缓存命中时从 _altCache 恢复「这张谱的其它版本」列表，让提示不依赖这一次真的发了搜索请求。</summary>
        private static void RestoreAlts(string fp)
        {
            _alts.Clear();
            _ambiguous = false;
            if (string.IsNullOrEmpty(fp)) return;
            List<AltEntry> list;
            if (!_altCache.TryGetValue(fp, out list) || list == null) return;
            for (int i = 0; i < list.Count && _alts.Count < 8; i++)
            {
                _alts.Add(list[i]);
            }
            Entry cached;
            bool bound = _cache.TryGetValue(fp, out cached) && cached != null && cached.AltBound;
            _ambiguous = _alts.Count > 1 && !bound;
        }

        /// <summary>记下一个「同一张谱的另一个版本」（按 id 去重、上限 8 个）。</summary>
        private static void AddAlt(JObject o)
        {
            long id = GetLong(o, "id", 0);
            if (id <= 0 || _alts.Count >= 8)
            {
                return;
            }
            for (int i = 0; i < _alts.Count; i++)
            {
                if (_alts[i].Id == id)
                {
                    return;
                }
            }
            string sfx = (string)o["suffix"];
            string nm = (string)o["song"];
            _alts.Add(new AltEntry
            {
                Id = id,
                Name = nm == null ? "" : nm.Trim(),
                Suffix = sfx == null ? "" : sfx.Trim(),
                Specials = BuildSpecials(o["tags"])
            });
        }

        private static void HandleBindResponse(UnityWebRequest req)
        {
            try
            {
                JObject root = JObject.Parse(req.downloadHandler.text);
                JObject lvl = root["level"] as JObject;
                if (lvl == null)
                {
                    _status = Main.Tr("Bind failed", "绑定失败");
                    return;
                }
                if (string.IsNullOrEmpty(_fingerprint))
                {
                    double bpm;
                    int tiles;
                    long lenMs;
                    int auto;
                    int midspin;
                    string song;
                    string artist;
                    string author;
                    string audio;
                    _fingerprint = BuildFingerprint(out bpm, out tiles, out lenMs, out auto, out midspin, out song, out artist, out author, out audio);
                }
                Entry e = BuildEntry(lvl, _fingerprint);
                e.AltBound = true;
                _entry = e;
                _hasEntry = true;
                _searchDone = true;
                _ambiguous = false;
                if (!string.IsNullOrEmpty(_fingerprint))
                {
                    _cache[_fingerprint] = e;
                }
                SaveCache();
                _status = "";
                Log("TUF bound #" + e.Id + " diff=" + e.DiffName);
            }
            catch (Exception ex)
            {
                Main.LogException("Tuf.HandleBindResponse", ex);
                _status = Main.Tr("Bind parse error", "绑定解析失败");
            }
        }

        private static double SpeedMtp(double speed)
        {
            if (speed <= 0 || Math.Abs(speed - 1.0) < 1e-9) return 1;
            if (speed < 1) return 0;
            if (speed < 1.1) return -3.5 * speed + 4.5;
            if (speed < 1.5) return 0.65;
            if (speed < 2) return 0.7 * speed - 0.4;
            return 1;
        }

        private static double MissMtp(int earlyDouble, int tufTiles)
        {
            const double start = 1, end = 50, startDeduc = 10, endDeduc = 50, pwr = 0.7, gmConst = 315, zero = 1.1;
            double miss = earlyDouble;
            if (miss <= 0) return zero;
            double mid = (start + end) / 2, midD = (startDeduc + endDeduc) / 2;
            double e = Math.Max(0, miss - Math.Floor(tufTiles / gmConst));
            if (e <= 0) return 1;
            if (e <= start) return 1 - startDeduc / 100.0;
            if (e <= mid) return 1 - startDeduc / 100.0 - Math.Pow((e - start) / (mid - start), pwr) * (midD - startDeduc) / 100.0;
            if (e <= end) return 1 + Math.Pow((end - e) / (end - mid), pwr) * (endDeduc - midD) / 100.0 - endDeduc / 100.0;
            return 1 - endDeduc / 100.0;
        }

        private static double XaccMultiplier(double xacc, double baseScore, double topMultiplier, double poleOffset)
        {
            double x = xacc * 100;
            if (x < Cutoff * 100) return 1;
            if (x < 100 - 1e-7)
            {
                double span = 1 - Cutoff;
                double t = Math.Max(0, Math.Min(1, (xacc - Cutoff) / span));
                double A = (topMultiplier - 1) * poleOffset * (span + poleOffset) / span;
                double B = 1 - A / (span + poleOffset);
                double denom = topMultiplier - 1;
                double unit = Math.Abs(denom) < 1e-12 ? 0 : (B - A / (span * (t - 1) - poleOffset) - 1) / denom;
                return 1 + (topMultiplier - 1) * unit;
            }
            return -2100.0 / (baseScore + 262.5) + 14.0;
        }

        private static void ResolveCurve(Entry e, out double topMultiplier, out double poleOffset)
        {
            if (e != null && e.CurveParsed)
            {
                topMultiplier = e.CurveTop;
                poleOffset = e.CurvePole;
                return;
            }
            topMultiplier = DefaultTopMultiplier;
            poleOffset = DefaultPoleOffset;
            if (e != null && !string.IsNullOrEmpty(e.XaccCurveMeta))
            {
                try
                {
                    JObject m = JObject.Parse(e.XaccCurveMeta);
                    if (m["poleOffset"] != null) poleOffset = (double)m["poleOffset"];
                    if (m["topMultiplier"] != null) topMultiplier = (double)m["topMultiplier"];
                }
                catch
                {
                }
            }
            if (e != null)
            {
                e.CurveTop = topMultiplier;
                e.CurvePole = poleOffset;
                e.CurveParsed = true;
            }
        }

        private static bool NoHoldTapActive()
        {
            if (Time.realtimeSinceStartup - _holdBehaviorCheckTime > 1f)
            {
                _holdBehaviorCheckTime = Time.realtimeSinceStartup;
                _holdBehaviorNormal = ReadHoldBehaviorNormal();
            }
            if (_holdBehaviorNormal)
            {
                return false;
            }
            return ChartHasHolds();
        }

        /// <summary>长按模式自动识别「这一局实际生效的那一份」。</summary>
        private static bool ReadHoldBehaviorNormal()
        {
            try
            {
                scrController ctrl = scrController.instance;
                if (ctrl != null)
                {
                    return ctrl.strictHoldsSaved;
                }
            }
            catch
            {
            }
            try
            {
                return Persistence.holdBehavior == HoldBehavior.Normal;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>进谱时记一行「这局到底乘不乘 0.95」。</summary>
        private static string NoHoldTapSummary()
        {
            bool active = NoHoldTapActive();
            bool hasHolds = ChartHasHolds();
            return "TUF nohold: holdModeDefault=" + _holdBehaviorNormal
                 + " requireHolding=" + (scrController.instance != null && scrController.instance.requireHolding)
                 + " chartHasHolds=" + hasHolds
                 + " x0.95=" + active;
        }

        private static bool ChartHasHolds()
        {
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return false;
            }
            int cid = ctrl.GetInstanceID();
            if (cid != _hasHoldsOwner)
            {
                _hasHoldsOwner = cid;
                _hasHolds = false;
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm != null && lm.listFloors != null)
                {
                    for (int i = 0; i < lm.listFloors.Count; i++)
                    {
                        scrFloor f = lm.listFloors[i];
                        if (f != null && f.holdLength > -1)
                        {
                            _hasHolds = true;
                            break;
                        }
                    }
                }
            }
            return _hasHolds;
        }

        /// <summary>结算页那一行里的 TUF Score。</summary>
        internal static bool ResultsScore(out string text)
        {
            text = "-";
            try
            {
                if (_entry == null || _entry.Id <= 0)
                {
                    return false;
                }
                if (!ScoreAllowed())
                {
                    text = "×";
                    return true;
                }
                double score;
                double xacc;
                if (!ComputeScore(out score, out xacc))
                {
                    return false;
                }
                text = score.ToString("0.##", CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void LogScoreDiag(string msg)
        {
            if (_scoreDiagLogged)
            {
                return;
            }
            _scoreDiagLogged = true;
            Log("TUF score diag: " + msg);
        }

        internal static int[] GetHitMargins()
        {
            try
            {
                scrController ctrl = scrController.instance;
                if (ctrl != null)
                {
                    scrPlayer p = ctrl.playerOne;
                    if (p != null)
                    {
                        scrMarginTracker mt = p.marginTracker;
                        if (mt != null && mt.hitMarginsCount != null)
                        {
                            return mt.hitMarginsCount;
                        }
                    }
                    else
                    {
                        LogScoreDiag("playerOne null");
                    }
                }
                else
                {
                    LogScoreDiag("controller null");
                }
            }
            catch (Exception e)
            {
                LogScoreDiag("playerOne.marginTracker threw " + e.GetType().Name);
            }
            try
            {
                if (scrMistakesManager.marginTrackers != null && scrMistakesManager.marginTrackers.Length > 0)
                {
                    scrMarginTracker mt = scrMistakesManager.marginTrackers[0];
                    if (mt != null && mt.hitMarginsCount != null)
                    {
                        LogScoreDiag("used static marginTrackers[0]");
                        return mt.hitMarginsCount;
                    }
                }
                LogScoreDiag("static marginTrackers empty");
            }
            catch (Exception e)
            {
                LogScoreDiag("static marginTrackers threw " + e.GetType().Name);
            }
            return null;
        }

        internal static int MarginIndex(string name)
        {
            if (_marginIndex == null)
            {
                _marginIndex = new Dictionary<string, int>();
                string[] names = Enum.GetNames(typeof(HitMargin));
                for (int i = 0; i < names.Length; i++)
                {
                    _marginIndex[names[i]] = i;
                }
            }
            int idx;
            return _marginIndex.TryGetValue(name, out idx) ? idx : -1;
        }

        internal static double HitCount(int[] h, string name)
        {
            int idx = MarginIndex(name);
            return idx >= 0 && idx < h.Length ? h[idx] : 0;
        }

        private static int FullTileCount()
        {
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return 0;
            }
            int cid = ctrl.GetInstanceID();
            if (cid != _fullTilesOwner)
            {
                _fullTilesOwner = cid;
                _fullTiles = 0;
                scrLevelMaker lm = scrLevelMaker.instance;
                if (lm != null && lm.listFloors != null)
                {
                    _fullTiles = lm.listFloors.Count;
                }
            }
            return _fullTiles;
        }

        public static double ResolveScoreSpeed()
        {
            try
            {
                scrConductor con = scrConductor.instance;
                if (con != null && con.song != null && con.song.pitch > 0f)
                {
                    _speedSource = "pitch " + con.song.pitch.ToString("0.###", CultureInfo.InvariantCulture);
                    return con.song.pitch;
                }
            }
            catch
            {
            }
            try
            {
                if (GCS.speedTrialMode && GCS.currentSpeedTrial > 0f)
                {
                    _speedSource = "trial " + GCS.currentSpeedTrial.ToString("0.###", CultureInfo.InvariantCulture);
                    return GCS.currentSpeedTrial;
                }
            }
            catch
            {
            }
            try
            {
                if (ADOBase.isLevelEditor && ADOBase.editor != null && ADOBase.editor.playbackSpeed > 0f)
                {
                    _speedSource = "editor " + ADOBase.editor.playbackSpeed.ToString("0.###", CultureInfo.InvariantCulture);
                    return ADOBase.editor.playbackSpeed;
                }
            }
            catch
            {
            }
            _speedSource = "none 1";
            return 1;
        }

        private static string ScoreSpeedSummary()
        {
            double v = ResolveScoreSpeed();
            return "TUF speed: source=" + _speedSource + " value=" + v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static bool ComputeScore(out double score, out double xacc)
        {
            score = 0;
            xacc = 0;
            if (_entry == null || _entry.Id <= 0) return false;
            int[] h = GetHitMargins();
            if (h == null || h.Length < 7)
            {
                return false;
            }
            double eD = HitCount(h, "TooEarly");
            double eS = HitCount(h, "VeryEarly");
            double eP = HitCount(h, "EarlyPerfect");
            double p = HitCount(h, "Perfect") + HitCount(h, "PerfectMinus") + HitCount(h, "XPerfect") + HitCount(h, "PerfectPlus");
            double lP = HitCount(h, "LatePerfect");
            double lS = HitCount(h, "VeryLate");
            double lD = HitCount(h, "TooLate");
            double total = eD + eS + eP + p + lP + lS + lD;
            _lastHitCount = (int)total;
            if (total <= 0)
            {
                xacc = 0;
            }
            else
            {
                xacc = (p + (eP + lP) * 0.75 + (eS + lS) * 0.4 + (eD + lD) * 0.2) / total;
            }
            int liveTiles = (int)(eS + eP + p + lP + lS);
            int tufTiles = _entry.Tiles > 0 ? _entry.Tiles : FullTileCount();
            if (tufTiles <= 0) tufTiles = liveTiles;
            double speed = ResolveScoreSpeed();
            double topMultiplier, poleOffset;
            ResolveCurve(_entry, out topMultiplier, out poleOffset);
            double baseScore = ResolveBase(xacc, _entry.BaseScore, _entry.PpBaseScore, _entry.DiffBaseScore);
            double s = baseScore * XaccMultiplier(xacc, baseScore, topMultiplier, poleOffset) * SpeedMtp(speed);
            double m = MissMtp((int)eD, tufTiles);
            bool noHoldTap = _entry.NoHoldTap || NoHoldTapActive();
            if (noHoldTap) m *= 0.95;
            score = s * m;
            return true;
        }

        private static bool ScoreAllowed()
        {
            if (Main.Conf.Tuf.IgnoreScoreConditions)
            {
                return true;
            }
            try
            {
                if (GCS.difficulty != Difficulty.Strict)
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
            scrController c = scrController.instance;
            if (c != null && c.noFail && c.playerOne != null && c.playerOne.marginTracker != null)
            {
                int[] h = c.playerOne.marginTracker.hitMarginsCount;
                if (h != null && (HitCount(h, "FailMiss") + HitCount(h, "FailOverload")) > 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static long ExtractId(string input)
        {
            if (string.IsNullOrEmpty(input)) return 0;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < input.Length; i++)
            {
                if (char.IsDigit(input[i])) sb.Append(input[i]);
            }
            long id;
            return sb.Length > 0 && long.TryParse(sb.ToString(), out id) ? id : 0;
        }

        public static void ImportPreset(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return;
            try
            {
                string raw = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                string[] p = raw.Split('\t');
                if (p.Length < 10) return;
                TufSettings s = Main.Conf.Tuf;
                s.Enabled = p[0] == "1";
                s.X = float.Parse(p[1], CultureInfo.InvariantCulture);
                s.Y = float.Parse(p[2], CultureInfo.InvariantCulture);
                s.W = float.Parse(p[3], CultureInfo.InvariantCulture);
                s.H = float.Parse(p[4], CultureInfo.InvariantCulture);
                s.IconScale = float.Parse(p[5], CultureInfo.InvariantCulture);
                s.CacheDays = int.Parse(p[6], CultureInfo.InvariantCulture);
                s.ManualOnly = p[7] == "1";
                s.NoHoldTapMode = int.Parse(p[8], CultureInfo.InvariantCulture);
                // p[9] used to be IconsFolder (removed); the slot is ignored so later fields stay aligned.
                if (p.Length > 10)
                {
                    s.HideWhenUnmatched = p[10] == "1";
                }
                if (p.Length > 11)
                {
                    s.HotkeyCtrl = p[11] == "1";
                }
                if (p.Length > 12)
                {
                    s.HotkeyKeyName = p[12];
                }
                if (p.Length > 13)
                {
                    s.NoHoldTapRequireHolds = p[13] == "1";
                }
                if (p.Length > 14)
                {
                }
                if (p.Length > 15)
                {
                    s.IgnoreScoreConditions = p[15] == "1";
                }
                if (p.Length > 16)
                {
                    s.ShowXacc = p[16] == "1";
                }
                if (p.Length > 17)
                {
                    s.DebugLog = p[17] == "1";
                }
                if (p.Length > 18)
                {
                    s.UseScoreLabel = p[18] == "1";
                }
                if (p.Length > 19)
                {
                    s.ShowVersionHint = p[19] == "1";
                }
                if (p.Length > 20)
                {
                    s.InLevelPicker = p[20] == "1";
                }
                if (p.Length > 21)
                {
                    Main.Conf.TileCountExcludeAuto = p[21] == "1";
                }
            }
            catch (Exception ex)
            {
                if (_entryMod != null) Main.LogException("Tuf.ImportPreset", ex);
            }
        }

    }
}
