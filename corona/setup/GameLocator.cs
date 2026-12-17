using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CoronaPack
{
    internal static class GameLocator
    {
        const string Game = "Command and Conquer Red Alert 3";
        const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        static readonly Regex GameName = new Regex(@"Red\s*Alert\s*3|\bRA3\b|\u7ea2\u8272\u8b66\u6212\s*3|\u7d05\u8272\u8b66\u6212\s*3", RegexOptions.IgnoreCase);
        static readonly Regex VdfLine = new Regex("^\\s*\"(path|installdir|[0-9]+)\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);

        // Do not probe UNC paths or mapped network drives from stale registry entries.
        static string Local(string input)
        {
            if (String.IsNullOrWhiteSpace(input)) return null;
            string path = input.Trim().Trim('"').Replace('/', '\\');
            if (path.Length < 3 || path[1] != ':' || path[2] != '\\') return null;
            try
            {
                path = Path.GetFullPath(path);
                DriveType type = new DriveInfo(path.Substring(0, 3)).DriveType;
                if (type != DriveType.Fixed && type != DriveType.Removable) return null;
                return path.Length == 3 ? path : path.TrimEnd('\\');
            }
            catch (Exception) { return null; }
        }

        internal static string Normalize(string path)
        {
            string root = Local(path);
            if (root == null) return null;
            try
            {
                if (String.Equals(Path.GetFileName(root), "Data", StringComparison.OrdinalIgnoreCase)
                    && HasGame(root)) return Path.GetDirectoryName(root);
                return HasGame(Path.Combine(root, "Data")) ? root : null;
            }
            catch (Exception) { return null; }
        }

        static bool HasGame(string data)
        {
            return File.Exists(Path.Combine(data, "RA3_1.12.game"))
                || File.Exists(Path.Combine(data, "RA3_1.13.game"));
        }

        // Only read path fields from the two Steam metadata files for this game.
        static List<string> SteamValues(string file, bool manifest)
        {
            var result = new List<string>();
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length <= 2 * 1024 * 1024)
                {
                    foreach (string line in File.ReadLines(file))
                    {
                        Match m = VdfLine.Match(line);
                        if (!m.Success || manifest != m.Groups[1].Value.Equals("installdir", StringComparison.OrdinalIgnoreCase)) continue;
                        string value = m.Groups[2].Value.Replace(@"\\", @"\");
                        if (manifest && (value == "." || value == ".." || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) continue;
                        if (result.Count < 64) result.Add(value);
                    }
                }
            }
            catch (Exception) { /* Steam may be updating its files. */ }
            return result;
        }

        static void RegistryPaths(RegistryHive hive, RegistryView view, Action<string> steam, Action<string> install)
        {
            using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
            {
                using (RegistryKey valve = root.OpenSubKey(@"SOFTWARE\Valve\Steam"))
                {
                    if (valve != null)
                    {
                        steam(valve.GetValue("SteamPath") as string);
                        steam(valve.GetValue("InstallPath") as string);
                    }
                }
                foreach (string parent in new[] { Uninstall, @"SOFTWARE\Electronic Arts\Electronic Arts", @"SOFTWARE\Electronic Arts", @"SOFTWARE\EA Games" })
                using (RegistryKey key = root.OpenSubKey(parent))
                {
                    if (key == null) continue;
                    foreach (string name in key.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey child = key.OpenSubKey(name))
                            {
                                if (child == null) continue;
                                if (name != "Steam App 17480" && !GameName.IsMatch(name)
                                    && !GameName.IsMatch(child.GetValue("DisplayName") as string ?? "")) continue;
                                foreach (string field in new[] { "InstallLocation", "Install Dir", "InstallPath", "InstallDir" })
                                    install(child.GetValue(field) as string);
                            }
                        }
                        catch (Exception) { /* An inaccessible or removed key does not affect other entries. */ }
                    }
                }
            }
        }

        internal static List<string> Find()
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var installed = new List<string>();
            Action<string> add = delegate(string path) {
                string game = Normalize(path);
                if (game != null && seen.Add(game)) result.Add(game);
            };
            Action<string> client = delegate(string path) {
                string dir = Local(path);
                if (dir != null) clients.Add(dir);
            };
            Action<string> library = delegate(string path) {
                string dir = Local(path);
                if (dir == null || !libraries.Add(dir)) return;
                string apps = Path.Combine(dir, "steamapps");
                foreach (string folder in SteamValues(Path.Combine(apps, "appmanifest_17480.acf"), true))
                    add(Path.Combine(apps, "common", folder));
                add(Path.Combine(apps, "common", Game));
            };

            string nearby = Local(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 3 && nearby != null; i++, nearby = Path.GetDirectoryName(nearby)) add(nearby);
            foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                if (view == RegistryView.Registry64 && !Environment.Is64BitOperatingSystem) continue;
                try { RegistryPaths(hive, view, client, delegate(string p) { if (!String.IsNullOrWhiteSpace(p)) installed.Add(p); }); }
                catch (Exception) { /* Continue with the other registry views and local paths. */ }
            }
            foreach (string pf in new[] { "ProgramFiles(x86)", "ProgramFiles", "ProgramW6432" })
            {
                string dir = Local(Environment.GetEnvironmentVariable(pf));
                if (dir != null) client(Path.Combine(dir, "Steam"));
            }
            foreach (string steam in clients)
            {
                library(steam);
                foreach (string file in new[] { @"steamapps\libraryfolders.vdf", @"config\libraryfolders.vdf" })
                    foreach (string dir in SteamValues(Path.Combine(steam, file), false)) library(dir);
            }
            foreach (string dir in installed) add(dir);
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed) continue;
                foreach (string name in new[] { "SteamLibrary", "Steam", @"Games\SteamLibrary" })
                    library(Path.Combine(drive.Name, name));
                foreach (string name in new[] { "", "Games", "EA Games", "Origin Games", @"Program Files\EA Games",
                    @"Program Files (x86)\Origin Games", @"Program Files (x86)\Electronic Arts", @"Program Files\Electronic Arts" })
                    foreach (string folder in new[] { Game, "Command & Conquer Red Alert 3", "Red Alert 3", "RA3" })
                        add(Path.Combine(drive.Name, name, folder));
            }
            return result;
        }
    }
}
