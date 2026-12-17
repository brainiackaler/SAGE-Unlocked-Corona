using System;
using System.IO;
using System.Linq;
using System.Reflection;

// Load the packaged GUI without opening it. Only operate on temporary fixture directories.
static class InstallerEngine {
 static readonly Assembly Setup = Assembly.LoadFile(Path.GetFullPath("CoronaSetup.exe"));
 static object Invoke(string type, string method, string path) {
  var target=Setup.GetType("CoronaPack."+type,true).GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic);
  try { return target.Invoke(null,new object[]{path}); }
  catch(TargetInvocationException e) { throw e.InnerException; }
 }
 public static void Install(string root) { Invoke("InstallerEngine","Install",root); }
 public static void Restore(string root) { Invoke("InstallerEngine","Restore",root); }
 public static bool HasBackup(string root) { return (bool)Invoke("InstallerEngine","HasBackup",root); }
 public static bool IsInstalled(string root) { return (bool)Invoke("InstallerEngine","IsInstalled",root); }
 public static string Normalize(string path) { return (string)Invoke("GameLocator","Normalize",path); }
}
class Test {
 static readonly string[] N={"CnCFpsUnlocker.original.dll","CnCFpsUnlocker.dll","SAGEUnlocked.ini","d3d9.dll"};
 static readonly string Root=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"游戏 测试-"+Guid.NewGuid().ToString("N")));
 static readonly string D=Path.Combine(Root,"Data"), B=Path.Combine(Root,"SAGE-Corona-Backup");
 static string F(int k) { return Path.Combine(D,N[k]); }
 static void Check(bool ok, string why){if(!ok)throw new Exception(why);}
 static void Expect(Action action, string reason) {try{action();}catch(IOException){Console.WriteLine("EXPECTED "+reason);return;}throw new Exception("No error: "+reason);}
 static bool Matches(int k) {return File.ReadAllBytes(F(k)).SequenceEqual(File.ReadAllBytes(N[k]));}
 static void Main() {
  Directory.CreateDirectory(D);
  Check(InstallerEngine.Normalize(Root)==null && InstallerEngine.Normalize("")==null,"Invalid install accepted");
  Expect(()=>InstallerEngine.Install(Root),"invalid root");
  Expect(()=>InstallerEngine.Restore(Root),"invalid restore");
  File.WriteAllText(Path.Combine(D,"ra3_1.12.game"),"stub");
  Check(InstallerEngine.Normalize(Root)==Root && InstallerEngine.Normalize(D)==Root,"1.12 game and Data path");
  File.WriteAllText(Path.Combine(D,"unrelated.bin"),"unrelated");
  Expect(()=>InstallerEngine.Restore(Root),"missing backup");
  InstallerEngine.Install(Root);
  Check(InstallerEngine.HasBackup(Root)&&InstallerEngine.IsInstalled(Root),"install state");
  for(int i=0;i<4;i++)Check(Matches(i),"resource mismatch");
  File.WriteAllText(F(2),"fps=60");
  File.Delete(F(1));
  Check(!InstallerEngine.IsInstalled(Root),"missing DLL");
  InstallerEngine.Install(Root);
  Check(File.ReadAllText(F(2))=="fps=60"&&Matches(1),"repair and preserve settings");
  InstallerEngine.Restore(Root);
  for(int i=0;i<4;i++)Check(!File.Exists(F(i)),"empty restore");
  Check(!Directory.Exists(B),"backup retained");
  Console.WriteLine("PASS absent install, repair, preserve settings, restore");
  byte[] userIni = System.Text.Encoding.UTF8.GetBytes("; 个性配置\r\nfps=90\r\nzoom=1.25\r\nautorepair=0\r\n");
  File.WriteAllBytes(F(2),userIni);
  InstallerEngine.Install(Root);
  Check(File.ReadAllBytes(F(2)).SequenceEqual(userIni),"first upgrade discarded custom settings");
  File.WriteAllText(F(2),"fps=75");
  InstallerEngine.Install(Root);
  Check(File.ReadAllText(F(2))=="fps=75","reinstall discarded later edits");
  File.WriteAllText(F(3),"a different d3d9 tool");
  Expect(()=>InstallerEngine.Restore(Root),"foreign loader after installation");
  Check(InstallerEngine.HasBackup(Root) && File.ReadAllText(F(3))=="a different d3d9 tool","loader conflict lost data");
  File.Copy(N[3],F(3),true);
  InstallerEngine.Restore(Root);
  Check(File.ReadAllBytes(F(2)).SequenceEqual(userIni),"lost original INI");
  Console.WriteLine("PASS manual opt-out, custom FPS, reinstall, loader replacement and restore");
  File.Move(Path.Combine(D,"ra3_1.12.game"),Path.Combine(D,"RA3_1.13.game"));
  Check(InstallerEngine.Normalize("\""+D+"\\\"")==Root,"quoted 1.13 Data path");
  File.WriteAllText(F(0),"old core"); File.WriteAllText(F(1),"old plugin"); File.WriteAllText(F(2),"old settings");
  File.WriteAllText(F(3),"unknown");
  Expect(()=>InstallerEngine.Install(Root),"foreign loader");
  Check(!Directory.Exists(B)&&File.ReadAllText(F(3))=="unknown","foreign loader was overwritten");
  File.Copy(N[3],F(3),true);
  using(var handle=File.Open(F(1),FileMode.Open,FileAccess.Read,FileShare.Read)){
   Expect(()=>InstallerEngine.Install(Root),"locked second DLL");
   Check(File.ReadAllText(F(0))=="old core"&&File.ReadAllText(F(1))=="old plugin"&&!Directory.Exists(B),"failed rollback");
  }
  Console.WriteLine("PASS partial install rollback");
  InstallerEngine.Install(Root);
  for(int i=0;i<4;i++)if(i!=2)Check(Matches(i),"mixed install mismatch");
  Check(File.ReadAllText(F(2))=="old settings","manual settings were reset on first upgrade");
  byte[] copy=File.ReadAllBytes(Path.Combine(B,N[0]+".bak"));
  File.WriteAllText(Path.Combine(B,N[0]+".bak"),"invalid");
  Check(!InstallerEngine.HasBackup(Root),"bad backup trusted");
  Expect(()=>InstallerEngine.Restore(Root),"backup corruption");
  Expect(()=>InstallerEngine.Install(Root),"overwrite damaged backup");
  File.WriteAllBytes(Path.Combine(B,N[0]+".bak"),copy);
  Check(InstallerEngine.HasBackup(Root),"backup not valid");
  using(var handle=File.Open(F(1),FileMode.Open,FileAccess.Read,FileShare.Read)){
   Expect(()=>InstallerEngine.Restore(Root),"locked second DLL on restore");
   Check(Matches(0)&&Matches(1)&&Directory.Exists(B),"failed restore rollback");
  }
  Console.WriteLine("PASS corrupted backup stops and restore rollback");
  InstallerEngine.Install(Root);
  InstallerEngine.Restore(Root);
  Check(File.ReadAllText(F(0))=="old core"&&File.ReadAllText(F(1))=="old plugin"&&File.ReadAllText(F(2))=="old settings"&&Matches(3)&&!Directory.Exists(B),"original recovery");
  Check(File.ReadAllText(Path.Combine(D,"unrelated.bin"))=="unrelated","unexpected changes");
  Console.WriteLine("PASS preserving original files on repeated install, 1.12, 1.13");
  Directory.CreateDirectory(B);File.WriteAllText(Path.Combine(B,"unrelated"),"safe");
  Expect(()=>InstallerEngine.Install(Root),"unrelated folder collision");
  Check(File.ReadAllText(Path.Combine(B,"unrelated"))=="safe","other folder modified");
  Console.WriteLine("PASS all checks");
 }
}
