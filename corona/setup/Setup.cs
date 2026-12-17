using System;
using System.Drawing;
using System.Windows.Forms;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
[assembly: AssemblyTitle("红警 3 高帧率与自动修理")]
[assembly: AssemblyProduct("SAGE Unlocked · 日冕定制版")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyCopyright("SAGE Unlocked / TheeHorse & Corona contributors · GPL-3.0")]

namespace CoronaPack {
    internal sealed class Setup : Form {
        static readonly Color Ink=Color.FromArgb(24,42,59), Muted=Color.FromArgb(76,94,107),
            Accent=Color.FromArgb(0,114,103), Edge=Color.FromArgb(202,214,218);
        readonly ComboBox path = new ComboBox();
        readonly Button browse, install, restore;
        readonly Label status;
        readonly ProgressBar progress = new ProgressBar();
        readonly ToolTip paths = new ToolTip { AutoPopDelay=20000 };
        bool busy, writing;
        static Font Face(float size, bool bold) {
            return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular, GraphicsUnit.Pixel);
        }
        Label Caption(string text, int x,int y,int w,int h,float px,bool bold,Color color) {
            var label=new Label { Text=text, ForeColor=color, Font=Face(px,bold), UseMnemonic=false,
                Bounds=new Rectangle(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,AutoSize=false };
            Controls.Add(label);
            return label;
        }
        Button ActionButton(string text,int x,int y,int w,int h,bool main) {
            var b = new Button { Text=text,FlatStyle=FlatStyle.Flat,BackColor=main?Accent:Color.White,
                ForeColor=main?Color.White:Ink,Font=Face(main?16:14,main),
                Bounds=new Rectangle(x,y,w,h), Cursor=Cursors.Hand };
            b.FlatAppearance.BorderSize=main?0:1;
            b.FlatAppearance.BorderColor=Edge;
            b.FlatAppearance.MouseOverBackColor=main?Color.FromArgb(0,90,82):Color.FromArgb(236,245,244);
            Controls.Add(b);
            return b;
        }
        internal Setup() {
            SuspendLayout();
            Text="红警 3  |  高帧率与自动修理";
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            Font=Face(14,false);
            BackColor=Color.White;
            Icon=Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            // Show the full Steam library path where space permits.
            int width;
            using(var screen=Graphics.FromHwnd(IntPtr.Zero)) {
                int available=(int)(Screen.PrimaryScreen.WorkingArea.Width*96/screen.DpiX);
                width=Math.Max(624,Math.Min(744,available-36));
            }
            ClientSize=new Size(width,386);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            var header=new Panel {Bounds=new Rectangle(0,0,width,116),BackColor=Ink};
            header.Paint+=delegate(object unused,PaintEventArgs ev){
                var g=ev.Graphics;
                g.ScaleTransform(header.Width/(float)width,header.Height/116f);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var line=new Pen(Color.FromArgb(61,93,109),3))
                using(var bright=new Pen(Color.FromArgb(91,225,198),3))
                for(int n=0;n<22;n++) {
                    double a=(165+n*10)*Math.PI/180;
                    float x=(float)Math.Cos(a),y=(float)Math.Sin(a);
                    g.DrawLine(n<17?bright:line,width-92+55*x,83+55*y,width-92+65*x,83+65*y);
                }
                using(var title=Face(26,true))
                using(var small=Face(14,false))
                using(var value=Face(27,true))
                using(var mint=new SolidBrush(Color.FromArgb(134,235,214))) {
                    g.DrawString("红警 3  高帧率与自动修理",title,Brushes.White,25,24);
                    g.DrawString("原版与日冕    /    SAGE Unlocked    /    v1.3",small,mint,28,70);
                    g.DrawString("120",value,Brushes.White,width-121,43);
                    g.DrawString("默认 FPS",small,mint,width-124,78);
                }
            };
            Controls.Add(header);
            Caption("红警 3 游戏目录",26,133,218,26,16,true,Ink);
            Caption("支持红警 3  1.12 / 1.13",width-190,134,175,24,14,false,Muted);
            path.SetBounds(30,170,width-163,30);
            path.Font=Face(14,false);
            path.DropDownWidth=width-60;
            path.MaxDropDownItems=6;
            path.AccessibleName="游戏目录";
            Controls.Add(path);
            browse=ActionButton("选择目录",width-123,167,93,32,false);
            status=Caption("",26,208,width-54,52,14,false,Muted);
            progress.SetBounds(30,266,width-60,4);
            progress.Style=ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed=25;
            progress.Visible=false;
            Controls.Add(progress);
            Controls.Add(new Panel{Bounds=new Rectangle(30,279,width-60,1),BackColor=Edge});
            Caption("单机默认开启 1.5 倍视距和自动修理",26,299,283,23,14,false,Ink);
            Caption("联机时关闭额外视距和自动修理",26,324,283,23,14,false,Muted);
            restore=ActionButton("还原备份",width-309,301,113,47,false);
            install=ActionButton("一键安装",width-183,301,153,47,true);
            path.TextChanged+=delegate { if(!busy) UpdateState(); };
            path.SelectionChangeCommitted+=delegate { BeginInvoke(new Action(ShowFolderName)); };
            browse.Click+=delegate {
                using(var d=new FolderBrowserDialog {Description="选择红警 3 安装目录或它的 Data 文件夹",ShowNewFolderButton=false}) {
                    d.SelectedPath=GameLocator.Normalize(path.Text)??"";
                    if(d.ShowDialog(this)==DialogResult.OK) {
                        path.Text=GameLocator.Normalize(d.SelectedPath)??d.SelectedPath;
                        ShowFolderName();
                    }
                }
            };
            install.Click+=delegate { Start(false); };
            restore.Click+=delegate { Start(true); };
            FormClosing+=delegate(object o,FormClosingEventArgs e) { if(writing)e.Cancel=true; };
            FormClosed+=delegate { paths.Dispose(); };
            Shown+=delegate { FindGames(); };
            SetBusy(true,"正在查找红警 3 安装目录…");
            ResumeLayout(true);
        }
        void SetBusy(bool value,string msg) {
            busy=value;
            progress.Visible=value;
            browse.Enabled=path.Enabled=!busy;
            if(value) {
                status.ForeColor=Muted;
                status.Text=msg;
                install.Enabled=restore.Enabled=false;
            } else UpdateState();
        }
        void FindGames() {
            var w=new BackgroundWorker();
            w.DoWork+=delegate(object o,DoWorkEventArgs e){e.Result=GameLocator.Find();};
            w.RunWorkerCompleted+=delegate(object o,RunWorkerCompletedEventArgs e) {
                if(IsDisposed || Disposing)return;
                if(e.Error==null) {
                    foreach(string s in (List<string>)e.Result) path.Items.Add(s);
                    if(path.Items.Count==1) path.SelectedIndex=0;
                }
                SetBusy(false,"");
                if(path.Items.Count>1)status.Text="发现多个游戏目录，请在下拉列表中选择要安装的版本。";
                if(install.Enabled){ ShowFolderName(); install.Focus(); }
            };
            w.RunWorkerAsync();
        }
        void ShowFolderName() {
            path.Select(path.Text.Length,0);
        }
        void UpdateState() {
            string root=GameLocator.Normalize(path.Text);
            paths.SetToolTip(path,root??path.Text);
            bool valid=root!=null, backup=valid && InstallerEngine.HasBackup(root);
            bool current=valid && InstallerEngine.IsInstalled(root);
            install.Enabled=valid;
            restore.Enabled=backup;
            install.Text=current?"重新安装":"一键安装";
            status.ForeColor=valid?Accent:Muted;
            if(!valid)status.Text="选择含 RA3.exe 的游戏目录，或里面的 Data 文件夹。\r\n请别选日冕启动器目录或文档里的 Mods 文件夹。";
            else {
                bool config=File.Exists(Path.Combine(root, "Data", "SAGEUnlocked.ini"));
                status.Text=(current?"已安装 v1.3。":"已找到红警 3。")+"请先退出游戏。"
                    +(config?"会保留现有配置。":"将使用默认的 120 帧配置。")
                    +"\r\n"+(backup?"已保留首次安装前的备份，点“还原备份”可恢复。":"安装器会先备份同名文件，再写入补丁。");
            }
        }
        void Start(bool undo) {
            if(busy)return;
            string root=GameLocator.Normalize(path.Text);
            if(root==null){UpdateState();return;}
            if(undo && MessageBox.Show(this,"将恢复首次安装前的文件和配置。请先保存想保留的自定义设置。\r\n\r\n"+root+"\r\n\r\n确认还原吗？","还原备份",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            writing=true;
            SetBusy(true,undo?"正在检查备份并恢复原文件…":"正在备份、安装并校验文件…");
            var w=new BackgroundWorker();
            w.DoWork+=delegate { if(undo)InstallerEngine.Restore(root);else InstallerEngine.Install(root); };
            w.RunWorkerCompleted+=delegate(object o,RunWorkerCompletedEventArgs e){
                writing=false;
                SetBusy(false,"");
                if(e.Error!=null) {
                    status.ForeColor=Color.FromArgb(164,52,35);
                    string problem=e.Error is UnauthorizedAccessException ? "当前账号没有写入权限。请检查游戏目录权限后重试。" : e.Error.Message;
                    status.Text=undo?"还原未完成，请查看提示。":"安装未完成，请查看提示。";
                    MessageBox.Show(this,problem,"红警 3 高帧率与自动修理",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
                status.ForeColor=Accent;
                status.Text=undo?"还原完成。已恢复首次安装前的文件和配置。":"安装完成，文件已校验。关掉本窗口，照常启动原版或日冕。\r\n单机按 Ctrl + Alt + R 可切换自动修理。";
            };
            w.RunWorkerAsync();
        }
        [STAThread] static void Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Setup());
        }
    }
}
