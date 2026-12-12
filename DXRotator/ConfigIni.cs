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
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DXRotator
{
    /// <summary>
    /// Small INI reader/writer for the shared config.ini in the program directory.
    /// When writing, all foreign keys and sections are preserved so that the main
    /// window and the status widget can share the same file.
    /// </summary>
    internal static class ConfigIni
    {
        private static readonly object Sync = new object();

        public static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini"); }
        }

        public static Dictionary<string, string> ReadSection(string section)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            lock (Sync)
            {
                string current = "";
                foreach (string line in ReadAllLines())
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith(";") || trimmed.StartsWith("#"))
                        continue;

                    if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                    {
                        current = trimmed.Substring(1, trimmed.Length - 2).Trim();
                        continue;
                    }

                    if (!string.Equals(current, section, StringComparison.OrdinalIgnoreCase))
                        continue;

                    int eq = trimmed.IndexOf('=');
                    if (eq <= 0) continue;

                    result[trimmed.Substring(0, eq).Trim()] = trimmed.Substring(eq + 1).Trim();
                }
            }

            return result;
        }

        public static void WriteValue(string section, string key, string value)
        {
            var values = new Dictionary<string, string> { { key, value } };
            WriteValues(section, values);
        }

        public static void WriteValues(string section, IDictionary<string, string> values)
        {
            var sections = new Dictionary<string, IDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            sections[section] = values;
            WriteSections(sections);
        }

        /// <summary>
        /// Writes several sections in one pass. Sections and keys that are not
        /// mentioned stay untouched.
        /// </summary>
        public static void WriteSections(IDictionary<string, IDictionary<string, string>> sections)
        {
            if (sections == null || sections.Count == 0) return;

            lock (Sync)
            {
                List<string> lines = ReadAllLines();

                foreach (var sectionEntry in sections)
                {
                    if (string.IsNullOrWhiteSpace(sectionEntry.Key) || sectionEntry.Value == null)
                        continue;

                    ApplyValues(lines, sectionEntry.Key, sectionEntry.Value);
                }

                SaveAllLines(lines);
            }
        }

        private static void ApplyValues(List<string> lines, string section, IDictionary<string, string> values)
        {
            int start = -1;
            int end = lines.Count;

            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    if (start >= 0) { end = i; break; }

                    if (string.Equals(t.Substring(1, t.Length - 2).Trim(), section,
                                      StringComparison.OrdinalIgnoreCase))
                        start = i;
                }
            }

            // Section is missing completely -> append it
            if (start < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0)
                    lines.Add("");

                lines.Add("[" + section + "]");
                foreach (var kv in values)
                    lines.Add(kv.Key + "=" + kv.Value);
                return;
            }

            // Replace existing keys, append missing ones at the end of the section
            var remaining = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            int insertAt = start + 1;

            for (int i = start + 1; i < end; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#"))
                    continue;

                int eq = t.IndexOf('=');
                if (eq <= 0) continue;

                string key = t.Substring(0, eq).Trim();
                string value;

                if (remaining.TryGetValue(key, out value))
                {
                    lines[i] = key + "=" + value;
                    remaining.Remove(key);
                }

                insertAt = i + 1;
            }

            foreach (var kv in remaining)
            {
                lines.Insert(insertAt, kv.Key + "=" + kv.Value);
                insertAt++;
            }
        }

        private static List<string> ReadAllLines()
        {
            string path = FilePath;
            if (!File.Exists(path))
                return new List<string>();

            return new List<string>(File.ReadAllLines(path, Encoding.UTF8));
        }

        private static void SaveAllLines(List<string> lines)
        {
            File.WriteAllLines(FilePath, lines, new UTF8Encoding(false));
        }
    }
}
