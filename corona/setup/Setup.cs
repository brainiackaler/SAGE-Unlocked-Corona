using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("红警 3 高帧率与自动修理")]
[assembly: AssemblyProduct("SAGE Unlocked · 日冕定制版")]
[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]
[assembly: AssemblyCopyright("SAGE Unlocked / TheeHorse & Corona contributors · GPL-3.0")]

namespace CoronaPack
{
    internal sealed class Setup : Form
    {
        readonly ComboBox path = new ComboBox();
        readonly ChoiceBox fpsList = new ChoiceBox(), zoomList = new ChoiceBox();
        readonly Toggle highFps = new Toggle("高帧率"), extraZoom = new Toggle("单机视距"),
            autoZoom = new Toggle("开局自动拉远"), autoRepair = new Toggle("建筑自动修理");
        readonly Button browse, install, restore, save, reset, reload;
        readonly Label status, badge, zoomNote, repairNote, hotkey;
        readonly ProgressBar progress = new ProgressBar();
        readonly Panel header = new Panel();
        readonly ToolTip help = new ToolTip { AutoPopDelay = 16000 };
        readonly ModSettings defaults = InstallerEngine.Defaults();
        readonly List<decimal> distances = new List<decimal>();
        readonly float scale;
        readonly int width, headerHeight, footerTop;
        InstallerEngine.Selection selection;
        string restoreRoot;
        ModSettings pending;
        int lastFps;
        decimal lastZoom;
        bool lastAutomatic, busy, writing, updating, dirty;

        static float SystemScale()
        {
            using (var screen = Graphics.FromHwnd(IntPtr.Zero)) return screen.DpiX / 96f;
        }

        int Px(float value) { return (int)Math.Round(value * scale); }
        Rectangle Box(int x, int y, int w, int h) { return new Rectangle(Px(x), Px(y), Px(w), Px(h)); }
        Font Face(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI", size * scale,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        Label Caption(string text, int x, int y, int w, int h, float size, bool bold, Color color)
        {
            var label = new Label { Text = text, ForeColor = color, Font = Face(size, bold), UseMnemonic = false,
                Bounds = Box(x,y,w,h), TextAlign = ContentAlignment.MiddleLeft, AutoSize = false };
            Controls.Add(label);
            return label;
        }

        Button ActionButton(string text, int x, int y, int w, int h, bool link)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Font = Face(14, !link),
                Bounds = Box(x,y,w,h), Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
                ForeColor = link ? Palette.Accent : Palette.Ink, BackColor = Color.White };
            b.FlatAppearance.BorderSize = link ? 0 : Math.Max(1, Px(1));
            b.FlatAppearance.BorderColor = Palette.Edge;
            b.FlatAppearance.MouseOverBackColor = Palette.Pale;
            Controls.Add(b);
            return b;
        }

        static void Highlight(Button button, bool primary)
        {
            button.BackColor = !button.Enabled ? Color.FromArgb(240,244,245) : primary ? Palette.Accent : Color.White;
            button.ForeColor = primary ? Color.White : Palette.Ink;
            button.FlatAppearance.BorderColor = primary ? Palette.Accent : Palette.Edge;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0,91,80) : Palette.Pale;
        }

        void Line(int x, int y)
        {
            Controls.Add(new Panel { Bounds = Box(x,y,width-x-28,1), BackColor = Palette.Edge });
        }

        Label Row(int which, int y, int height, Toggle toggle, string note, ComboBox list)
        {
            int middle = y + height / 2, copyWidth = width - 330;
            var icon = new SettingIcon(which) { Bounds = Box(26,middle-20,40,40) };
            Controls.Add(icon);
            var title = Caption(toggle.AccessibleName,76,middle-23,copyWidth,24,15,true,Palette.Ink);
            var description = Caption(note,76,middle+1,copyWidth,21,13,false,Palette.Muted);
            if (list != null)
            {
                list.Font = Face(14,false);
                list.AccessibleName = which == 0 ? "目标帧率" : "单机视距倍数";
                list.IntegralHeight = true;
                list.MaxDropDownItems = 15;
                list.Bounds = Box(width-231,middle-15,128,30);
                list.Top = Px(middle)-list.Height/2;
                Controls.Add(list);
            }
            toggle.Bounds = Box(width-80,middle-18,56,36);
            Controls.Add(toggle);
            foreach (var control in new Control[] { title, description, icon })
            {
                control.Cursor = Cursors.Hand;
                control.Click += delegate { if (toggle.Enabled) toggle.Checked = !toggle.Checked; };
            }
            Line(28, y+height);
            return description;
        }

        internal Setup() : this(SystemScale(), Screen.PrimaryScreen.WorkingArea.Size) { }

        // Use a compact layout on smaller work areas without changing desktop settings.
        internal Setup(float dpiScale, Size workingArea)
        {
            SuspendLayout();
            Text = "红警 3  |  安装与功能设置";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.White;
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            scale = Math.Min(dpiScale, Math.Min((workingArea.Width-32)/624f,(workingArea.Height-62)/526f));
            scale = Math.Max(0.75f,scale);
            width = Math.Max(624,Math.Min(744,(int)((workingArea.Width-32)/scale)));
            bool compact = (workingArea.Height-62)/scale < 596;
            headerHeight = compact ? 72 : 92;
            int rowHeight = compact ? 55 : 62;
            int folderY = headerHeight + (compact ? 8 : 14);
            int folderField = folderY + (compact ? 28 : 32);
            int sectionY = folderField + (compact ? 40 : 50);
            int firstRow = sectionY + (compact ? 34 : 38);
            footerTop = firstRow + 4 * rowHeight;
            int buttonsY = footerTop + (compact ? 43 : 51);
            ClientSize = new Size(Px(width),Px(buttonsY + (compact ? 54 : 62)));
            Font = Face(14,false);

            header.Bounds = Box(0,0,width,headerHeight);
            header.BackColor = Palette.Ink;
            header.Paint += DrawHeader;
            Controls.Add(header);
            Caption("红警 3 游戏目录",25,folderY,210,25,16,true,Palette.Ink);
            badge = Caption("",width-304,folderY,278,25,13,true,Palette.Accent);
            badge.TextAlign = ContentAlignment.MiddleRight;
            path.Font = Face(14,false);
            path.Bounds = Box(28,folderField,width-160,30);
            path.DropDownWidth = Px(width-56);
            path.MaxDropDownItems = 6;
            path.AccessibleName = "红警 3 游戏目录";
            Controls.Add(path);
            browse = ActionButton("选择目录",width-122,folderField-2,94,32,false);
            Line(28,sectionY-7);
            Caption("功能设置",25,sectionY,84,29,16,true,Palette.Ink);
            Caption("联机仅保留高帧率",112,sectionY+1,190,27,13,false,Palette.Muted);
            reload = ActionButton("重新读取",width-207,sectionY,88,29,true);
            reset = ActionButton("恢复默认",width-113,sectionY,88,29,true);
            help.SetToolTip(reset,"恢复默认选项，保存后生效");
            help.SetToolTip(reload,"重新读取游戏目录中的配置，放弃未保存的修改");

            for (int n=30; n<=240; n+=15) fpsList.Items.Add(n+" FPS");
            Row(0,firstRow,rowHeight,highFps,"实际帧率受刷新率限制，关闭后为 30 帧",fpsList);
            Row(1,firstRow+rowHeight,rowHeight,extraZoom,"设置滚轮能拉到的最远距离",zoomList);
            zoomNote = Row(2,firstRow+2*rowHeight,rowHeight,autoZoom,"",null);
            repairNote = Row(3,firstRow+3*rowHeight,rowHeight,autoRepair,"",null);
            hotkey = Caption("Ctrl + Alt + R",width-231,firstRow+3*rowHeight+(rowHeight-28)/2,128,28,13,true,Palette.Muted);
            hotkey.TextAlign = ContentAlignment.MiddleCenter;
            hotkey.BackColor = Color.FromArgb(241,245,246);
            hotkey.Enabled = false;
            status = Caption("",25,footerTop+4,width-50,buttonsY-footerTop-9,13,false,Palette.Muted);
            status.AutoEllipsis = true;
            progress.Bounds = Box(28,buttonsY-7,width-56,3);
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 28;
            progress.Visible = false;
            Controls.Add(progress);
            restore = ActionButton("还原备份",28,buttonsY,111,41,false);
            install = ActionButton("一键安装",width-171,buttonsY,143,41,false);
            save = ActionButton("保存设置",width-171,buttonsY,143,41,false);

            path.TextChanged += delegate { if (!busy) LoadSelection(); };
            path.SelectionChangeCommitted += delegate { BeginInvoke(new Action(ShowFolderName)); };
            browse.Click += delegate { ChooseFolder(); };
            install.Click += delegate { Start(Operation.Install); };
            restore.Click += delegate { Start(Operation.Restore); };
            save.Click += delegate { Start(Operation.Save); };
            reset.Click += delegate { ShowOptions(defaults); RefreshActions(); };
            reload.Click += delegate { LoadSelection(); };
            highFps.CheckedChanged += OptionsChanged;
            extraZoom.CheckedChanged += OptionsChanged;
            autoZoom.CheckedChanged += OptionsChanged;
            autoRepair.CheckedChanged += OptionsChanged;
            fpsList.SelectedIndexChanged += OptionsChanged;
            zoomList.SelectedIndexChanged += OptionsChanged;
            FormClosing += delegate(object sender,FormClosingEventArgs e) {
                if (writing) e.Cancel = true;
                else if (dirty && e.CloseReason == CloseReason.UserClosing)
                    e.Cancel = !Confirm("还有未保存的设置，确定放弃修改并退出吗？","放弃修改");
            };
            Shown += delegate { FindGames(); };
            ShowOptions(defaults);
            SetBusy(true,"正在查找红警 3 游戏目录…");
            ResumeLayout(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) help.Dispose();
            base.Dispose(disposing);
        }

        void DrawHeader(object sender, PaintEventArgs ev)
        {
            var g = ev.Graphics;
            g.ScaleTransform(scale,scale);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int center = headerHeight/2, fps = pending == null ? defaults.Fps : pending.Fps;
            using (var title = new Font("Microsoft YaHei UI",23,FontStyle.Bold,GraphicsUnit.Pixel))
            using (var small = new Font("Microsoft YaHei UI",13,GraphicsUnit.Pixel))
            using (var number = new Font("Microsoft YaHei UI",30,FontStyle.Bold,GraphicsUnit.Pixel))
            using (var mint = new SolidBrush(Color.FromArgb(140,235,211)))
            using (var bright = new Pen(Color.FromArgb(91,225,198),3))
            using (var rest = new Pen(Color.FromArgb(66,94,108),3))
            {
                g.DrawString("红警 3  高帧率与自动修理",title,Brushes.White,24,center-28);
                g.DrawString("补丁 v1.3    /    支持 1.12 和 1.13",small,mint,27,center+9);
                for (int n=0; n<19; n++)
                {
                    double angle = (146+n*14)*Math.PI/180;
                    float x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
                    g.DrawLine(n*240<fps*19 ? bright : rest,width-150+19*x,center+3+19*y,
                        width-150+26*x,center+3+26*y);
                }
                double needle = (146 + 252 * fps / 240.0) * Math.PI / 180;
                g.FillEllipse(mint,width-153,center,6,6);
                g.DrawLine(bright,width-150,center+3,width-150+16*(float)Math.Cos(needle),center+3+16*(float)Math.Sin(needle));
                g.DrawString(fps.ToString(),number,Brushes.White,width-108,center-28);
                g.DrawString("目标 FPS",small,mint,width-104,center+10);
            }
        }

        void ShowOptions(ModSettings options)
        {
            updating = true;
            pending = options;
            lastFps = options.Fps > 30 ? options.Fps : defaults.Fps;
            lastZoom = options.Zoom > 1 ? options.Zoom : defaults.Zoom;
            lastAutomatic = options.AutoZoom;
            distances.Clear();
            for (int n=100; n<=150; n+=5) distances.Add(n/100m);
            if (!distances.Contains(options.Zoom)) { distances.Add(options.Zoom); distances.Sort(); }
            zoomList.Items.Clear();
            foreach (decimal distance in distances)
                zoomList.Items.Add(distance.ToString("0.00##########################",CultureInfo.InvariantCulture)+" 倍");
            fpsList.SelectedIndex = (options.Fps-30)/15;
            zoomList.SelectedIndex = distances.IndexOf(options.Zoom);
            highFps.Checked = options.Fps > 30;
            extraZoom.Checked = options.Zoom > 1;
            autoZoom.Checked = options.AutoZoom;
            autoRepair.Checked = options.AutoRepair;
            updating = false;
        }

        void OptionsChanged(object sender, EventArgs e)
        {
            if (updating || busy || selection == null) return;
            updating = true;
            if (sender == highFps) fpsList.SelectedIndex = highFps.Checked ? (lastFps-30)/15 : 0;
            if (sender == extraZoom) zoomList.SelectedIndex = extraZoom.Checked ? distances.IndexOf(lastZoom) : 0;
            int rate = 30 + 15*fpsList.SelectedIndex;
            decimal distance = distances[zoomList.SelectedIndex];
            highFps.Checked = rate > 30;
            extraZoom.Checked = distance > 1;
            if (rate > 30) lastFps = rate;
            if (distance > 1) lastZoom = distance;
            if (sender == autoZoom) lastAutomatic = autoZoom.Checked;
            autoZoom.Checked = distance > 1 && lastAutomatic;
            pending = new ModSettings(rate,distance,autoZoom.Checked,autoRepair.Checked);
            updating = false;
            RefreshActions();
        }

        void Tell(string message, Color color)
        {
            status.Text = message;
            status.ForeColor = color;
            help.SetToolTip(status,message);
        }

        void RefreshActions()
        {
            bool ready = selection != null && !busy;
            bool installed = selection != null && selection.CanSave;
            dirty = selection != null && !pending.Equals(selection.Document.Values);
            path.Enabled = browse.Enabled = !busy && !dirty;
            highFps.Enabled = extraZoom.Enabled = autoRepair.Enabled = ready;
            fpsList.Enabled = highFps.Checked && ready;
            zoomList.Enabled = autoZoom.Enabled = extraZoom.Checked && ready;
            zoomNote.Text = extraZoom.Checked ? "开局拉到所选视距，仍可用滚轮调整" : "开启单机视距后可用";
            repairNote.Text = autoRepair.Checked ? "单机自动修理己方建筑，按游戏规则收费" : "已关闭自动修理和快捷键";
            hotkey.Enabled = autoRepair.Checked && ready;
            reload.Text = dirty ? "撤销更改" : "重新读取";
            reload.Enabled = !busy && GameLocator.Normalize(path.Text) != null;
            reset.Enabled = ready && !pending.Equals(defaults);
            save.Visible = installed;
            save.Enabled = installed && ready && dirty;
            install.Enabled = ready;
            install.Left = Px(installed ? width-322 : width-171);
            install.Text = installed && selection.Version == "1.3" ? "重新安装" : "一键安装";
            restore.Enabled = !busy && !dirty && restoreRoot != null;
            Highlight(save,save.Enabled);
            Highlight(install,install.Enabled && !save.Enabled && (!installed || selection.Version != "1.3"));
            header.Invalidate();
            if (!ready) return;
            if (dirty)
                Tell(installed ? "设置尚未保存。点“保存设置”即可，无需重装。" : "点“一键安装”即可应用当前设置。",Palette.Accent);
            else if (!installed)
                Tell("请先退出游戏，再点“一键安装”。",Palette.Muted);
            else if (selection.Version != "1.3")
                Tell("可直接保存设置，或点“一键安装”升级到 v1.3。",Palette.Muted);
            else Tell("修改后点“保存设置”，下次启动游戏生效。",Palette.Muted);
        }

        void LoadSelection()
        {
            string root = GameLocator.Normalize(path.Text);
            help.SetToolTip(path,root ?? path.Text);
            // A broken current INI must not prevent recovery from a valid backup.
            restoreRoot = root != null && InstallerEngine.HasBackup(root) ? root : null;
            selection = null;
            badge.Text = "";
            if (root == null)
                Tell("请选择包含 RA3.exe 的游戏目录，或其中的 Data 文件夹。",Palette.Muted);
            else
            {
                try
                {
                    selection = InstallerEngine.Inspect(root);
                    badge.Text = selection.CanSave ? "已安装 v" + selection.Version : "已找到红警 3";
                }
                catch (Exception error) { Tell(error.Message,Palette.Error); }
            }
            ShowOptions(selection == null ? defaults : selection.Document.Values);
            RefreshActions();
        }

        void SetBusy(bool value, string message)
        {
            busy = value;
            progress.Visible = value;
            if (value)
            {
                RefreshActions();
                Tell(message,Palette.Muted);
            }
            else LoadSelection();
        }

        void FindGames()
        {
            var worker = new BackgroundWorker();
            worker.DoWork += delegate(object sender, DoWorkEventArgs e) { e.Result = GameLocator.Find(); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                worker.Dispose();
                if (IsDisposed || Disposing) return;
                if (e.Error == null)
                {
                    foreach (string folder in (List<string>)e.Result) path.Items.Add(folder);
                    if (path.Items.Count == 1) path.SelectedIndex = 0;
                }
                SetBusy(false,"");
                if (path.Items.Count > 1) Tell("发现多个游戏目录，请在下拉列表中选择。",Palette.Muted);
                if (selection != null) { ShowFolderName(); highFps.Focus(); }
            };
            worker.RunWorkerAsync();
        }

        void ShowFolderName() { path.Select(path.Text.Length,0); }

        void ChooseFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择红警 3 安装目录或它的 Data 文件夹",
                ShowNewFolderButton = false, SelectedPath = GameLocator.Normalize(path.Text) ?? "" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                path.Text = GameLocator.Normalize(dialog.SelectedPath) ?? dialog.SelectedPath;
                ShowFolderName();
            }
        }

        bool Confirm(string text, string title)
        {
            return MessageBox.Show(this,text,title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        enum Operation { Install, Restore, Save }
        void Start(Operation operation)
        {
            if (busy || (operation == Operation.Restore ? restoreRoot == null || dirty : selection == null)) return;
            var state = selection;
            var options = pending;
            string backupGame = restoreRoot;
            if (operation == Operation.Restore && !Confirm(
                "将恢复首次安装前的文件和配置，当前设置会被替换。\r\n\r\n"+backupGame+"\r\n\r\n确认还原吗？","还原备份")) return;
            writing = true;
            SetBusy(true,operation == Operation.Restore ? "正在还原备份…" :
                operation == Operation.Save ? "正在保存设置…" : "正在备份、安装并校验文件…");
            var worker = new BackgroundWorker();
            worker.DoWork += delegate {
                if (operation == Operation.Restore) InstallerEngine.Restore(backupGame);
                else if (operation == Operation.Save) InstallerEngine.SaveSettings(state,options);
                else InstallerEngine.InstallSelected(state,options);
            };
            worker.RunWorkerCompleted += delegate(object sender,RunWorkerCompletedEventArgs e) {
                worker.Dispose();
                writing = false;
                if (e.Error != null)
                {
                    busy = false;
                    progress.Visible = false;
                    RefreshActions();
                    string message = e.Error is UnauthorizedAccessException ?
                        "当前账号没有写入权限，请检查游戏目录权限。" : e.Error.Message;
                    Tell(message,Palette.Error);
                    return;
                }
                SetBusy(false,"");
                if (selection == null) return;
                Tell(operation == Operation.Restore ? "还原完成，已恢复原文件和配置。" :
                    operation == Operation.Save ? "设置已保存，下次启动游戏生效。" :
                    "安装完成，文件已校验。现在可以启动游戏。",Palette.Accent);
            };
            worker.RunWorkerAsync();
        }

        [STAThread] static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Setup());
        }
    }
}
