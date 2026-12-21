using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CoronaPack
{
    // Limits and fallbacks follow the RA3 core and the two single-player extensions.
    internal sealed class ModSettings : IEquatable<ModSettings>
    {
        internal readonly int Fps;
        internal readonly decimal Zoom;
        internal readonly bool AutoZoom, AutoRepair;

        internal ModSettings(int fps, decimal zoom, bool autoZoom, bool autoRepair)
        {
            if (!ValidFps(fps) || zoom < 1m || zoom > 1.5m)
                throw new ArgumentOutOfRangeException("settings", "帧率或视距超出支持范围。");
            Fps = fps;
            Zoom = zoom;
            AutoZoom = zoom > 1m && autoZoom;
            AutoRepair = autoRepair;
        }

        internal static bool ValidFps(int fps) { return fps >= 30 && fps <= 240 && fps % 15 == 0; }
        public bool Equals(ModSettings other)
        {
            return other != null && Fps == other.Fps && Zoom == other.Zoom
                && AutoZoom == other.AutoZoom && AutoRepair == other.AutoRepair;
        }
    }

    // Preserve every unrelated byte, including mixed newlines, BOM, case, spacing,
    // comments and undocumented options. Only a changed control edits its key.
    internal sealed class SettingsDocument
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static readonly Regex Entry = new Regex(
            @"(?im)^[ \t]*(fps|zoom|autozoom|autorepair)[ \t]*=[ \t]*([^;#\r\n]*)", RegexOptions.CultureInvariant);
        readonly byte[] source;
        readonly Encoding encoding;
        readonly string text;
        readonly bool requestedZoom, legacy;
        readonly decimal configuredZoom;
        internal readonly ModSettings Values;

        // v1.2 parses inline comments as part of a number, and only accepts ';'
        // for autozoom. Keep the comment on a separate line when editing such a key.
        bool NeedsOwnLine(string line, string key, int index)
        {
            if (!legacy || index >= line.Length) return false;
            char c = line[index];
            return (c == '#' || c == ';') && (key == "fps" || key == "zoom" || (key == "autozoom" && c == '#'));
        }

        internal SettingsDocument(byte[] data) : this(data, false) { }
        internal SettingsDocument(byte[] data, bool legacy)
        {
            if (data == null || data.Length > 1024 * 1024)
                throw new InvalidDataException("请检查 SAGEUnlocked.ini 的大小。");
            this.legacy = legacy;
            source = data;
            // All keys and edited values are ASCII. With no BOM, use a byte-preserving
            // mapping, including for legacy comments in a local Windows code page.
            using (var input = new MemoryStream(data))
            using (var reader = new StreamReader(input, Encoding.GetEncoding(28591), true))
            {
                text = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
            }
            if (text.IndexOf('\0') >= 0 || !InstallerEngine.Same(Encode(text), data))
                throw new InvalidDataException("无法安全读取 SAGEUnlocked.ini，原文件已保留。");

            string fps = null, zoom = null, autoZoom = null, repair = null;
            foreach (Match m in Entry.Matches(text))
            {
                string key = m.Groups[1].Value.ToLowerInvariant();
                string value = m.Groups[2].Value.Trim();
                if (NeedsOwnLine(text,key,m.Index+m.Length)) value += text[m.Index+m.Length];
                switch (key)
                {
                    case "fps": if (fps == null && value.Length != 0) fps = value; break;
                    case "zoom": if (zoom == null && value.Length != 0) zoom = value; break;
                    case "autozoom": if (autoZoom == null) autoZoom = value; break;
                    case "autorepair": if (repair == null) repair = value; break;
                }
            }
            int rate;
            decimal distance;
            if (!Int32.TryParse(fps, NumberStyles.Integer, Invariant, out rate) || !ModSettings.ValidFps(rate))
                rate = 120;
            if (!Decimal.TryParse(zoom, NumberStyles.Float, Invariant, out distance) || distance < 1m || distance > 3m)
                distance = 1m;
            configuredZoom = distance;
            requestedZoom = autoZoom == "1";
            Values = new ModSettings(rate, Math.Min(distance, 1.5m), requestedZoom && distance <= 1.5m,
                repair == null || repair == "1");
        }

        byte[] Encode(string value)
        {
            byte[] preamble = encoding.GetPreamble(), content = encoding.GetBytes(value);
            if (preamble.Length == 0) return content;
            byte[] result = new byte[preamble.Length + content.Length];
            preamble.CopyTo(result, 0);
            content.CopyTo(result, preamble.Length);
            return result;
        }

        internal byte[] Render(ModSettings options)
        {
            if (Values.Equals(options)) return source;
            string result = text;
            string newline = text.Contains("\r\n") || !text.Contains("\n") ? "\r\n" : "\n";
            Action<string,string> set = delegate(string key, string replacement) {
                foreach (Match m in Entry.Matches(result))
                {
                    if (!key.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) continue;
                    Group slot = m.Groups[2];
                    if (NeedsOwnLine(result,key,m.Index+m.Length)) replacement += newline;
                    result = result.Remove(slot.Index, slot.Value.TrimEnd(' ','\t').Length).Insert(slot.Index, replacement);
                    return;
                }
                if (result.Length != 0 && !result.EndsWith("\n", StringComparison.Ordinal)) result += newline;
                result += key + "=" + replacement + newline;
            };
            if (Values.Fps != options.Fps) set("fps", options.Fps.ToString(Invariant));
            if (Values.Zoom != options.Zoom || (options.AutoZoom && configuredZoom > 1.5m))
                set("zoom", options.Zoom.ToString("0.############################", Invariant));
            if (Values.AutoZoom != options.AutoZoom || (Values.Zoom != options.Zoom && requestedZoom != options.AutoZoom))
                set("autozoom", options.AutoZoom ? "1" : "0");
            if (Values.AutoRepair != options.AutoRepair) set("autorepair", options.AutoRepair ? "1" : "0");
            byte[] bytes = Encode(result);
            if (!new SettingsDocument(bytes,legacy).Values.Equals(options))
                throw new InvalidDataException("配置内容不一致，未写入。请重新读取设置。");
            return bytes;
        }
    }
}
