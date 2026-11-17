using System;
using System.IO;
using System.Reflection;

public static class InspectExtension
{
    public static int Main(string[] args)
    {
        if (args.Length < 2 || args.Length > 3)
        {
            Console.Error.WriteLine("Usage: InspectExtension <output-directory> <core-dll> [game-file]");
            return 1;
        }
        try
        {
            string output = args[0];
            File.WriteAllBytes(Path.Combine(output, "reset-stub.bin"),
                AutoZoom.MakeStub(0x900000, 0xA00000));
            File.WriteAllBytes(Path.Combine(output, "startup-stub.bin"),
                StartupZoom.MakeFrameStub(0x100000, 0x100800, 0xA00000, 0x900000, 0xE00000, 0x200000));
            File.WriteAllBytes(Path.Combine(output, "frame-stub.bin"),
                TraceHooks.FrameStub(0x100000, 0x100800, 0xA00000));
            File.WriteAllBytes(Path.Combine(output, "setter-stub.bin"),
                TraceHooks.SetterStub(0x100000, 0x100800, 0xA00000, new byte[] { 0xA1, 0, 0, 0x90, 0 }));

            Assembly core = Assembly.LoadFile(Path.GetFullPath(args[1]));
            var entry = core.GetType("SAGEUnlocked.DllEntry", true).GetMethod("Run", new Type[] { typeof(string) });
            if (entry == null || !entry.IsStatic || entry.ReturnType != typeof(int))
                throw new MissingMethodException("Expected static int SAGEUnlocked.DllEntry.Run(string)");
            Console.WriteLine("Core entry verified: " + core.GetName().Name + " " + entry);

            if (args.Length == 3)
            {
                byte[] image = AutoZoom.MapImage(File.ReadAllBytes(args[2]));
                int reset = AutoZoom.FindUnique(image, AutoZoom.ResetPattern);
                int network = AutoZoom.FindUnique(image, AutoZoom.NetworkPattern);
                int frame = AutoZoom.FindUnique(image, TraceHooks.FramePattern);
                int setter = AutoZoom.FindUnique(image, TraceHooks.SetterPattern);
                int clock = AutoZoom.FindUnique(image, StartupZoom.ClockPattern);
                Console.WriteLine("Reset RVA: 0x{0:X}, network RVA: 0x{1:X}, frame RVA: 0x{2:X}, setter RVA: 0x{3:X}",
                    reset, network, frame, setter);
                Console.WriteLine("Game-system global: 0x{0:X}", BitConverter.ToUInt32(image, clock + 2));
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
