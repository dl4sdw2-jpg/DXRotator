// =====================================================================================
//  DXRotator
//  Copyright (c) 2026 Jürgen Häfele (DL4SDW)
//
//  This program is free software: you can redistribute it and/or modify it under the
//  terms of the GNU General Public License as published by the Free Software Foundation,
//  either version 3 of the License, or (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful, but WITHOUT ANY
//  WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
//  PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License along with this
//  program. If not, see <https://www.gnu.org/licenses/>.
// =====================================================================================

using System;
using System.Xml;

namespace DXRotator.Widget
{
    /// <summary>
    /// Radio state as reported by DXLab Commander, N1MM+ or DXView.
    /// </summary>
    public class RadioInfo
    {
        public double FrequencyMHz { get; set; } = 0.0;
        public long FrequencyHz { get; set; } = 0;
        public long TXFrequencyHz { get; set; } = 0;
        public string Mode { get; set; } = "---";
        public string RadioName { get; set; } = "";
        public string App { get; set; } = "";
        public string RadioNr { get; set; } = "1";
        public string Callsign { get; set; } = "";
        public string OpCall { get; set; } = "";
        public bool IsSplit { get; set; } = false;
        public bool IsTransmitting { get; set; } = false;
        public bool IsConnected { get; set; } = true;
        public DateTime LastUpdate { get; set; } = DateTime.MinValue;

        public static RadioInfo Parse(string xmlData)
        {
            var info = new RadioInfo();

            try
            {
                string cleanXml = xmlData.Trim();
                int startIndex = cleanXml.IndexOf("<RadioInfo", StringComparison.OrdinalIgnoreCase);
                if (startIndex >= 0)
                    cleanXml = cleanXml.Substring(startIndex);

                XmlDocument doc = new XmlDocument();
                doc.LoadXml(cleanXml);
                XmlNode root = doc.DocumentElement;

                if (root == null) return info;

                info.App = GetNodeValue(root, "app", "App");
                info.RadioNr = GetNodeValue(root, "radionr", "RadioNr", "FocusRadioNr", "ActiveRadioNr");
                info.RadioName = GetNodeValue(root, "radioname", "RadioName");
                info.Callsign = GetNodeValue(root, "mycall", "call", "Callsign");
                info.OpCall = GetNodeValue(root, "opcall", "OpCall", "operator");

                string freqStr = GetNodeValue(root, "freq", "Freq", "frequency");
                string txFreqStr = GetNodeValue(root, "txfreq", "TXFreq");

                ParseFrequency(freqStr, out double freqMHz, out long freqHz);
                ParseFrequency(txFreqStr, out _, out long txFreqHz);

                info.FrequencyMHz = freqMHz;
                info.FrequencyHz = freqHz;
                info.TXFrequencyHz = txFreqHz > 0 ? txFreqHz : freqHz;

                info.Mode = GetNodeValue(root, "mode", "Mode", "txmode", "TXMode");

                info.LastUpdate = DateTime.Now;
            }
            catch (Exception) { }

            return info;
        }

        private static void ParseFrequency(string freqStr, out double freqMHz, out long freqHz)
        {
            freqMHz = 0;
            freqHz = 0;

            if (string.IsNullOrWhiteSpace(freqStr)) return;

            if (!long.TryParse(freqStr, out long raw)) return;

            freqHz = raw;
            int len = freqStr.Length;

            if (len <= 6)
            {
                freqMHz = raw / 100000.0;           // N1MM format
            }
            else if (len == 7)
            {
                // Special case for DXLab / FTDX10
                if (raw < 10000000)                 // e.g. 1010000 -> should be 10.10000
                    freqMHz = raw / 100000.0;       // 7 digits but below 10 MHz -> treat as 6 digits
                else
                    freqMHz = raw / 1000000.0;      // regular 7-digit format
            }
            else
            {
                freqMHz = raw / 1000000.0;          // Commander default (8+ digits)
            }
        }

        private static string GetNodeValue(XmlNode root, params string[] names)
        {
            foreach (var name in names)
            {
                var node = root.SelectSingleNode(name);
                if (node != null && !string.IsNullOrWhiteSpace(node.InnerText))
                    return node.InnerText.Trim();
            }
            return "";
        }

        public override string ToString()
        {
            return $"[{LastUpdate:HH:mm:ss}] {FrequencyMHz:F5} MHz | {Mode} | {RadioName}";
        }
    }
}
