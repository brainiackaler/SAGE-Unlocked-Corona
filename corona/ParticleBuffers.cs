// Only affects the RA3 particle renderer. The original free list, growth policy,
// particle simulation, shader parameters, stride and draw calls stay intact.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

public static class ParticleBuffers
{
    const int CountOffset = 13, InitCall = 19, GrowthCall = 13;
    const int LoadOffset = 24, LoadSize = 42;
    const int VertexCount = 0x63, ByteCount = 0x102;
    internal const string Init = "8D 4C 24 2C 89 45 04 E8 ?? ?? ?? ?? BE 20 00 00 00 8B CD E8 ?? ?? ?? ?? 83 EE 01 75 F4 BB 01 00 00 00";
    internal const string Expand = "8B 51 2C 3B 51 30 8D 71 2C 8B F9 75 0C E8 ?? ?? ?? ?? 8B 06 3B 46 04 74 10 8B 4F 30";
    internal const string Allocate = "83 EC 18 53 55 56 57 8B F9 8B 47 20 2B 47 1C 8B 57 30 8D 6F 1C";
    internal const string Load = "8B 41 0C 8B 70 1C 8B 15 ?? ?? ?? ?? 89 7E 08 C1 E7 04 03 7A 1C 8B 47 08 " +
        "8B 14 87 8B 42 10 99 F7 79 24 8D 7E 10 8B D8 89 5E 0C";

    public sealed class Sites
    {
        public int Count, Factory, Read, Vertices;
    }

    static IntPtr recoveries;
    public static int Recoveries { get { return recoveries == IntPtr.Zero ? 0 : Marshal.ReadInt32(recoveries); } }

    static long Target(byte[] image, int site)
    {
        return (long)site + 5 + BitConverter.ToInt32(image, site + 1);
    }

    public static Sites Inspect(byte[] image)
    {
        int init = AutoZoom.FindUnique(image, Init);
        int expand = AutoZoom.FindUnique(image, Expand);
        int allocate = AutoZoom.FindUnique(image, Allocate);
        int read = AutoZoom.FindUnique(image, Load);
        // Both initial and late buffers must use this exact factory.
        if (Target(image, init + InitCall) != allocate || Target(image, expand + GrowthCall) != allocate)
            throw new InvalidDataException("Particle allocation calls disagree");
        if (allocate > image.Length - ByteCount - 4 ||
            image[allocate + VertexCount - 1] != 0x68 || image[allocate + ByteCount - 1] != 0x68)
            throw new InvalidDataException("Unexpected particle buffer constructor");
        int vertices = BitConverter.ToInt32(image, allocate + VertexCount);
        if (vertices != 2048 || BitConverter.ToInt32(image, allocate + ByteCount) != vertices * 40)
            throw new InvalidDataException("Unexpected particle buffer size");
        return new Sites { Count = init + CountOffset, Read = read + LoadOffset, Factory = allocate, Vertices = vertices };
    }

    // Normal path: the two original loads, preserving flags. When the selected
    // resource is temporarily absent, only its immutable vertex count is needed.
    // EDX is overwritten by the game's CDQ before it divides by the native stride.
    // No other slot is used as a substitute and no D3D resource is fabricated.
    public static byte[] MakeCapacityStub(uint counter, int vertices)
    {
        var code = new List<byte>(new byte[] {
            0x8B, 0x14, 0x87,                     // mov edx,[edi+eax*4]
            0x9C, 0x85, 0xD2, 0x74, 5,             // pushfd, test edx,edx, jz missing
            0x8B, 0x42, 0x10, 0x9D, 0xC3,          // mov eax,[edx+10h], popfd, ret
            0xF0, 0xFF, 0x05 });                  // missing: lock inc [counter]
        code.AddRange(BitConverter.GetBytes(counter));
        code.Add(0xB8); code.AddRange(BitConverter.GetBytes(vertices));
        code.AddRange(new byte[] { 0x9D, 0xC3 });
        return code.ToArray();
    }

    internal static void Install(string dir, Lazy<ExtensionImage> game)
    {
        string ini = Path.Combine(dir, "SAGEUnlocked.ini");
        if (!File.Exists(ini)) return;
        if (!AutoZoom.RenderEnabled(AutoZoom.ReadIni(ini, "particlecapacity"))) return;
        ExtensionImage source = game.Value;
        Sites sites = Inspect(source.Bytes);
        RenderPatch.Check(source, sites.Factory, ByteCount + 4);
        IntPtr counter = Marshal.AllocHGlobal(4);
        bool active = false;
        try
        {
            Marshal.WriteInt32(counter, 0);
            byte[] stub = MakeCapacityStub(unchecked((uint)counter.ToInt32()), sites.Vertices);
            RenderPatch.Call(source, sites.Read, stub, sites.Read - LoadOffset, LoadSize, ref active);
            AutoZoom.Log(dir, "Particle capacity guard active, vertices=" + sites.Vertices);
        }
        finally
        {
            if (active) recoveries = counter;
            else Marshal.FreeHGlobal(counter);
        }
    }
}
