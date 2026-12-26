// Compile twice against the two bridge builds (without /define:INDEXED for 1.2).
// Times the enabled extensions' file reads, image mapping and code lookup only.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;

public static class ScanTime
{
    public static int Main(string[] args)
    {
        if (args.Length != 1) return 2;
        string path = args[0];
        Console.WriteLine("mode,version,index,timeMS,scanCpuMS,loadedBytes,fingerprint");
        using (Process process = Process.GetCurrentProcess())
        for (int i = 0; i < 4; ++i)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var cpu = process.TotalProcessorTime;
            var clock = Stopwatch.StartNew();
#if INDEXED
            byte[] image = AutoZoom.ReadImage(path);
            const string mode = "indexed";
            int loaded = image.Length;
            typeof(SignatureIndex).GetMethod("Prepare", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { image });
            FrameWait.Locate(image);
            ParticleBuffers.Inspect(image);
#else
            byte[] file = File.ReadAllBytes(path);
            byte[] image = AutoZoom.MapImage(file);
            const string mode = "repeat";
            int loaded = (image.Length + file.Length) * 2;
#endif
            int reset = AutoZoom.FindUnique(image, AutoZoom.ResetPattern);
            int network = AutoZoom.FindUnique(image, AutoZoom.NetworkPattern);
            int frame = AutoZoom.FindUnique(image, TraceHooks.FramePattern);
            int setter = AutoZoom.FindUnique(image, TraceHooks.SetterPattern);
            int time = AutoZoom.FindUnique(image, StartupZoom.ClockPattern);
#if INDEXED
            byte[] repairImage = image;
#else
            byte[] repairImage = AutoZoom.MapImage(File.ReadAllBytes(path));
#endif
            var a = AutoRepair.Inspect(repairImage, 0x400000);
            clock.Stop();
            double cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            string positions = String.Format("{0:X}/{1:X}/{2:X}/{3:X}/{4:X}/{5:X}/{6:X}/{7:X}",
                reset, network, frame, setter, time, a.CreateMessage, a.Players, a.AddObjectId);
            Console.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F3},{4:F3},{5},{6}",
                mode, Path.GetFileName(path), i, clock.Elapsed.TotalMilliseconds, cpuMs,
                loaded, positions));
        }
        return 0;
    }
}
