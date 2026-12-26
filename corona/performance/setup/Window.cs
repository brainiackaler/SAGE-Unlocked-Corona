using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("红警 3 · 1.2 性能版安装与还原")]
[assembly: System.Reflection.AssemblyProduct("SAGE Unlocked 日冕定制版")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.1.0")]

namespace RenderSetup
{
    internal sealed class Window : Form
    {
        readonly TextBox path;
        readonly Label status;
        readonly Button apply, undo, browse;
        bool busy;
        static readonly Color Ink = Color.FromArgb(28, 35, 47);
        static readonly Color Muted = Color.FromArgb(73, 85, 100);
        static readonly Color Accent = Color.FromArgb(173, 44, 36);
        static readonly Color Base = Color.FromArgb(245, 246, 248);

        static IEnumerable<string> Games()
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string;
            if (String.IsNullOrEmpty(steam)) yield break;
            const string leaf = @"steamapps\common\Command and Conquer Red Alert 3";
            yield return Path.GetFullPath(Path.Combine(steam, leaf));
            string libraries = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (!File.Exists(libraries)) yield break;
            foreach (string line in File.ReadLines(libraries))
            {
                Match match = Regex.Match(line, "^\\s*\"path\"\\s+\"([^\"]+)\"");
                if (!match.Success) continue;
                string library = match.Groups[1].Value.Replace(@"\\", @"\");
                if (Regex.IsMatch(library, @"^[A-Za-z]:\\")) yield return Path.Combine(library, leaf);
            }
        }

        internal static string FindGame()
        {
            try
            {
                var games = Games().Where(p => File.Exists(Path.Combine(p, "Data", RenderSetup.Update.Game)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                return games.Length == 1 ? games[0] : "";
            }
            catch { return ""; }
        }

        Label TextAt(Control parent, string text, int x, int y, int w, int h, float size, bool bold, Color color)
        {
            var label = new Label {
                Text = text, AutoSize = false, UseMnemonic = false, Bounds = new Rectangle(x, y, w, h),
                Font = new Font(Font.FontFamily, size * 0.68f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.Transparent, ForeColor = color, TextAlign = ContentAlignment.MiddleLeft
            };
            parent.Controls.Add(label);
            return label;
        }

        Button ActionButton(string text, int x, int y, int w, int h, bool primary)
        {
            var button = new Button {
                Bounds = new Rectangle(x, y, w, h), Text = text, FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand, BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink,
                Font = new Font(Font.FontFamily, 10.5f, primary ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point)
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(181, 190, 202);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(146, 34, 29) : Base;
            Controls.Add(button);
            return button;
        }

        internal Window(string root)
        {
            SuspendLayout();
            Text = "红警 3  ·  1.2 性能版";
            Font = new Font("Microsoft YaHei UI", 10, FontStyle.Regular, GraphicsUnit.Point);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ClientSize = new Size(660, 390);
            BackColor = Color.White;
            var title = new Panel { Bounds = new Rectangle(0, 0, 660, 102), BackColor = Ink };
            Controls.Add(title);
            title.Controls.Add(new Panel { BackColor = Color.FromArgb(225, 77, 57), Bounds = new Rectangle(0, 0, 7, 102) });
            TextAt(title, "红警 3   /   1.2 性能版", 31, 13, 596, 43, 26, true, Color.White);
            TextAt(title, "适用于原版 1.12 和日冕，共用同一套游戏文件。", 32, 55, 595, 30, 15, false, Color.FromArgb(210, 219, 232));
            TextAt(this, "游戏目录", 31, 123, 596, 26, 16, true, Ink);
            path = new TextBox { Text = root, Bounds = new Rectangle(33, 161, 485, 31), AccessibleName = "游戏目录", Font = new Font(Font.FontFamily, 8.75f, GraphicsUnit.Point) };
            Controls.Add(path);
            browse = ActionButton("选择目录", 532, 155, 96, 38, false);
            browse.Click += delegate {
                using (var picker = new FolderBrowserDialog { Description = "选择红警 3 游戏目录", ShowNewFolderButton = false })
                {
                    if (Directory.Exists(path.Text)) picker.SelectedPath = path.Text;
                    if (picker.ShowDialog(this) == DialogResult.OK) { path.Text = picker.SelectedPath; Hint(); }
                }
            };
            TextAt(this, "安装会备份并替换现有插件，保留已有设置。游戏程序、地图和画质不变。", 31, 200, 597, 30, 15, false, Muted);
            var info = new Panel { Bounds = new Rectangle(32, 246, 596, 54), BackColor = Base };
            Controls.Add(info);
            status = TextAt(info, "", 12, 3, 572, 48, 14, false, Ink);
            apply = ActionButton("安装 1.2 性能版", 447, 321, 181, 44, true);
            undo = ActionButton("还原原文件", 32, 321, 137, 44, false);
            apply.Click += delegate { Perform(false); };
            undo.Click += delegate { Perform(true); };
            path.TextChanged += delegate {
                if (!busy) status.Text = "请选择游戏目录，日冕也选原版目录。";
            };
            path.Leave += delegate { if (!busy) Hint(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) e.Cancel = true; };
            Hint();
            ResumeLayout(true);
        }

        void Hint()
        {
            status.ForeColor = Muted;
            status.Text = RenderSetup.Update.Describe(path.Text);
        }

        async void Perform(bool restore)
        {
            if (busy) return;
            busy = true;
            apply.Enabled = undo.Enabled = browse.Enabled = path.Enabled = false;
            string root = path.Text.Trim().Trim('"');
            status.ForeColor = Ink;
            status.Text = restore ? "正在检查备份并还原原文件…" : "正在检查游戏、备份插件并校验安装结果…";
            try
            {
                status.Text = await Task.Run(() => RenderSetup.Update.Apply(root, restore));
                status.ForeColor = Color.FromArgb(17, 100, 71);
            }
            catch (Exception error)
            {
                status.ForeColor = Accent;
                status.Text = "操作未完成。请检查目录、游戏状态或错误提示。";
                MessageBox.Show(this, error.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                apply.Enabled = undo.Enabled = browse.Enabled = path.Enabled = true;
            }
        }

        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window(FindGame()));
        }
    }
}
