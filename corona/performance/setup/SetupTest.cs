using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace RenderSetup
{
    internal static class SetupTest
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        static void Reject(Action action, string stage)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            throw new InvalidOperationException("Unexpected success " + stage);
        }

        static void CreateHidden(Control c)
        {
            IntPtr handle = c.Handle;
            foreach (Control child in c.Controls) CreateHidden(child);
        }

        static void Draw(string output)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string demo = @"D:\Games\SteamLibrary\steamapps\common\Command and Conquer Red Alert 3";
            using (var window = new Window(demo))
            {
                CreateHidden(window);
                window.PerformLayout();
                using (var image = new Bitmap(window.Width, window.Height))
                {
                    window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    image.Save(Path.Combine(output, "installer-preview.png"), ImageFormat.Png);
                }
                foreach (Control c in window.Controls)
                    Require(window.ClientRectangle.Contains(c.Bounds), "Clipped control " + c.Name);
            }
            Console.WriteLine("PASS: hidden installer layout, automatic discovery " +
                (String.IsNullOrEmpty(Window.FindGame()) ? "manual folder" : "one Steam game"));
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 2 && args[0] == "--layout") { Draw(args[1]); return 0; }
                string output = Path.GetFullPath(args[2]).TrimEnd('\\');
                Draw(output);
                if (Update.Running())
                {
                    try { Update.Apply("", false); throw new Exception("Live game check omitted"); }
                    catch (IOException failure) { Require(failure.Message.Contains("退出红警"), "Unexpected game check"); }
                    Console.WriteLine("Active game detected, interrupted before any file tests");
                    return 3;
                }
                string leaf = "setup-fixture-" + Guid.NewGuid().ToString("N");
                string root = Path.Combine(output, leaf);
                if (Directory.Exists(root)) throw new IOException("Fixture in use");
                Directory.CreateDirectory(root);
                try
                {
                    Reject(() => Update.Apply(root, false), "empty directory");
                    string data = Path.Combine(root, "Data");
                    Directory.CreateDirectory(data);
                    File.Copy(args[0], Path.Combine(data, Update.Game));
                    string gameHash = Update.Digest(File.ReadAllBytes(Path.Combine(data, Update.Game)));
                    string[] files = Update.Names.Select(n => Path.Combine(data, n)).ToArray();
                    string config = files[2], backup = Path.Combine(data, Update.Folder);
                    Reject(() => Update.Apply(root, true), "missing backup");
                    File.WriteAllText(files[3], "foreign renderer");
                    Require(Update.Describe(root).Contains("不能叠装"), "loader conflict hint");
                    Reject(() => Update.Apply(root, false), "foreign renderer");
                    Require(!Directory.Exists(backup) && File.ReadAllText(files[3]) == "foreign renderer", "foreign DLL touched");
                    File.Delete(files[3]);
                    File.WriteAllText(files[1], "different plugin");
                    Reject(() => Update.Apply(root, false), "foreign plugin");
                    File.Delete(files[1]);
                    Update.Apply(data, false);
                    Require(Update.Describe(data).Contains("已安装"), "current edition hint");
                    Require(files.All(File.Exists) && File.ReadAllText(config).Contains("autorepair=0"), "new installation");
                    string[] checks = files.Select(f => Update.Digest(File.ReadAllBytes(f))).ToArray();
                    Update.Apply(root, false);
                    Require(files.Select(f => Update.Digest(File.ReadAllBytes(f))).SequenceEqual(checks), "not idempotent");
                    Update.Apply(root, true);
                    Require(!files.Any(File.Exists), "first restore");
                    Update.Apply(root, true);
                    Update.Apply(root, false);
                    File.WriteAllText(config, "fps=90\r\n");
                    Update.Apply(root, true);
                    Require(File.ReadAllText(config) == "fps=90\r\n", "edited config overwritten");
                    Console.WriteLine("PASS: fresh install, repeat, rollback, settings, missing backups and foreign plugins");

                    File.Delete(Path.Combine(backup, "before.sha256"));
                    Directory.Delete(backup);
                    File.Copy(args[1], files[1]);
                    Require(Update.Describe(root).Contains("当前扩展为 1.2"), "edition hint");
                    byte[] original = File.ReadAllBytes(files[1]);
                    byte[] settings = Encoding.UTF8.GetBytes("; keep\r\nfps=120\r\nautorepair=0\r\n");
                    File.WriteAllBytes(config, settings);
                    using (File.Open(files[1], FileMode.Open, FileAccess.Read, FileShare.Read))
                        Reject(() => Update.Apply(root, false), "locked bridge");
                    Require(!File.Exists(files[0]) && File.ReadAllBytes(files[1]).SequenceEqual(original), "partial write");
                    Update.Apply(root, false);
                    Require(!File.ReadAllBytes(files[1]).SequenceEqual(original), "no bridge update");
                    Require(File.ReadAllBytes(config).SequenceEqual(settings), "user configuration changed");
                    byte[] installed = File.ReadAllBytes(files[0]);
                    File.WriteAllText(files[0], "another version");
                    Reject(() => Update.Apply(root, true), "changed after install");
                    Require(File.ReadAllText(files[0]) == "another version", "another version was overwritten");
                    File.WriteAllBytes(files[0], installed);
                    string receipt = Path.Combine(backup, "before.sha256");
                    byte[] saved = File.ReadAllBytes(receipt);
                    File.WriteAllText(receipt, "bad receipt");
                    Reject(() => Update.Apply(root, true), "corrupt backup");
                    File.WriteAllBytes(receipt, saved);
                    Update.Apply(root, true);
                    Require(!File.Exists(files[0]) && !File.Exists(files[3]) &&
                        File.ReadAllBytes(files[1]).SequenceEqual(original) &&
                        File.ReadAllBytes(config).SequenceEqual(settings), "wrong rollback contents");
                    Require(gameHash == Update.Digest(File.ReadAllBytes(Path.Combine(data, Update.Game))), "game changed");
                    Console.WriteLine("PASS: 1.2 upgrade, locked bridge, atomic rollback, tamper checks, original bytes and game file");
                }
                finally
                {
                    string actual = Path.GetFullPath(root);
                    if (Path.GetDirectoryName(actual) == output && Path.GetFileName(actual) == leaf &&
                        (File.GetAttributes(actual) & FileAttributes.ReparsePoint) == 0)
                        Directory.Delete(actual, true);
                }
                return 0;
            }
            catch (Exception failure)
            {
                Console.Error.WriteLine(failure);
                return 1;
            }
        }
    }
}
