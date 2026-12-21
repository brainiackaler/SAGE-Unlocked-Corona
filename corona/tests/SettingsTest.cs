using System;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;

// Use the packaged EXE. This test never shows the window, probes actual games or
// sends input to the desktop. All file writes are confined to disposable fixtures.
class SettingsTest
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    static readonly Assembly App = Assembly.LoadFile(Path.GetFullPath("CoronaSetup.exe"));
    static readonly Type Engine = App.GetType("CoronaPack.InstallerEngine",true);
    static readonly Type Window = App.GetType("CoronaPack.Setup",true);
    static readonly Type Settings = App.GetType("CoronaPack.ModSettings",true);
    static readonly Type Document = App.GetType("CoronaPack.SettingsDocument",true);
    static readonly string Root = Path.GetFullPath("Settings-"+Guid.NewGuid().ToString("N"));
    static readonly string Data = Path.Combine(Root,"Data"), Ini = Path.Combine(Data,"SAGEUnlocked.ini");
    static Form form;

    static void Check(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
    static T Field<T>(object value, string name) { return (T)value.GetType().GetField(name,Private).GetValue(value); }
    static T Control<T>(string name) { return Field<T>(form,name); }
    static object Call(string method, params object[] args)
    {
        return Engine.GetMethod(method,Static).Invoke(null,args);
    }

    static object New(Type type, params object[] values)
    {
        return Activator.CreateInstance(type,Private,null,values,CultureInfo.InvariantCulture);
    }

    static void ExpectError(Action action, Type type)
    {
        try { action(); }
        catch (TargetInvocationException error)
        {
            if (type.IsInstanceOfType(error.InnerException)) return;
            throw;
        }
        throw new Exception("Expected "+type.Name);
    }

    static byte[] Render(object document, object options)
    {
        return (byte[])Document.GetMethod("Render",Private).Invoke(document,new[] { options });
    }

    static void VerifyFormats()
    {
        const string sample = "; 中文注释\r\n  FpS  =  60 \t; target\nzoom = 1.25 # zoom\r\nautozoom=0\n"+
            "autozoomtrace=1\r\n  AutoRepair = 1 # enabled\ncustom=KEEP\nfps=135";
        string expected = sample.Replace("  60 ","  165 ").Replace("1.25","1.4").Replace("autozoom=0","autozoom=1")
            .Replace("Repair = 1","Repair = 0");
        var selected = New(Settings,165,1.4m,true,false);
        foreach (Encoding enc in new Encoding[] { new UTF8Encoding(false), Encoding.UTF8, Encoding.Unicode,
            Encoding.BigEndianUnicode, Encoding.UTF32, Encoding.GetEncoding(936) })
        {
            byte[] input = enc.GetPreamble().Concat(enc.GetBytes(sample)).ToArray();
            var doc = New(Document,input);
            var unchanged = Field<object>(doc,"Values");
            Check(Field<int>(unchanged,"Fps")==60 && Field<decimal>(unchanged,"Zoom")==1.25m,
                "INI did not read original values");
            Check(Render(doc,unchanged).SequenceEqual(input),"no-op save changed original bytes");
            Check(Render(doc,selected).SequenceEqual(enc.GetPreamble().Concat(enc.GetBytes(expected))),
                "lost format, comments or custom settings: "+enc.WebName);
        }
        foreach (string old in new[] { "", "  fps=0\n; zoom=1", "zoom=1\nautozoom=1", "zoom=2\nautozoom=1",
            "fps=abc\nzoom=NaN\nautorepair=maybe", "zoom=1.33\nautozoom=0\nfps= ; ignored\nfps=90" })
        {
            object doc = New(Document,Encoding.UTF8.GetBytes(old));
            for (int fps=30;fps<=240;fps+=15)
            {
                decimal distance = fps==30 ? 1m : 1.35m;
                var allowed = New(Settings,fps,distance,fps%30==0,fps%45==0);
                var result = New(Document,Render(doc,allowed));
                var current = Field<object>(result,"Values");
                Check(Field<int>(current,"Fps")==fps && Field<decimal>(current,"Zoom")==distance,"round trip");
                Check(Field<bool>(current,"AutoRepair")== (fps%45==0) &&
                    Field<bool>(current,"AutoZoom")== (distance>1m && fps%30==0),"toggle round trip");
            }
        }
        ExpectError(()=>New(Settings,144,1m,false,true),typeof(ArgumentOutOfRangeException));
        ExpectError(()=>New(Settings,90,1.8m,true,true),typeof(ArgumentOutOfRangeException));
        ExpectError(()=>New(Document,new byte[]{0,1,0}),typeof(InvalidDataException));
        const string legacy = "fps=90 ; 帧率\r\nzoom=1.25 # 视距\r\nautozoom=1 # 开局\r\nautorepair=1 ; 修理";
        var oldIni = New(Document,Encoding.UTF8.GetBytes(legacy),true);
        var actual = Field<object>(oldIni,"Values");
        Check(Field<int>(actual,"Fps")==120 && Field<decimal>(actual,"Zoom")==1m && !Field<bool>(actual,"AutoZoom"),
            "legacy runtime rejects comments on fps, zoom and hash on autozoom");
        Check(Render(oldIni,actual).SequenceEqual(Encoding.UTF8.GetBytes(legacy)),"unexpected legacy rewrite");
        Check(Encoding.UTF8.GetString(Render(oldIni,selected))==
            "fps=165\r\n ; 帧率\r\nzoom=1.4\r\n # 视距\r\nautozoom=1\r\n # 开局\r\nautorepair=0 ; 修理",
            "legacy settings not readable or comments lost");
        Console.WriteLine("PASS settings round trips, 15 frame targets, preserved BOMs, comments, extras and invalid inputs");
    }

    static void VerifyFileSafety()
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data,"RA3_1.12.game"),"test only");
        var options = New(Settings,90,1.25m,true,false);
        var clean = Call("Inspect",Root);
        ExpectError(()=>Call("SaveSettings",clean,options),typeof(IOException));
        Check(!File.Exists(Ini),"unexpected pre-install write");
        Call("InstallSelected",clean,options);
        Check(File.ReadAllText(Ini).Contains("fps=90") && File.ReadAllText(Ini).Contains("autorepair=0"),
            "installer ignored choices");
        var open = Call("Inspect",Root);
        File.AppendAllText(Ini,"\r\n; a new external edit\r\n");
        byte[] latest = File.ReadAllBytes(Ini);
        ExpectError(()=>Call("SaveSettings",open,Call("Defaults")),typeof(IOException));
        ExpectError(()=>Call("InstallSelected",open,options),typeof(IOException));
        Check(File.ReadAllBytes(Ini).SequenceEqual(latest),"external edit lost");
        var reloaded = Call("Inspect",Root);
        using (File.Open(Ini,FileMode.Open,FileAccess.Read,FileShare.Read))
            ExpectError(()=>Call("SaveSettings",reloaded,Call("Defaults")),typeof(IOException));
        Check(File.ReadAllBytes(Ini).SequenceEqual(latest),"locked settings lost");
        Check(!Directory.GetFiles(Data,"*.tmp").Any(),"orphaned transaction");
        Check((bool)Call("HasBackup",Root),"lost installation backup");
        Call("Restore",Root);
        Check(!File.Exists(Ini),"restore failed");
        Console.WriteLine("PASS first install choices, external changes, locked INI and install backup");
    }

    static void Click(string name)
    {
        var control = Control<Control>(name);
        Check(control.Enabled,"disabled "+name);
        control.GetType().GetMethod("OnClick",Private).Invoke(control,new object[]{EventArgs.Empty});
    }

    static void Open()
    {
        form = (Form)Activator.CreateInstance(Window,true);
        var h = form.Handle;
        foreach (Control c in form.Controls) { var child = c.Handle; }
        Window.GetMethod("SetBusy",Private).Invoke(form,new object[] {false,""});
        Control<ComboBox>("path").Text = Data;
        Check(!form.Visible,"test form must stay hidden");
        Check(Control<Button>("install").Enabled,"fixture game not recognised");
        foreach (string name in new[] {"fpsList","zoomList"})
        {
            var list = Control<ComboBox>(name);
            Check(list.Height>=list.Font.Height && list.SelectedIndex>=0,"clipped or empty choice");
        }
    }

    static void VerifyUi()
    {
        Exception failure = null;
        int step = 0;
        var watch = Stopwatch.StartNew();
        var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += delegate {
            try
            {
                if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException("settings step "+step);
                if (form != null && Field<bool>(form,"busy")) return;
                switch (step++)
                {
                    case 0:
                        Open();
                        Check(!Control<Button>("save").Enabled,"settings save before installation");
                        Control<ComboBox>("fpsList").SelectedIndex = 4; // 90
                        Control<ComboBox>("zoomList").SelectedIndex = 5; // 1.25
                        Click("autoRepair");
                        Check(!File.Exists(Ini),"preview changed disk");
                        Click("install");
                        Check(!Control<Button>("install").Enabled,"double install");
                        break;
                    case 1:
                        Check(Control<Label>("status").Text.Contains("安装完成"),"installation failed");
                        Check(!Control<CheckBox>("autoRepair").Checked && Control<ComboBox>("fpsList").Text=="90 FPS",
                            "initial choices lost");
                        Click("extraZoom");
                        Check(!Control<CheckBox>("autoZoom").Checked && !Control<CheckBox>("autoZoom").Enabled,
                            "autozoom needs extra distance");
                        Click("extraZoom");
                        Check(Control<CheckBox>("autoZoom").Checked && Control<ComboBox>("zoomList").SelectedIndex==5,
                            "lost previous view");
                        Click("highFps");
                        Check(Control<ComboBox>("fpsList").SelectedIndex==0 && !Control<ComboBox>("fpsList").Enabled,
                            "FPS off did not select 30");
                        Click("reload");
                        Check(Control<ComboBox>("fpsList").SelectedIndex==4 && !Control<Button>("save").Enabled,
                            "discard did not reload");
                        Click("reset");
                        Check(Control<ComboBox>("fpsList").SelectedIndex==6 && Control<CheckBox>("autoRepair").Checked,
                            "reset ignored defaults");
                        Check(File.ReadAllText(Ini).Contains("fps=90"),"reset wrote without saving");
                        Click("save");
                        Check(!Control<Button>("save").Enabled && !Control<Button>("install").Enabled,"double save");
                        break;
                    case 2:
                        Check(Control<Label>("status").Text.Contains("设置已保存"),"save failed");
                        form.Dispose();
                        Open();
                        Check(Control<ComboBox>("fpsList").SelectedIndex==6 && Control<CheckBox>("autoRepair").Checked,
                            "reopen after save");
                        Click("highFps");
                        Click("extraZoom");
                        Click("autoRepair");
                        Click("save");
                        break;
                    case 3:
                        form.Dispose();
                        Open();
                        foreach (var key in new[] {"highFps","extraZoom","autoZoom","autoRepair"})
                            Check(!Control<CheckBox>(key).Checked,"disabled toggle lost: "+key);
                        foreach (string file in new[] {"CnCFpsUnlocker.dll","CnCFpsUnlocker.original.dll","d3d9.dll"})
                            Check(File.ReadAllBytes(Path.Combine(Data,file)).SequenceEqual(File.ReadAllBytes(file)),
                                "save changed a DLL");
                        Check((bool)Call("HasBackup",Root),"settings save removed backup");
                        File.WriteAllBytes(Ini,new byte[] {0,1,0});
                        Click("reload");
                        Check(Control<Button>("restore").Enabled && !Control<Button>("save").Enabled &&
                            !Control<Button>("install").Enabled,"invalid INI must not prevent backup recovery");
                        Call("Restore",Root);
                        Check(Directory.GetFiles(Data).Length==1,"restore after editing settings");
                        timer.Stop();
                        Application.ExitThread();
                        break;
                }
            }
            catch (Exception error) { failure=error; timer.Stop(); Application.ExitThread(); }
        };
        timer.Start();
        Application.Run();
        timer.Dispose();
        if (form!=null) form.Dispose();
        if (failure!=null) throw failure;
        Console.WriteLine("PASS hidden UI: toggle, select, install, undo, reset, save, reopen, verify DLLs and restore");
    }

    [STAThread] static int Main()
    {
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            VerifyFormats();
            VerifyFileSafety();
            VerifyUi();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
