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
        /// <summary>谱子的身份 key =「格子数 | BPM | 旋转数」。</summary>
        private static string BuildLevelKey(scrLevelMaker lm, float mapTotal)
        {
            if (scnGame.instance == null || scnGame.instance.levelData == null || lm.listFloors.Count == 0 || mapTotal <= 0f)
            {
                return "";
            }
            LevelData data = scnGame.instance.levelData;
            double totalAngle = 0.0;
            for (int i = 0; i < lm.listFloors.Count; i++)
            {
                scrFloor floor = lm.listFloors[i];
                if (floor != null)
                {
                    totalAngle += floor.angleLength;
                }
            }
            double rotations = totalAngle / (Math.PI * 2.0);
            return lm.listFloors.Count
                 + "|" + data.bpm.ToString("0.###", CultureInfo.InvariantCulture)
                 + "|" + rotations.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Tiles 行的新口径（= TUF 的「物量」）。</summary>
        private static bool TryGetJudgedTileCounts(out int passed, out int total)
        {
            passed = 0;
            total = 0;
            scrLevelMaker lm = scrLevelMaker.instance;
            scrController ctrl = scrController.instance;
            if (lm == null || ctrl == null || lm.listFloors == null)
            {
                return false;
            }
            List<scrFloor> floors = lm.listFloors;
            int count = floors.Count;
            if (count <= 1)
            {
                return false;
            }
            bool excludeAuto = Conf != null && Conf.TileCountExcludeAuto;
            int owner = ctrl.GetInstanceID();
            if (_judgedPrefix == null || _judgedPrefixOwner != owner || _judgedPrefixFloors != count
                || _judgedPrefixExcludeAuto != (excludeAuto ? 1 : 0))
            {
                int[] prefix = new int[count];
                int running = 0;
                for (int i = 1; i < count; i++)
                {
                    scrFloor floor = floors[i];
                    if (floor != null && !floor.midSpin && !(excludeAuto && floor.auto))
                    {
                        running++;
                    }
                    prefix[i] = running;
                }
                _judgedPrefix = prefix;
                _judgedPrefixOwner = owner;
                _judgedPrefixFloors = count;
                _judgedPrefixExcludeAuto = excludeAuto ? 1 : 0;
            }
            int seq = ctrl.currentSeqID;
            if (seq < 0)
            {
                seq = 0;
            }
            if (seq >= count)
            {
                seq = count - 1;
            }
            passed = _judgedPrefix[seq];
            total = _judgedPrefix[count - 1];
            return total > 0;
        }

        private static void UpdateAttempts(string levelKey)
        {
            if (string.IsNullOrEmpty(levelKey))
            {
                return;
            }
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return;
            }
            int controllerId = ctrl.GetInstanceID();
            States st = ctrl.state;
            bool count = false;
            bool resetState = false;
            if (controllerId != _lastControllerId)
            {
                _lastControllerId = controllerId;
                _attemptKey = levelKey;
                count = true;
                resetState = true;
            }
            else if (levelKey != _attemptKey)
            {
                _attemptKey = levelKey;
                count = true;
                resetState = true;
            }
            else if (st == States.Start && _lastState != States.Start)
            {
                count = true;
            }
            _lastState = resetState ? States.Start : st;
            if (!count)
            {
                return;
            }
            bool fromStart = GCS.checkpointNum == 0;
            AttemptEntry entry = null;
            if (!_attempts.TryGetValue(levelKey, out entry))
            {
                entry = new AttemptEntry { Key = levelKey };
                _attempts[levelKey] = entry;
            }
            entry.Count++;
            if (fromStart)
            {
                entry.FromStart++;
            }
            _lastAttempt = -1;
            _lastAttemptFromStart = -1;
            SaveAttempts();
        }

        private static bool TryMigrateLegacyKey(string key, out string newKey)
        {
            newKey = key;
            string[] parts = key.Split('|');
            if (parts.Length != 5)
            {
                return false;
            }
            float parsed;
            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || !float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }
            newKey = parts[2] + "|" + parts[1] + "|" + parts[4];
            return true;
        }

        private static void LoadAttempts()
        {
            string path = Path.Combine(_entry.Path, "Attempts.xml");
            if (!File.Exists(path))
            {
                return;
            }
            AttemptStore store;
            try
            {
                store = ReadAttemptStore(path);
            }
            catch (Exception e)
            {
                Main.LogException("LoadAttempts", e);
                BackupBrokenAttempts(path);
                return;
            }
            if (store == null || store.Entries == null)
            {
                return;
            }
            bool migrated = false;
            foreach (AttemptEntry entry in store.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Key))
                {
                    continue;
                }
                string newKey;
                if (TryMigrateLegacyKey(entry.Key, out newKey))
                {
                    _entry.Logger.Log("Attempts: migrated " + entry.Key + " -> " + newKey);
                    entry.Key = newKey;
                    migrated = true;
                }
                AttemptEntry existing;
                if (_attempts.TryGetValue(entry.Key, out existing))
                {
                    existing.Count += entry.Count;
                    existing.FromStart += entry.FromStart;
                    migrated = true;
                }
                else
                {
                    _attempts[entry.Key] = entry;
                }
            }
            if (migrated)
            {
                SaveAttempts();
            }
            _entry.Logger.Log("Attempts: loaded " + _attempts.Count + " entries");
        }

        /// <summary>读 Attempts.xml。</summary>
        private static AttemptStore ReadAttemptStore(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            XmlSerializer serializer = new XmlSerializer(typeof(AttemptStore));
            bool utf16 = bytes.Length >= 2
                && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF));
            if (utf16)
            {
                using (MemoryStream stream = new MemoryStream(bytes, false))
                {
                    return (AttemptStore)serializer.Deserialize(stream);
                }
            }
            string text = new UTF8Encoding(false).GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text.Substring(1);
            }
            text = text.Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"")
                       .Replace("encoding='utf-16'", "encoding='utf-8'");
            using (StringReader reader = new StringReader(text))
            {
                return (AttemptStore)serializer.Deserialize(reader);
            }
        }

        private static void BackupBrokenAttempts(string path)
        {
            try
            {
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string backup = path + ".broken-" + stamp;
                File.Copy(path, backup, false);
                _entry.Logger.Log(Main.DetailedLogEnabled
                    ? "Attempts: unreadable file backed up to " + backup
                    : "Attempts: unreadable file backed up");
            }
            catch (Exception e)
            {
                Main.LogException("BackupBrokenAttempts", e);
            }
        }

        private static void SaveAttempts()
        {
            try
            {
                AttemptStore store = new AttemptStore();
                foreach (KeyValuePair<string, AttemptEntry> pair in _attempts)
                {
                    pair.Value.Key = pair.Key;
                    store.Entries.Add(pair.Value);
                }
                Utf8StringWriter sw = new Utf8StringWriter();
                new XmlSerializer(typeof(AttemptStore)).Serialize(sw, store);
                SafeIo.WriteAllText(Path.Combine(_entry.Path, "Attempts.xml"), sw.ToString());
            }
            catch (Exception e)
            {
                Main.LogException("SaveAttempts", e);
            }
        }

        /// <summary>XmlSerializer 按 StringWriter.Encoding 写 XML 声明。</summary>
        private sealed class Utf8StringWriter : StringWriter
        {
            internal Utf8StringWriter()
                : base(CultureInfo.InvariantCulture)
            {
            }

            public override Encoding Encoding
            {
                get { return System.Text.Encoding.UTF8; }
            }
        }

    }
}
