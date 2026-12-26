using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RenderSetup
{
    // All file names come from this list. A backup never supplies a path.
    internal static class Update
    {
        internal const string Folder = "SAGE-Performance-12.backup";
        internal const string Game = "ra3_1.12.game";
        const int Config = 2, Loader = 3;
        internal static readonly string[] Names = {
            "CnCFpsUnlocker.original.dll", "CnCFpsUnlocker.dll", "SAGEUnlocked.ini", "d3d9.dll"
        };
        static readonly byte[][] Payload = Names.Select(Resource).ToArray();
        static readonly string[] GameProcesses = { "RA3", "ra3_1.12", "ra3_1.12.game", "ra3_1.13", "ra3_1.13.game" };

        static byte[] Resource(string name)
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var output = new MemoryStream())
            {
                if (input == null) throw new IOException("安装包不完整。");
                input.CopyTo(output);
                return output.ToArray();
            }
        }

        internal static string Digest(byte[] data)
        {
            if (data == null) return "-";
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "");
        }

        internal static bool Running()
        {
            foreach (string name in GameProcesses)
            {
                Process[] found = Process.GetProcessesByName(name);
                foreach (var game in found) game.Dispose();
                if (found.Length != 0) return true;
            }
            return false;
        }

        static void Plain(string path, bool folder)
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                ((attributes & FileAttributes.Directory) != 0) != folder)
                throw new IOException("路径含链接或类型异常，请选择实际游戏目录。\r\n" + path);
        }

        static string Check(string root, bool restore)
        {
            if (String.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root) || root.StartsWith(@"\\"))
                throw new IOException("请选择本机红警 3 游戏目录。");
            string path = Path.GetFullPath(root.Trim());
            if (String.Equals(Path.GetFileName(path.TrimEnd('\\')), "Data", StringComparison.OrdinalIgnoreCase))
                path = Path.GetDirectoryName(path.TrimEnd('\\'));
            string data = Path.Combine(path, "Data");
            if (!Directory.Exists(data)) throw new IOException("目录下未找到 Data 文件夹。");
            for (var parent = new DirectoryInfo(data); parent != null; parent = parent.Parent)
                Plain(parent.FullName, true);
            if (!restore)
            {
                string game = Path.Combine(data, Game);
                if (!File.Exists(game)) throw new IOException("请选择包含 Data\\ra3_1.12.game 的游戏目录。");
                Plain(game, false);
                var info = FileVersionInfo.GetVersionInfo(game);
                if (info.FileMajorPart != 1 || info.FileMinorPart != 12)
                    throw new IOException("未识别到红警 3 的 1.12 版游戏文件。");
            }
            return data;
        }

        static byte[] Read(string path)
        {
            if (Directory.Exists(path)) throw new IOException("预期的文件位置已被文件夹占用。\r\n" + path);
            if (!File.Exists(path)) return null;
            Plain(path, false);
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("文件大小异常，已停止。\r\n" + path);
            return File.ReadAllBytes(path);
        }

        static byte[][] Snapshot(string path)
        {
            return Names.Select(name => Read(Path.Combine(path, name))).ToArray();
        }

        static bool Equal(byte[] a, byte[] b)
        {
            return a == b || (a != null && b != null && a.SequenceEqual(b));
        }

        static bool Matches(byte[][] a, byte[][] b)
        {
            return Enumerable.Range(0, Names.Length).All(i => Equal(a[i], b[i]));
        }

        static void CheckPlugin(string data, byte[][] current)
        {
            if (current[Loader] != null && !Equal(current[Loader], Payload[Loader]))
                throw new IOException("现有 d3d9.dll 与测试用加载器不同，已保留原文件。");
            for (int i = 0; i < 2; ++i)
            {
                if (current[i] == null || Equal(current[i], Payload[i])) continue;
                string name = "";
                try { name = AssemblyName.GetAssemblyName(Path.Combine(data, Names[i])).Name; }
                catch (BadImageFormatException) { }
                if (name == "CnCFpsUnlocker" || (i == 1 && name.StartsWith("SAGECorona.", StringComparison.Ordinal))) continue;
                throw new IOException("无法识别现有插件，未覆盖 " + Names[i]);
            }
        }

        // The selected folder may already carry a different edition. Describe
        // the switch before the user presses Install. Apply rechecks all files.
        internal static string Describe(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) return "请选择红警 3 安装目录，日冕也选原版目录。";
            try
            {
                string data = Check(root.Trim().Trim('"'), false);
                byte[][] current = Snapshot(data);
                if (current[Loader] != null && !Equal(current[Loader], Payload[Loader]))
                    return "已有其他 d3d9.dll 加载器，不能叠装。本工具会保留它。";
                if (Matches(current, ForInstall(current)))
                    return "已安装 1.2 性能版，仍从原来的入口启动。";
                if (current[1] != null)
                {
                    string title = AssemblyName.GetAssemblyName(Path.Combine(data, Names[1])).Name;
                    const string prefix = "SAGECorona.";
                    if (title.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        Version version;
                        if (Version.TryParse(title.Substring(prefix.Length), out version))
                            return "当前扩展为 " + version.ToString(2) + "。安装后将切换到 1.2 性能版。请先退出游戏。";
                    }
                }
                return "请先退出游戏。安装完成后，仍从原来的入口启动。";
            }
            catch (BadImageFormatException) { return "现有插件无法识别，本工具会保留它。"; }
            catch (Exception) { return "请确认选择了包含 Data\\ra3_1.12.game 的安装目录。"; }
        }

        static byte[][] ForInstall(byte[][] before)
        {
            byte[][] desired = (byte[][])Payload.Clone();
            if (before[Config] != null) desired[Config] = before[Config];
            return desired;
        }

        static byte[][] Backup(string data, string backup, byte[][] current, bool restore)
        {
            if (!Directory.Exists(backup))
            {
                if (restore) throw new IOException("这个目录还没有本工具的备份。");
                string stage = Path.Combine(data, "." + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try
                {
                    for (int i = 0; i < Names.Length; ++i)
                        if (current[i] != null) File.WriteAllBytes(Path.Combine(stage, Names[i]), current[i]);
                    File.WriteAllLines(Path.Combine(stage, "before.sha256"), current.Select(Digest).ToArray(), Encoding.ASCII);
                    if (!Matches(current, Snapshot(stage))) throw new IOException("备份校验失败。");
                    Directory.Move(stage, backup);
                }
                finally
                {
                    if (Directory.Exists(stage))
                    {
                        foreach (string leaf in Names.Concat(new[] { "before.sha256" }))
                            File.Delete(Path.Combine(stage, leaf));
                        Directory.Delete(stage);
                    }
                }
            }
            Plain(backup, true);
            byte[] sums = Read(Path.Combine(backup, "before.sha256"));
            byte[][] original = Snapshot(backup);
            if (sums == null || !Encoding.ASCII.GetString(sums).Split(new[] { '\r','\n' },
                StringSplitOptions.RemoveEmptyEntries).SequenceEqual(original.Select(Digest)))
                throw new IOException("备份内容与记录不符，未写入游戏目录。");
            return original;
        }

        static void Put(string path, byte[] before, byte[] after)
        {
            if (Equal(before, after)) return;
            if (!Equal(before, Read(path))) throw new IOException("文件已变化，停止写入。\r\n" + path);
            if (after == null) { File.Delete(path); return; }
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(after, 0, after.Length);
                    file.Flush(true);
                }
                if (!Equal(after, Read(temp))) throw new IOException("临时文件校验失败。");
                if (before == null) File.Move(temp, path);
                else File.Replace(temp, path, null);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string Apply(string root, bool restore)
        {
            bool created;
            using (var gate = new Mutex(true, @"Local\SageCoronaRenderSetup12", out created))
            {
                if (!created) throw new IOException("另一个安装窗口正在处理，请稍后重试。");
                try
                {
                    if (Running()) throw new IOException("请先退出红警 3。");
                    string data = Check(root, restore);
                    byte[][] current = Snapshot(data);
                    if (!restore) CheckPlugin(data, current);
                    if (!restore && Matches(current, ForInstall(current))) return "已安装 1.2 性能版。";
                    string backup = Path.Combine(data, Folder);
                    byte[][] original = Backup(data, backup, current, restore);
                    byte[][] desired = restore ? (byte[][])original.Clone() : ForInstall(current);
                    for (int i = 0; i < Names.Length; ++i)
                    {
                        if (i == Config)
                        {
                            // Keep edits made before or after installation. A new, unchanged default
                            // file can be removed only if there was no configuration before.
                            if (restore && (original[i] != null || !Equal(current[i], Payload[i])))
                                desired[i] = current[i];
                            continue;
                        }
                        if (!Equal(current[i], original[i]) && !Equal(current[i], Payload[i]))
                            throw new IOException("已有其他版本修改了 " + Names[i] + "，原备份与游戏文件均保留。");
                    }
                    if (Matches(current, desired)) return "已还原，无需重复操作。";
                    if (Running()) throw new IOException("游戏正在运行，已停止写入。");
                    int[] order = Enumerable.Range(0, Names.Length).ToArray();
                    if (restore) Array.Reverse(order);
                    int done = 0;
                    try
                    {
                        for (; done < order.Length; ++done)
                        {
                            int i = order[done];
                            Put(Path.Combine(data, Names[i]), current[i], desired[i]);
                        }
                        if (!Matches(desired, Snapshot(data))) throw new IOException("写入后校验失败。");
                    }
                    catch (Exception failure)
                    {
                        string incomplete = "";
                        while (done > 0)
                        {
                            int i = order[--done];
                            try { Put(Path.Combine(data, Names[i]), desired[i], current[i]); }
                            catch { incomplete += " " + Names[i]; }
                        }
                        if (incomplete != "") throw new IOException("有文件需从备份恢复。" + incomplete + "\r\n" + backup, failure);
                        throw;
                    }
                    return restore ? "已还原原插件，保留你修改过的配置。" : "1.2 性能版已安装，原文件已备份。";
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }
}
