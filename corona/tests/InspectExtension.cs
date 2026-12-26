using System;
using System.IO;
using System.Linq;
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
            VerifyRepairDefaults();
            VerifySignatures();
            VerifyBatchIndex();
            VerifySections();
            string output = args[0];
            VerifyRenderSettings();
            File.WriteAllBytes(Path.Combine(output, "particle-capacity.bin"),
                ParticleBuffers.MakeCapacityStub(0x900000, 2048));
            File.WriteAllBytes(Path.Combine(output, "frame-wait.bin"),
                FrameWait.MakeStub(0x900000, 0x1234, 0x200000, 0x200100));
            File.WriteAllBytes(Path.Combine(output, "reset-stub.bin"),
                AutoZoom.MakeStub(0x900000, 0xA00000));
            File.WriteAllBytes(Path.Combine(output, "startup-stub.bin"),
                StartupZoom.MakeFrameStub(0x100000, 0x100800, 0xA00000, 0x900000, 0xE00000, 0x200000));
            File.WriteAllBytes(Path.Combine(output, "frame-stub.bin"),
                TraceHooks.FrameStub(0x100000, 0x100800, 0xA00000));
            File.WriteAllBytes(Path.Combine(output, "setter-stub.bin"),
                TraceHooks.SetterStub(0x100000, 0x100800, 0xA00000, new byte[] { 0xA1, 0, 0, 0x90, 0 }));
            var repairSites = new AutoRepair.Sites {
                Game=0x900000, Network=0x900004, Players=0x900008, Queue=0x90000C,
                CreateMessage=0x200000, AddObjectId=0x200100, IsRepairing=0x200400
            };
            File.WriteAllBytes(Path.Combine(output, "repair-stub.bin"),
                AutoRepair.MakeStub(0x100000, 0x100800, 0xA00000, repairSites, 0x200300, false));
            File.WriteAllBytes(Path.Combine(output, "repair-pristine-stub.bin"),
                AutoRepair.MakeStub(0x100000, 0x100800, 0xA00000, repairSites, 0x200300, true));

            Assembly core = Assembly.LoadFile(Path.GetFullPath(args[1]));
            var entry = core.GetType("SAGEUnlocked.DllEntry", true).GetMethod("Run", new Type[] { typeof(string) });
            if (entry == null || !entry.IsStatic || entry.ReturnType != typeof(int))
                throw new MissingMethodException("Expected static int SAGEUnlocked.DllEntry.Run(string)");
            Console.WriteLine("Core entry verified: " + core.GetName().Name + " " + entry);
            VerifyParticleShader(core);
            var expiryStub = core.GetType("Program", true).GetMethod("MakeParticleExpiryStub", StaticMethods);
            File.WriteAllBytes(Path.Combine(output, "particle-expiry-stub.bin"),
                (byte[])expiryStub.Invoke(null, new object[] { 0x100000u, 0xE00000u, 29u }));

            if (args.Length == 3)
            {
                byte[] image = AutoZoom.MapImage(File.ReadAllBytes(args[2]));
                if (!AutoZoom.ReadImage(args[2], image.Length).SequenceEqual(image))
                    throw new InvalidDataException("File and memory streams differ");
                try { AutoZoom.ReadImage(args[2], image.Length - 1); throw new Exception("Module size mismatch accepted"); }
                catch (InvalidDataException) { }
                int reset = AutoZoom.FindUnique(image, AutoZoom.ResetPattern);
                int network = AutoZoom.FindUnique(image, AutoZoom.NetworkPattern);
                int frame = AutoZoom.FindUnique(image, TraceHooks.FramePattern);
                int setter = AutoZoom.FindUnique(image, TraceHooks.SetterPattern);
                int clock = AutoZoom.FindUnique(image, StartupZoom.ClockPattern);
                Console.WriteLine("Reset RVA: 0x{0:X}, network RVA: 0x{1:X}, frame RVA: 0x{2:X}, setter RVA: 0x{3:X}",
                    reset, network, frame, setter);
                Console.WriteLine("Game-system global: 0x{0:X}", BitConverter.ToUInt32(image, clock + 2));
                VerifyParticleSites(core, image);
                int wait = FrameWait.Locate(image);
                Console.WriteLine("Frame wait RVA 0x{0:X}", wait);
                RejectChanged(image, wait + 2, FrameWait.Locate);
                RejectChanged(image, wait + 20, FrameWait.Locate);
                var pool = ParticleBuffers.Inspect(image);
                int count = pool.Count;
                Func<byte[],int> constructor = b => ParticleBuffers.Inspect(b).Count;
                RejectChanged(image, pool.Factory + 0x63, constructor);
                RejectChanged(image, pool.Factory + 0x102, constructor);
                RejectChanged(image, pool.Read + 3, constructor);
                Console.WriteLine("Particle capacity site RVA 0x{0:X}, vertices {1}", pool.Read, pool.Vertices);
                RejectChanged(image, count + 7, constructor);
                if (image[count] != 32) throw new InvalidDataException("Unexpected original particle count");
                Console.WriteLine("Particle pool constructor RVA 0x{0:X}, original count {1}", count, image[count]);
                RejectChanged(image, count, constructor);
                var prepare = typeof(SignatureIndex).GetMethod("Prepare", StaticMethods);
                prepare.Invoke(null, new object[] { image });
                if (AutoZoom.FindUnique(image, AutoZoom.ResetPattern) != reset ||
                    AutoZoom.FindUnique(image, AutoZoom.NetworkPattern) != network ||
                    AutoZoom.FindUnique(image, TraceHooks.FramePattern) != frame ||
                    AutoZoom.FindUnique(image, TraceHooks.SetterPattern) != setter ||
                    AutoZoom.FindUnique(image, StartupZoom.ClockPattern) != clock ||
                    FrameWait.Locate(image) != wait || ParticleBuffers.Inspect(image).Count != count)
                    throw new InvalidDataException("Batched game scan differs");
                var repair = AutoRepair.Inspect(image, 0x400000);
                Console.WriteLine("Repair sites: queue=0x{0:X}, player global=0x{1:X}, append ID=0x{2:X}, replay guard verified",
                    repair.CreateMessage, repair.Players, repair.AddObjectId);
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    const BindingFlags StaticMethods = BindingFlags.NonPublic | BindingFlags.Static;

    static void RejectChanged(byte[] image, int index, Func<byte[], int> locate)
    {
        image[index] ^= 1;
        try { locate(image); }
        catch (InvalidDataException) { return; }
        finally { image[index] ^= 1; }
        throw new InvalidDataException("Modified render code accepted");
    }

    static byte[] SectionFixture()
    {
        var file = new byte[1536];
        Action<int, int> put = (index, n) => Buffer.BlockCopy(BitConverter.GetBytes(n), 0, file, index, 4);
        put(0, 0x5A4D);
        put(0x3C, 128);
        put(128, 0x4550);
        put(132, (2 << 16) | 0x14C);
        put(148, (0x22 << 16) | 224);
        put(152, 0x10B);
        put(152 + 28, 0x400000);
        put(152 + 56, 12288);
        put(152 + 60, 512);
        int first = 152 + 224, second = first + 40;
        put(first + 12, 4096);
        put(first + 16, 512);
        put(first + 20, 1024);
        put(second + 12, 8192);
        put(second + 16, 512);
        put(second + 20, 512);
        for (int i = 512; i < file.Length; ++i) file[i] = (byte)(i % 251 + 1);
        return file;
    }

    static void VerifySections()
    {
        byte[] file = SectionFixture(), expected = new byte[12288];
        Buffer.BlockCopy(file, 0, expected, 0, 512);
        Buffer.BlockCopy(file, 1024, expected, 4096, 512);
        Buffer.BlockCopy(file, 512, expected, 8192, 512);
        if (!AutoZoom.MapImage(file).SequenceEqual(expected))
            throw new InvalidDataException("Mapped game image differs");
        foreach (int position in new[] { 0, 0x3C, 128, 132, 152, 212, 376 + 12, 376 + 16, 376 + 20 })
        {
            byte[] invalid = (byte[])file.Clone();
            Buffer.BlockCopy(BitConverter.GetBytes(-1), 0, invalid, position, 4);
            try { AutoZoom.MapImage(invalid); }
            catch (InvalidDataException) { continue; }
            throw new InvalidDataException("Malformed header or section accepted");
        }
        Console.WriteLine("PASS: PE headers, reordered raw ranges, gaps, virtual tail and invalid sections");
    }

    static void VerifyBatchIndex()
    {
        byte[] image = { 0x55, 1, 2, 3, 1, 2, 4, 8, 8, 8 };
        string[] patterns = { "01 02 03", "01 02 04", "?? 02 04", "55 ?? 02 03", "01 02", "01 02",
            "08 08", "08 08 08", "?? 55 01", "01 02 88", "08 08 08 ??", "55 01 02 03 01 02 04 08 08 08" };
        var index = new SignatureIndex(image, patterns);
        foreach (string pattern in patterns)
        {
            int original = -1, batch = -1;
            try { original = AutoZoom.FindUnique(image, pattern); } catch (InvalidDataException) { }
            try { batch = index.FindUnique(pattern); } catch (InvalidDataException) { }
            if (original != batch) throw new InvalidDataException("Batched search disagrees on " + pattern);
        }
        Console.WriteLine("PASS: one-pass signatures, shared prefixes, overlaps, both ends and missing bytes");
    }

    static void VerifyRenderSettings()
    {
        if (!AutoZoom.RenderEnabled("") || !AutoZoom.RenderEnabled("1") ||
            AutoZoom.RenderEnabled("0") || AutoZoom.RenderEnabled("11") || AutoZoom.RenderEnabled("invalid"))
            throw new InvalidDataException("Render feature selection failed");
        Console.WriteLine("PASS: render defaults, opt-out and invalid values");
    }

    static void VerifySignatures()
    {
        byte[] image = { 1, 2, 1, 2, 0xFE };
        if (AutoZoom.FindUnique(image, "01 ?? 01") != 0 ||
            AutoZoom.FindUnique(image, "?? 02 FE") != 2 ||
            AutoZoom.FindUnique(image, "FE") != 4)
            throw new InvalidDataException("Signature boundaries are incorrect");
        foreach (string pattern in new[] { "01 02", "01 ??", "??", "", "FE 01", "01 02 01 02 FE FF" })
        {
            try { AutoZoom.FindUnique(image, pattern); }
            catch (InvalidDataException) { continue; }
            throw new InvalidDataException("Ambiguous or absent signature accepted");
        }
        Console.WriteLine("PASS: unique, ambiguous, missing and boundary signatures");
    }

    static void VerifyRepairDefaults()
    {
        foreach (string settings in new string[] { null, "", "fps=120\nautozoom=1", "; autorepair=0\n# autorepair=0", "autorepair=1", " AUTOREPAIR = 1 ; enabled\r\n", "autorepair=1 # enabled" })
            if (!AutoRepair.EnabledInConfig(settings)) throw new InvalidDataException("Repair must default on without an opt-out");
        foreach (string settings in new string[] { "autorepair=0", "autorepair = 0 ; disabled", "autorepair=10", "autorepair=", "autorepair=invalid" })
            if (AutoRepair.EnabledInConfig(settings)) throw new InvalidDataException("Repair opt-out or invalid value was ignored");
        Console.WriteLine("PASS: repair defaults on for existing/missing settings; explicit opt-out and invalid values disable it");
    }

    static void VerifyParticleShader(Assembly core)
    {
        MethodInfo edit = core.GetType("ParticleShader", true).GetMethod("Edit", StaticMethods);
        uint[] shader = {
            0xFFFE0300,
            0x03000002, 0x80010000, 0xA0000026, 0x91FF0001, // add r0.x, c38.x, -v1.w
            0x0300000C, 0x80020001, 0x90FF0000, 0x80000000, // slt r1.y, v0.w, r0.x
            0x02000006, 0x80040001, 0x90FF0000,             // rcp r1.z, v0.w
            0x03000005, 0x80080001, 0x80000000, 0x80AA0001, // mul r1.w, r0.x, r1.z
            0x0000FFFF
        };
        uint[] edited = (uint[])edit.Invoke(null, new object[] { shader, 0.875f });
        uint[] expected = {
            0xFFFE0300,
            0x05000051, 0xA00F00FF, 0x3F600000, 0x3F800000, 0, 0, // def c255, 0.875, 1, 0, 0
            0x03000002, 0x80010000, 0xA0000026, 0x91FF0001,
            0x03000002, 0x80020001, 0x80000000, 0xA10000FF,       // add r1.y, r0.x, -c255.x
            0x0300000C, 0x80020001, 0x90FF0000, 0x80550001,       // slt r1.y, v0.w, r1.y
            0x02000006, 0x80040001, 0x90FF0000,
            0x03000005, 0x80080001, 0x80000000, 0x80AA0001,
            0x0300000A, 0x80080001, 0x80FF0001, 0xA05500FF,       // min r1.w, r1.w, c255.y
            0x0000FFFF
        };
        if (edited == null || !edited.SequenceEqual(expected))
            throw new InvalidDataException("Particle shader expiry or colour clamp is incorrect");
        shader[4] = 0x91FF0002; // A different vertex input is outside the particle signature.
        if (edit.Invoke(null, new object[] { shader, 0.875f }) != null)
            throw new InvalidDataException("An unrelated shader matched the particle signature");
        Console.WriteLine("PASS: particle expiry, colour clamp and shader signature");
    }

    static void VerifyParticleSites(Assembly core, byte[] image)
    {
        Type patcher = core.GetType("Program", true);
        uint render = (uint)patcher.GetMethod("FindRenderFps", StaticMethods).Invoke(null, new object[] { image });
        object[] expiryArgs = { image, render, 0u };
        uint expiry = (uint)patcher.GetMethod("FindParticleExpiry", StaticMethods).Invoke(null, expiryArgs);
        object clock = patcher.GetMethod("FindEffectClock", StaticMethods).Invoke(null, new object[] { image, render });
        if (expiry == 0 || clock == null)
            throw new InvalidDataException("RA3 particle expiry or clock signature is missing");
        Console.WriteLine("Particle expiry call: 0x{0:X}, W3D time: 0x{1:X}", expiry, expiryArgs[2]);
    }
}
