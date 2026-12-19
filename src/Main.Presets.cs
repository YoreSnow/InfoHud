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
        // ---------- 预设与分享码 ----------
        // Only v20 is supported; older share codes are rejected.
        private const int PresetV20Numbers = 125;

        private const int PresetV20Strings = 9;

        private static string B64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
        }

        private static bool UnB64(string text, out string value)
        {
            value = "";
            try
            {
                value = Encoding.UTF8.GetString(Convert.FromBase64String(text));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string BuildPresetCode()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("20");
            AppendFloat(sb, Conf.Box1X);
            AppendFloat(sb, Conf.Box1Y);
            AppendFloat(sb, Conf.Box2X);
            AppendFloat(sb, Conf.Box2Y);
            AppendFloat(sb, Conf.Box3X);
            AppendFloat(sb, Conf.Box3Y);
            AppendFloat(sb, Conf.Box4X);
            AppendFloat(sb, Conf.Box4Y);
            AppendFloat(sb, Conf.InfoX);
            AppendFloat(sb, Conf.InfoY);
            AppendFloat(sb, Conf.FontSize);
            AppendFloat(sb, Conf.InfoFontSize);
            AppendFloat(sb, Conf.InfoAuthorFontSize);
            AppendBool(sb, Conf.ShowBox1);
            AppendBool(sb, Conf.ShowBox2);
            AppendBool(sb, Conf.ShowBox3);
            AppendBool(sb, Conf.ShowBox4);
            AppendBool(sb, Conf.ShowInfo);
            AppendBool(sb, Conf.HideGameInfo);
            AppendBool(sb, Conf.Box4Centered);
            AppendFloat(sb, (int)Conf.BarStyle);
            AppendBool(sb, Conf.BarFillFollowLabel);
            AppendColor(sb, Conf.BarFillColor);
            AppendColor(sb, Conf.BarEmptyColor);
            AppendFloat(sb, Conf.BarWidth);
            AppendBool(sb, Conf.JudgeBarEnabled);
            AppendBool(sb, Conf.JudgeBarCentered);
            AppendFloat(sb, Conf.JudgeBarOffsetX);
            AppendFloat(sb, Conf.JudgeBarOffsetY);
            AppendFloat(sb, Conf.JudgeBarScale);
            AppendBool(sb, Conf.Locked);
            AppendBool(sb, Conf.AutoAlign);
            AppendBool(sb, Conf.AutoCenter);
            AppendBool(sb, Conf.AbbreviateBpm);
            AppendFloat(sb, Conf.BoxGap);
            AppendColor(sb, Conf.LabelColor);
            AppendColor(sb, Conf.ValueColor);
            sb.Append('|').Append((int)UILanguage.English);
            AppendBool(sb, Conf.EndTextCongrats);
            AppendBool(sb, Conf.EndTextPerfect);
            AppendBool(sb, Conf.EndTextUseCustom);
            AppendFloat(sb, (int)Conf.HudFontStyle);
            AppendBool(sb, Conf.InfoShadow);
            // ---- 全局框样式（预设风格就是「边缘 / 圆角 / 灰底」这三个开关的组合）----
            AppendBool(sb, Conf.GlobalBox.Border);
            AppendBool(sb, Conf.GlobalBox.Round);
            AppendBool(sb, Conf.GlobalBox.Fill);
            AppendColor(sb, Conf.GlobalBox.BgColor);
            // ---- 玩家框 ----
            AppendBool(sb, Conf.Player.Enabled);
            AppendFloat(sb, Conf.Player.X);
            AppendFloat(sb, Conf.Player.Y);
            AppendFloat(sb, Conf.Player.AvatarSize);
            AppendFloat(sb, Conf.Player.Gap);
            AppendFloat(sb, Conf.Player.FontSize);
            AppendBool(sb, Conf.Player.AvatarRound);
            AppendBool(sb, Conf.Player.NameFollowValue);
            AppendColor(sb, Conf.Player.NameColor);
            AppendBool(sb, Conf.Player.ShowShadow);
            AppendBool(sb, Conf.Player.OnlyInGame);
            AppendBool(sb, Conf.Player.UseSteamName);
            AppendBool(sb, Conf.Player.UseSteamAvatar);
            AppendFloat(sb, Conf.Player.W);
            AppendFloat(sb, Conf.Player.H);
            // ---- 采样模式 + 判定统计框 + 时间框 + 回放开关 ----
            AppendFloat(sb, (int)Conf.SamplingMode);
            AppendBool(sb, Conf.Judge.Enabled);
            AppendFloat(sb, Conf.Judge.X);
            AppendFloat(sb, Conf.Judge.Y);
            AppendBool(sb, Conf.Judge.Vertical);
            AppendFloat(sb, Conf.Judge.DotSize);
            AppendFloat(sb, Conf.Judge.Gap);
            AppendFloat(sb, Conf.Judge.InnerGap);
            AppendFloat(sb, Conf.Judge.FontSize);
            AppendBool(sb, Conf.Judge.Round);
            AppendColor(sb, Conf.Judge.BgColor);
            AppendFloat(sb, Conf.Judge.W);
            AppendFloat(sb, Conf.Judge.H);
            AppendColor(sb, Conf.Judge.TextColor);
            AppendBool(sb, Conf.Judge.TextFollowValue);
            AppendBool(sb, Conf.Time.Enabled);
            AppendFloat(sb, Conf.Time.X);
            AppendFloat(sb, Conf.Time.Y);
            AppendBool(sb, Conf.Time.ShowZone);
            AppendBool(sb, Conf.Time.OnlyInGame);
            AppendFloat(sb, Conf.Time.FontSize);
            AppendFloat(sb, Conf.Time.W);
            AppendFloat(sb, Conf.Time.H);
            AppendBool(sb, Conf.Replay.Enabled);
            // ---- 进谱滑入 ----
            AppendBool(sb, Conf.SlideIn);
            AppendFloat(sb, Conf.SlideInMs);
            // ---- 结算页附加行（平均心率 / 通过时间 / TUF Score）+ 结算文本 Y 偏移 ----
            AppendBool(sb, Conf.EndResultsEnabled);
            AppendFloat(sb, Conf.EndResultsY);
            // ---- 结算行标签色 / 数值色（默认白色）----
            AppendColor(sb, Conf.EndResultsLabelColor);
            AppendColor(sb, Conf.EndResultsValueColor);
            // ---- 滑出动画 + HUD 全关时判定条归位 ----
            AppendBool(sb, Conf.SlideOut);
            AppendFloat(sb, Conf.SlideOutMs);
            AppendBool(sb, Conf.JudgeBarRestoreWhenHidden);
            sb.Append('|').Append(B64(""));
            sb.Append('|').Append(B64(""));
            sb.Append('|').Append(B64(""));
            sb.Append('|').Append(B64(""));
            sb.Append('|').Append(B64(""));
            sb.Append('|').Append(Tuf.ExportPreset());
            sb.Append('|').Append(Hr.ExportPreset());
            sb.Append('|').Append(Lyrics.ExportPreset());
            // ---- 直播弹幕框（第 9 个字符串位）----
            sb.Append('|').Append(Live.ExportPreset());
            return "IH1" + Convert.ToBase64String(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        private static bool TryApplyPresetCode(string code, out string error)
        {
            error = Tr("Invalid preset code", "预设码无效");
            if (Meow.Active)
            {
                return false;
            }
            if (string.IsNullOrEmpty(code))
            {
                return false;
            }
            code = code.Trim();
            if (!code.StartsWith("IH1", StringComparison.Ordinal))
            {
                return false;
            }
            string raw;
            try
            {
                raw = Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(3)));
            }
            catch
            {
                return false;
            }
            string[] parts = raw.Split('|');
            int version;
            if (parts.Length < 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out version))
            {
                return false;
            }
            // Only v20 is accepted; older formats may contain identity fields.
            if (version != 20)
            {
                error = Tr("Old share codes are no longer supported. Please generate a new one with the current version.",
                           "旧版分享码已不再支持，请在当前版本重新生成分享码。");
                return false;
            }
            int numbers = PresetV20Numbers;
            int strings = PresetV20Strings;
            if (parts.Length != 1 + numbers + strings)
            {
                return false;
            }
            float[] values = new float[numbers + 1];
            for (int i = 0; i <= numbers; i++)
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                {
                    return false;
                }
            }
            int b = 1 + numbers;
            // The first five strings are placeholders for identity fields; validate only.
            string ignored;
            for (int i = 0; i < 5; i++)
            {
                if (!UnB64(parts[b + i], out ignored))
                {
                    return false;
                }
            }
            // Module segments stay Base64; each importer decodes its own part.
            string tufPreset = parts[b + 5];
            string hrPreset = parts[b + 6];
            string lyricsPreset = parts[b + 7];
            string livePreset = parts[b + 8];
            string check;
            for (int i = 5; i < strings; i++)
            {
                if (!UnB64(parts[b + i], out check))
                {
                    return false;
                }
            }

            Conf.Box1X = values[1];
            Conf.Box1Y = values[2];
            Conf.Box2X = values[3];
            Conf.Box2Y = values[4];
            Conf.Box3X = values[5];
            Conf.Box3Y = values[6];
            Conf.Box4X = values[7];
            Conf.Box4Y = values[8];
            Conf.InfoX = values[9];
            Conf.InfoY = values[10];
            Conf.FontSize = Mathf.Clamp(values[11], 10f, 40f);
            Conf.InfoFontSize = Mathf.Clamp(values[12], 8f, 100f);
            Conf.InfoAuthorFontSize = Mathf.Clamp(values[13], 8f, 100f);
            Conf.ShowBox1 = values[14] > 0.5f;
            Conf.ShowBox2 = values[15] > 0.5f;
            Conf.ShowBox3 = values[16] > 0.5f;
            Conf.ShowBox4 = values[17] > 0.5f;
            Conf.ShowInfo = values[18] > 0.5f;
            Conf.HideGameInfo = values[19] > 0.5f;
            Conf.Box4Centered = values[20] > 0.5f;
            int barStyle = Mathf.Clamp((int)values[21], 0, 3);
            Conf.BarStyle = (BarStyle)barStyle;
            Conf.BarFillFollowLabel = values[22] > 0.5f;
            Conf.BarFillColor = new Color(Mathf.Clamp01(values[23]), Mathf.Clamp01(values[24]), Mathf.Clamp01(values[25]), Mathf.Clamp01(values[26]));
            Conf.BarEmptyColor = new Color(Mathf.Clamp01(values[27]), Mathf.Clamp01(values[28]), Mathf.Clamp01(values[29]), Mathf.Clamp01(values[30]));
            Conf.BarWidth = Mathf.Clamp(values[31], 40f, 1000f);
            Conf.JudgeBarEnabled = values[32] > 0.5f;
            Conf.JudgeBarCentered = values[33] > 0.5f;
            Conf.JudgeBarOffsetX = values[34];
            Conf.JudgeBarOffsetY = values[35];
            Conf.JudgeBarScale = Mathf.Clamp(values[36], 0.25f, 4f);
            Conf.Locked = values[37] > 0.5f;
            Conf.AutoAlign = values[38] > 0.5f;
            Conf.AutoCenter = values[39] > 0.5f;
            Conf.AbbreviateBpm = values[40] > 0.5f;
            Conf.BoxGap = Mathf.Clamp(values[41], 0f, 1000f);
            Conf.LabelColor = new Color(Mathf.Clamp01(values[42]), Mathf.Clamp01(values[43]), Mathf.Clamp01(values[44]), Mathf.Clamp01(values[45]));
            Conf.ValueColor = new Color(Mathf.Clamp01(values[46]), Mathf.Clamp01(values[47]), Mathf.Clamp01(values[48]), Mathf.Clamp01(values[49]));
            Conf.EndTextCongrats = values[51] > 0.5f;
            Conf.EndTextPerfect = values[52] > 0.5f;
            Conf.EndTextUseCustom = values[53] > 0.5f;
            Tuf.ImportPreset(tufPreset);
            Hr.ImportPreset(hrPreset);
            Lyrics.ImportPreset(lyricsPreset);
            Live.ImportPreset(livePreset);
            Conf.HudFontStyle = (FontStyle)Mathf.Clamp((int)values[54], 0, 3);
            Conf.InfoShadow = values[55] > 0.5f;
            Conf.GlobalBox.Border = values[56] > 0.5f;
            Conf.GlobalBox.Round = values[57] > 0.5f;
            Conf.GlobalBox.Fill = values[58] > 0.5f;
            Conf.GlobalBox.BgColor = new Color(Mathf.Clamp01(values[59]), Mathf.Clamp01(values[60]), Mathf.Clamp01(values[61]), Mathf.Clamp01(values[62]));
            Conf.Player.Enabled = values[63] > 0.5f;
            Conf.Player.X = values[64];
            Conf.Player.Y = values[65];
            Conf.Player.AvatarSize = Mathf.Clamp(values[66], 8f, 512f);
            Conf.Player.Gap = Mathf.Clamp(values[67], 0f, 200f);
            Conf.Player.FontSize = Mathf.Clamp((int)values[68], 0, 100);
            Conf.Player.AvatarRound = values[69] > 0.5f;
            Conf.Player.NameFollowValue = values[70] > 0.5f;
            Conf.Player.NameColor = new Color(Mathf.Clamp01(values[71]), Mathf.Clamp01(values[72]), Mathf.Clamp01(values[73]), Mathf.Clamp01(values[74]));
            Conf.Player.ShowShadow = values[75] > 0.5f;
            Conf.Player.OnlyInGame = values[76] > 0.5f;
            Conf.Player.UseSteamName = values[77] > 0.5f;
            Conf.Player.UseSteamAvatar = values[78] > 0.5f;
            Conf.Player.W = values[79];
            Conf.Player.H = values[80];
            SyncBoxStylePreset();
            _roundAvatarKey = "";
            _steamAvatarNote = "";
            Conf.SamplingMode = (SamplingMode)Mathf.Clamp((int)values[81], 0, 1);
            Conf.Judge.Enabled = values[82] > 0.5f;
            Conf.Judge.X = values[83];
            Conf.Judge.Y = values[84];
            Conf.Judge.Vertical = values[85] > 0.5f;
            Conf.Judge.DotSize = Mathf.Clamp(values[86], 4f, 64f);
            Conf.Judge.Gap = Mathf.Clamp(values[87], 0f, 64f);
            Conf.Judge.InnerGap = Mathf.Clamp(values[88], 0f, 64f);
            Conf.Judge.FontSize = Mathf.Clamp((int)values[89], 0, 100);
            Conf.Judge.Round = values[90] > 0.5f;
            Conf.Judge.BgColor = new Color(Mathf.Clamp01(values[91]), Mathf.Clamp01(values[92]), Mathf.Clamp01(values[93]), Mathf.Clamp01(values[94]));
            Conf.Judge.W = Mathf.Clamp(values[95], 0f, 800f);
            Conf.Judge.H = Mathf.Clamp(values[96], 0f, 400f);
            Conf.Judge.TextColor = new Color(Mathf.Clamp01(values[97]), Mathf.Clamp01(values[98]), Mathf.Clamp01(values[99]), Mathf.Clamp01(values[100]));
            Conf.Judge.TextFollowValue = values[101] > 0.5f;
            Conf.Time.Enabled = values[102] > 0.5f;
            Conf.Time.X = values[103];
            Conf.Time.Y = values[104];
            Conf.Time.ShowZone = values[105] > 0.5f;
            Conf.Time.OnlyInGame = values[106] > 0.5f;
            Conf.Time.FontSize = Mathf.Clamp((int)values[107], 8, 100);
            Conf.Time.W = Mathf.Clamp(values[108], 0f, 800f);
            Conf.Time.H = Mathf.Clamp(values[109], 0f, 400f);
            Conf.Replay.Enabled = values[110] > 0.5f;
            Conf.SlideIn = values[111] > 0.5f;
            Conf.SlideInMs = Mathf.Clamp((int)values[112], 120, 2000);
            Conf.EndResultsEnabled = values[113] > 0.5f;
            Conf.EndResultsY = Mathf.Clamp(Mathf.Round(values[114]), -300f, 300f);
            Conf.EndResultsLabelColor = new Color(Mathf.Clamp01(values[115]), Mathf.Clamp01(values[116]), Mathf.Clamp01(values[117]), Mathf.Clamp01(values[118]));
            Conf.EndResultsValueColor = new Color(Mathf.Clamp01(values[119]), Mathf.Clamp01(values[120]), Mathf.Clamp01(values[121]), Mathf.Clamp01(values[122]));
            Conf.SlideOut = values[123] > 0.5f;
            Conf.SlideOutMs = Mathf.Clamp((int)values[124], 80, 2000);
            Conf.JudgeBarRestoreWhenHidden = values[125] > 0.5f;
            error = null;
            return true;
        }

        // ---------- 命名预设（Mods/InfoHud/Presets/*.ihp，内容就是一段分享码文本） ----------

        private static readonly UTF8Encoding PresetUtf8 = new UTF8Encoding(false);

        private static string PresetDirPath
        {
            get { return _entry != null ? Path.Combine(_entry.Path, "Presets") : null; }
        }

        private static string PresetLabel(string path)
        {
            try
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            catch
            {
                return path ?? "";
            }
        }

        /// <summary>预设名 → 文件名（去掉路径非法字符，限长 48）。</summary>
        private static string PresetFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "";
            }
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            string trimmed = name.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            }
            string s = sb.ToString().Trim();
            if (s.Length > 48)
            {
                s = s.Substring(0, 48).Trim();
            }
            return s;
        }

        internal static void ReloadPresetList()
        {
            _presetListAt = Time.realtimeSinceStartup;
            _presetFiles.Clear();
            try
            {
                string dir = PresetDirPath;
                if (string.IsNullOrEmpty(dir))
                {
                    return;
                }
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    return;
                }
                string[] files = Directory.GetFiles(dir, "*.ihp");
                for (int i = 0; i < files.Length; i++)
                {
                    _presetFiles.Add(files[i]);
                }
                _presetFiles.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception e)
            {
                if (_entry != null)
                {
                    Main.LogException("ReloadPresetList", e);
                }
            }
        }

        /// <summary>已保存的预设名字，逗号分隔。</summary>
        public static string PresetSummary
        {
            get
            {
                try
                {
                    if (_presetListAt < 0f || Time.realtimeSinceStartup - _presetListAt > 2f)
                    {
                        ReloadPresetList();
                    }
                    if (_presetFiles.Count == 0)
                    {
                        return Tr("(none)", "（空）");
                    }
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < _presetFiles.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(", ");
                        }
                        sb.Append(PresetLabel(_presetFiles[i]));
                    }
                    return sb.ToString();
                }
                catch
                {
                    return "";
                }
            }
        }

        internal static bool SavePreset(string name)
        {
            return SavePreset(name, false);
        }

        /// <summary>保存预设。</summary>
        internal static bool SavePreset(string name, bool overwrite)
        {
            string clean = PresetFileName(name);
            if (clean.Length == 0)
            {
                clean = NextPresetName();
            }
            if (!overwrite)
            {
                clean = UniquePresetName(clean);
            }
            try
            {
                string dir = PresetDirPath;
                if (string.IsNullOrEmpty(dir))
                {
                    return false;
                }
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, clean + ".ihp"), BuildPresetCode(), PresetUtf8);
                Conf.PresetName = clean;
                ReloadPresetList();
                _presetMessage = Tr("Preset saved: ", "预设已保存：") + clean;
                return true;
            }
            catch (Exception e)
            {
                _presetMessage = Tr("Save failed: ", "保存失败：") + e.Message;
                return false;
            }
        }

        /// <summary>给一个没被占用的名字：baseName 空着就直接用它，占了才试 baseName 2 / 3 …。</summary>
        private static string UniquePresetName(string baseName)
        {
            string dir = PresetDirPath;
            if (string.IsNullOrEmpty(dir))
            {
                return baseName;
            }
            if (!File.Exists(Path.Combine(dir, baseName + ".ihp")))
            {
                return baseName;
            }
            for (int i = 2; i < 1000; i++)
            {
                string candidate = baseName + " " + i.ToString(CultureInfo.InvariantCulture);
                if (!File.Exists(Path.Combine(dir, candidate + ".ihp")))
                {
                    return candidate;
                }
            }
            return baseName + " " + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
        }

        /// <summary>名字留空时自动起「预设 N」——取第一个还没被占用的编号。</summary>
        private static string NextPresetName()
        {
            string dir = PresetDirPath;
            string prefix = Zh ? "预设 " : "Preset ";
            for (int i = 1; i < 1000; i++)
            {
                string name = prefix + i.ToString(CultureInfo.InvariantCulture);
                if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, name + ".ihp")))
                {
                    return name;
                }
            }
            return prefix + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
        }

        /// <summary>给已保存的预设改名（只改文件名，内容不动）。</summary>
        internal static bool RenamePresetFile(string path, string newName)
        {
            string clean = PresetFileName(newName);
            if (clean.Length == 0)
            {
                _presetMessage = Tr("Type the new name first.", "先填新名字。");
                return false;
            }
            try
            {
                string dir = PresetDirPath;
                if (string.IsNullOrEmpty(dir))
                {
                    return false;
                }
                string target = Path.Combine(dir, clean + ".ihp");
                if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (File.Exists(target))
                {
                    _presetMessage = Tr("A preset with that name already exists.", "已经有同名预设了。");
                    return false;
                }
                if (!File.Exists(path))
                {
                    _presetMessage = Tr("This preset file is gone.", "这个预设文件不见了。");
                    return false;
                }
                File.Move(path, target);
                Conf.PresetName = clean;
                ReloadPresetList();
                _presetMessage = Tr("Renamed to ", "已改名为 ") + clean;
                return true;
            }
            catch (Exception e)
            {
                _presetMessage = Tr("Rename failed: ", "改名失败：") + e.Message;
                return false;
            }
        }

        internal static bool ApplyPresetFile(string path)
        {
            try
            {
                string code = File.ReadAllText(path, Encoding.UTF8);
                string error;
                if (!TryApplyPresetCode(code, out error))
                {
                    _presetMessage = error;
                    return false;
                }
                if (_entry != null)
                {
                    Conf.Save(_entry);
                }
                _colorsInit = false;
                _uiLang = (UILanguage)(-1);
                _presetMessage = Tr("Preset applied: ", "预设已应用：") + PresetLabel(path);
                return true;
            }
            catch (Exception e)
            {
                _presetMessage = Tr("Apply failed: ", "应用失败：") + e.Message;
                return false;
            }
        }

        internal static bool ExportPresetCode(string path)
        {
            try
            {
                string code = File.ReadAllText(path, Encoding.UTF8).Trim();
                if (string.IsNullOrEmpty(code))
                {
                    _presetMessage = Tr("This preset file is empty.", "这个预设文件是空的。");
                    return false;
                }
                GUIUtility.systemCopyBuffer = code;
                _exportCode = code;
                _presetMessage = Tr("Share code copied: ", "分享码已复制：") + PresetLabel(path);
                return true;
            }
            catch (Exception e)
            {
                _presetMessage = Tr("Copy failed: ", "复制失败：") + e.Message;
                return false;
            }
        }

        internal static bool DeletePresetFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                ReloadPresetList();
                _presetMessage = Tr("Preset deleted: ", "预设已删除：") + PresetLabel(path);
                return true;
            }
            catch (Exception e)
            {
                _presetMessage = Tr("Delete failed: ", "删除失败：") + e.Message;
                return false;
            }
        }

        /// <summary>应用 / 导入输入框里那段分享码；alsoSave = 同时存成命名预设。</summary>
        internal static bool ApplyImportCode(bool alsoSave)
        {
            if (Meow.Active) return false;
            if (Meow.IsTriggerCode(Conf.PresetImportCode))
            {
                Meow.Enter();
                _presetMessage = "";
                return true;
            }
            string error;
            if (!TryApplyPresetCode(Conf.PresetImportCode, out error))
            {
                _presetMessage = error;
                return false;
            }
            if (_entry != null)
            {
                Conf.Save(_entry);
            }
            _colorsInit = false;
            _uiLang = (UILanguage)(-1);
            _presetMessage = Tr("Preset applied", "预设已应用");
            if (alsoSave)
            {
                string name = PresetFileName(Conf.PresetName);
                if (name.Length == 0)
                {
                    name = "imported-" + DateTime.Now.ToString("MMdd-HHmm", CultureInfo.InvariantCulture);
                }
                SavePreset(name);
                _presetMessage = Tr("Imported and saved as ", "已导入并保存为 ") + name;
            }
            return true;
        }

        public static bool SavePresetFromName()
        {
            return SavePreset(Conf.PresetName, false);
        }

        /// <summary>覆盖同名的那个预设。</summary>
        public static bool OverwritePresetFromName()
        {
            return SavePreset(Conf.PresetName, true);
        }

        /// <summary>套用 Conf.PresetName 指定的预设。</summary>
        public static bool ApplyPresetFromName()
        {
            string name = PresetFileName(Conf.PresetName);
            string dir = PresetDirPath;
            if (name.Length == 0 || string.IsNullOrEmpty(dir))
            {
                _presetMessage = Tr("Type the preset name first.", "先填预设名字。");
                return false;
            }
            string path = Path.Combine(dir, name + ".ihp");
            if (!File.Exists(path))
            {
                _presetMessage = Tr("No such preset: ", "没有这个预设：") + name;
                return false;
            }
            return ApplyPresetFile(path);
        }

        public static bool DeletePresetFromName()
        {
            string name = PresetFileName(Conf.PresetName);
            string dir = PresetDirPath;
            if (name.Length == 0 || string.IsNullOrEmpty(dir))
            {
                _presetMessage = Tr("Type the preset name first.", "先填预设名字。");
                return false;
            }
            string path = Path.Combine(dir, name + ".ihp");
            if (!File.Exists(path))
            {
                _presetMessage = Tr("No such preset: ", "没有这个预设：") + name;
                return false;
            }
            return DeletePresetFile(path);
        }

        /// <summary>把 Conf.PresetName 指定的预设导出成分享码（复制到剪贴板）。</summary>
        public static bool CopyPresetCodeFromName()
        {
            string name = PresetFileName(Conf.PresetName);
            string dir = PresetDirPath;
            if (name.Length == 0 || string.IsNullOrEmpty(dir))
            {
                _presetMessage = Tr("Type the preset name first.", "先填预设名字。");
                return false;
            }
            string path = Path.Combine(dir, name + ".ihp");
            if (!File.Exists(path))
            {
                _presetMessage = Tr("No such preset: ", "没有这个预设：") + name;
                return false;
            }
            return ExportPresetCode(path);
        }

        /// <summary>把输入框里的分享码应用并保存成预设。</summary>
        public static bool ImportPresetCodeAsPreset()
        {
            return ApplyImportCode(true);
        }

        /// <summary>重新扫描 Presets 目录。</summary>
        public static void ReloadPresetListFromUi()
        {
            ReloadPresetList();
        }

        private static void AppendFloat(StringBuilder sb, float value)
        {
            sb.Append('|').Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void AppendBool(StringBuilder sb, bool value)
        {
            sb.Append('|').Append(value ? '1' : '0');
        }

        private static void AppendColor(StringBuilder sb, Color color)
        {
            AppendFloat(sb, color.r);
            AppendFloat(sb, color.g);
            AppendFloat(sb, color.b);
            AppendFloat(sb, color.a);
        }

    }
}
