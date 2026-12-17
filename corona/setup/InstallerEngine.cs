using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CoronaPack
{
    internal static class InstallerEngine
    {
        const string BackupName = "SAGE-Corona-Backup";
        const string Manifest = "backup.sha256";
        const int Config = 2, Loader = 3;
        // Install the loader last. A null snapshot entry means that the file did not exist.
        static readonly string[] Names = {
            "CnCFpsUnlocker.original.dll", "CnCFpsUnlocker.dll", "SAGEUnlocked.ini", "d3d9.dll"
        };

        internal static void Install(string root) { Change(root, false); }
        internal static void Restore(string root) { Change(root, true); }

        internal static bool HasBackup(string root)
        {
            try
            {
                string backup = Path.Combine(CheckRoot(root), BackupName);
                if (!CheckPath(backup, true)) return false;
                ReadBackup(backup);
                return true;
            }
            catch { return false; }
        }

        internal static bool IsInstalled(string root)
        {
            try
            {
                byte[][] current = ReadFiles(Path.Combine(CheckRoot(root), "Data"), "");
                byte[][] package = Package();
                for (int i = 0; i < Names.Length; ++i)
                    if (current[i] == null || (i != Config && !Same(current[i], package[i]))) return false;
                return true;
            }
            catch { return false; }
        }

        static bool CheckPath(string path, bool folder)
        {
            FileAttributes attr;
            try { attr = File.GetAttributes(path); }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            if ((attr & FileAttributes.ReparsePoint) != 0 || ((attr & FileAttributes.Directory) != 0) != folder)
                throw new IOException("检测到链接或同名冲突，请检查 " + Path.GetFileName(path) + "。");
            return true;
        }

        static string CheckRoot(string root)
        {
            if (!String.IsNullOrWhiteSpace(root) && Path.IsPathRooted(root))
            {
                string path = Path.GetFullPath(root);
                for (DirectoryInfo d = new DirectoryInfo(path); d != null; d = d.Parent)
                    if (!CheckPath(d.FullName, true)) throw new IOException("找不到游戏目录。");
                string data = Path.Combine(path, "Data");
                if (CheckPath(data, true) && (CheckPath(Path.Combine(data, "RA3_1.12.game"), false)
                    || CheckPath(Path.Combine(data, "RA3_1.13.game"), false))) return path;
            }
            throw new IOException("请选择包含 Data 文件夹的红警 3 游戏目录，支持 1.12 和 1.13。");
        }

        static byte[][] Package()
        {
            byte[][] result = new byte[Names.Length][];
            for (int i = 0; i < Names.Length; ++i)
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Names[i]))
                using (MemoryStream m = new MemoryStream())
                {
                    if (s == null || s.Length == 0) throw new IOException("安装包缺少 " + Names[i] + "，请重新下载。");
                    s.CopyTo(m);
                    result[i] = m.ToArray();
                }
            }
            return result;
        }

        static byte[] ReadFile(string path)
        {
            if (!CheckPath(path, false)) return null;
            if (new FileInfo(path).Length > 32 * 1024 * 1024)
                throw new IOException("文件大小异常，请检查 " + Path.GetFileName(path) + "。");
            return File.ReadAllBytes(path);
        }

        static byte[][] ReadFiles(string folder, string suffix)
        {
            byte[][] files = new byte[Names.Length][];
            for (int i = 0; i < Names.Length; ++i)
                files[i] = ReadFile(Path.Combine(folder, Names[i] + suffix));
            return files;
        }

        static bool Same(byte[] left, byte[] right)
        {
            if (left == right) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; ++i)
                if (left[i] != right[i]) return false;
            return true;
        }

        static byte[] Describe(byte[][] files)
        {
            StringBuilder manifest = new StringBuilder("SAGE Corona backup v1\r\n");
            using (SHA256 sha = SHA256.Create())
            {
                for (int i = 0; i < Names.Length; ++i)
                {
                    string digest = files[i] == null ? "-" : BitConverter.ToString(sha.ComputeHash(files[i])).Replace("-", "");
                    manifest.Append(digest).Append("  ").Append(Names[i]).Append("\r\n");
                }
            }
            return Encoding.ASCII.GetBytes(manifest.ToString());
        }

        static byte[][] ReadBackup(string folder)
        {
            if (!CheckPath(folder, true)) throw new IOException("未找到本安装包创建的备份。");
            byte[][] saved = ReadFiles(folder, ".bak");
            if (!Same(Describe(saved), ReadFile(Path.Combine(folder, Manifest))))
                throw new IOException("原始备份不完整或已被修改，请检查 " + BackupName + " 文件夹。");
            return saved;
        }

        static void WriteNew(string path, byte[] data)
        {
            using (FileStream s = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                s.Write(data, 0, data.Length);
                s.Flush(true);
            }
        }

        // Only remove known snapshot files with matching content. Never delete a directory recursively.
        static void CleanSnapshot(string folder, byte[][] snapshot)
        {
            try
            {
                if (!CheckPath(folder, true)) return;
                for (int i = 0; i < Names.Length; ++i)
                {
                    string path = Path.Combine(folder, Names[i] + ".bak");
                    if (snapshot[i] != null && Same(snapshot[i], ReadFile(path))) File.Delete(path);
                }
                string manifest = Path.Combine(folder, Manifest);
                if (Same(Describe(snapshot), ReadFile(manifest))) File.Delete(manifest);
                Directory.Delete(folder, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void SaveBackup(string folder, byte[][] snapshot)
        {
            string staging = folder + ".new-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try
            {
                for (int i = 0; i < Names.Length; ++i)
                    if (snapshot[i] != null) WriteNew(Path.Combine(staging, Names[i] + ".bak"), snapshot[i]);
                WriteNew(Path.Combine(staging, Manifest), Describe(snapshot));
                if (!Same(Describe(snapshot), Describe(ReadBackup(staging)))) throw new IOException("备份校验失败。");
                Directory.Move(staging, folder);
            }
            catch { CleanSnapshot(staging, snapshot); throw; }
        }

        static void WriteFile(string path, byte[] target)
        {
            if (target == null)
            {
                if (CheckPath(path, false)) File.Delete(path);
                return;
            }
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteNew(temporary, target);
                if (!Same(ReadFile(temporary), target)) throw new IOException("临时文件校验失败。");
                if (CheckPath(path, false)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                try { if (CheckPath(temporary, false)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        static void Change(string root, bool restore)
        {
            using (Mutex gate = new Mutex(false, @"Local\SAGE_Corona_Installer_v1"))
            {
                try { if (!gate.WaitOne(0)) throw new IOException("安装器正在工作，请稍后再试。"); }
                catch (AbandonedMutexException) { }
                try { Apply(CheckRoot(root), restore); }
                finally { gate.ReleaseMutex(); }
            }
        }

        static void Apply(string root, bool restore)
        {
            foreach (string name in new[] { "RA3", "RA3_1.12", "RA3_1.13", "RA3_1.12.game", "RA3_1.13.game" })
            {
                Process[] running = Process.GetProcessesByName(name);
                foreach (Process p in running) p.Dispose();
                if (running.Length != 0) throw new IOException("请先退出红警 3 和游戏启动器，再重试。");
            }
            string data = Path.Combine(root, "Data"), backup = Path.Combine(root, BackupName);
            byte[][] before = ReadFiles(data, ""), payload = Package();
            bool previous = CheckPath(backup, true);
            if (restore && !previous) throw new IOException("未找到本安装包创建的备份。");
            if (before[Loader] != null && !Same(before[Loader], payload[Loader]))
                throw new IOException("Data 下已有其他版本的 d3d9.dll。已停止操作，原文件未更改。请先确认它与补丁是否兼容。");
            byte[][] original = previous ? ReadBackup(backup) : before;
            byte[][] target = restore ? original : payload;
            // A manual install or upstream 1.9.5 may have a customised INI even
            // on the first run of this installer. Preserve it byte-for-byte.
            if (!restore && before[Config] != null) target[Config] = before[Config];
            if (!previous) SaveBackup(backup, before);
            int changed = 0;
            try
            {
                for (int i = 0; i < Names.Length; ++i)
                {
                    if (Same(before[i], target[i])) continue;
                    string file = Path.Combine(data, Names[i]);
                    if (!Same(before[i], ReadFile(file))) throw new IOException("游戏文件正在被其他程序修改。");
                    WriteFile(file, target[i]);
                    changed |= 1 << i;
                }
                if (!Same(Describe(target), Describe(ReadFiles(data, "")))) throw new IOException("游戏目录文件校验失败。");
                if (restore)
                {
                    string retired = backup + ".restored-" + Guid.NewGuid().ToString("N");
                    Directory.Move(backup, retired);
                    CleanSnapshot(retired, original);
                }
            }
            catch (Exception error)
            {
                bool complete = true;
                for (int i = Names.Length - 1; i >= 0; --i)
                {
                    if ((changed & (1 << i)) == 0) continue;
                    try
                    {
                        string file = Path.Combine(data, Names[i]);
                        if (!Same(ReadFile(file), target[i])) { complete = false; continue; }
                        WriteFile(file, before[i]);
                        if (!Same(ReadFile(file), before[i])) complete = false;
                    }
                    catch { complete = false; }
                }
                if (!complete) throw new IOException("操作中断，部分文件未能恢复。请保留 " + BackupName + " 并重试还原。", error);
                if (!previous) CleanSnapshot(backup, before);
                throw;
            }
        }
    }
}
