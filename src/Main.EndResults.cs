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
        private static void ApplyEndTexts()
        {
            if (!Conf.EndTextCongrats && !Conf.EndTextPerfect)
            {
                return;
            }
            scrController ctrl = scrController.instance;
            if (ctrl == null)
            {
                return;
            }
            string text = Conf.EndTextUseCustom ? (Conf.EndTextCustom ?? "") : _infoLine1;
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string applied = Meow.Apply(text);
            int cid = ctrl.GetInstanceID();
            if (cid == _endTextOwner && applied == _endTextApplied)
            {
                return;
            }
            _endTextOwner = cid;
            _endTextApplied = applied;
            if (Conf.EndTextCongrats)
            {
                ctrl.customTxtCongrats = applied;
            }
            if (Conf.EndTextPerfect)
            {
                ctrl.customTxtPurePerfect = applied;
            }
        }

        // ---------- 结算页附加行 ----------

        private static void TickEndResults()
        {
            try
            {
                ApplyEndResults();
            }
            catch (Exception e)
            {
                if (!_endErrorLogged)
                {
                    _endErrorLogged = true;
                    Main.LogException("TickEndResults", e);
                }
            }
        }

        private static void ApplyEndResults()
        {
            scrController ctrl = scrController.instance;
            DetailedResults results = ctrl != null ? ctrl.detailedResults : null;
            Text text = results != null ? results.textComponent : null;
            if (text == null || !text.gameObject.activeInHierarchy || string.IsNullOrEmpty(text.text))
            {
                RestoreEndResults();
                return;
            }

            if (!_endShown || _endText != text)
            {
                if (_endShown)
                {
                    RestoreEndResults();
                }
                _endShown = true;
                _endText = text;
                _endApplied = false;
                _endBase = "";
                _endWritten = "";
                _endClock = ClockText();
                try
                {
                    _endBasePosY = text.rectTransform.anchoredPosition.y;
                    _endBaseSizeY = text.rectTransform.sizeDelta.y;
                    _endBaseOverflow = text.verticalOverflow;
                    _endGeometrySaved = true;
                }
                catch
                {
                    _endGeometrySaved = false;
                }
            }

            string cur = text.text;
            if (!_endApplied || cur != _endWritten)
            {
                _endBase = cur;
                _endApplied = false;
            }

            string body = Conf.EndResultsEnabled ? BuildEndResultsLine() : "";
            if (body.Length > 0)
            {
                string want = _endBase + "\n" + Meow.Apply(body);
                if (!_endApplied || want != _endWritten)
                {
                    _endWritten = want;
                    _endApplied = true;
                    try { text.verticalOverflow = VerticalWrapMode.Overflow; }
                    catch { }
                    text.text = want;
                    EnsureEndTextHeight(text);
                }
            }
            else if (_endApplied)
            {
                _endApplied = false;
                _endWritten = "";
                text.text = _endBase;
                RestoreEndTextBox(text);
            }

            ApplyEndResultsOffset(text);
        }

        /// <summary>「平均心率: 128 通过时间: 17:14:52 TUF Score: 38.67」。</summary>
        private static string BuildEndResultsLine()
        {
            int avg;
            string bpm = Hr.ResultsAverageBpm(out avg) ? avg.ToString(CultureInfo.InvariantCulture) : "-";
            string clock = string.IsNullOrEmpty(_endClock) ? ClockText() : _endClock;
            string score;
            if (!Tuf.ResultsScore(out score))
            {
                score = "-";
            }
            string gap = "     ";
            return EndResultsLabel(Tr("Avg HR", "平均心率") + ": ") + EndResultsValue(bpm)
                + gap + EndResultsLabel(Tr("Clear time", "通过时间") + ": ") + EndResultsValue(clock)
                + gap + EndResultsLabel("TUF Score: ") + EndResultsValue(score);
        }

        private static string RgbHex(Color c)
        {
            return "#"
                + Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255).ToString("X2", CultureInfo.InvariantCulture)
                + Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255).ToString("X2", CultureInfo.InvariantCulture)
                + Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255).ToString("X2", CultureInfo.InvariantCulture);
        }

        private static string EndResultsLabel(string text)
        {
            return "<color=" + RgbHex(Conf.EndResultsLabelColor) + ">" + text + "</color>";
        }

        private static string EndResultsValue(string text)
        {
            return "<color=" + RgbHex(Conf.EndResultsValueColor) + ">" + text + "</color>";
        }

        /// <summary>多了一行之后把 Text 的矩形补够，免得被 verticalOverflow 裁掉。</summary>
        private static void EnsureEndTextHeight(Text text)
        {
            try
            {
                float need = text.preferredHeight + 4f;
                RectTransform rt = text.rectTransform;
                float have = rt.rect.height;
                if (need > have + 0.5f)
                {
                    Vector2 sd = rt.sizeDelta;
                    rt.sizeDelta = new Vector2(sd.x, sd.y + (need - have));
                }
            }
            catch
            {
            }
        }

        private static void ApplyEndResultsOffset(Text text)
        {
            if (!_endGeometrySaved)
            {
                return;
            }
            try
            {
                float off = Mathf.Round(Conf.EndResultsY);
                RectTransform rt = text.rectTransform;
                Vector2 pos = rt.anchoredPosition;
                float target = _endBasePosY + off;
                if (Mathf.Abs(pos.y - target) > 0.01f)
                {
                    rt.anchoredPosition = new Vector2(pos.x, target);
                }
            }
            catch
            {
            }
        }

        /// <summary>还原 Text 的高度 / 溢出模式 / 位置（离开结算页或关掉功能时）。</summary>
        private static void RestoreEndTextBox(Text text)
        {
            if (text == null || !_endGeometrySaved)
            {
                return;
            }
            _endGeometrySaved = false;
            try
            {
                RectTransform rt = text.rectTransform;
                Vector2 pos = rt.anchoredPosition;
                if (Mathf.Abs(pos.y - _endBasePosY) > 0.01f)
                {
                    rt.anchoredPosition = new Vector2(pos.x, _endBasePosY);
                }
                Vector2 sd = rt.sizeDelta;
                if (Mathf.Abs(sd.y - _endBaseSizeY) > 0.01f)
                {
                    rt.sizeDelta = new Vector2(sd.x, _endBaseSizeY);
                }
                text.verticalOverflow = _endBaseOverflow;
            }
            catch
            {
            }
        }

        private static void RestoreEndResults()
        {
            if (!_endShown)
            {
                return;
            }
            Text text = _endText;
            bool applied = _endApplied;
            string baseText = _endBase;
            string written = _endWritten;
            _endShown = false;
            _endText = null;
            _endApplied = false;
            _endBase = "";
            _endWritten = "";
            _endClock = "";
            if (text == null)
            {
                _endGeometrySaved = false;
                return;
            }
            try
            {
                if (applied && text.text == written)
                {
                    text.text = baseText;
                }
            }
            catch
            {
            }
            RestoreEndTextBox(text);
        }

    }
}
