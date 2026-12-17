using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Runs the shipped scanner on the real x86 CPU, in a disposable process.
// This synthetic world does not load or alter a game installation.
public static class NativeRepairSmoke
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Entry();
    static uint memory;
    static void W(uint address, uint value) { Marshal.WriteInt32((IntPtr)address, unchecked((int)value)); }
    static uint R(uint address) { return unchecked((uint)Marshal.ReadInt32((IntPtr)address)); }
    static void Bytes(uint address, byte[] code) { Marshal.Copy(code, 0, (IntPtr)address, code.Length); }
    static byte[] Pointer(uint value) { return BitConverter.GetBytes(value); }
    static byte[] Join(params byte[][] pieces) {
        var result=new System.Collections.Generic.List<byte>(); foreach(var piece in pieces) result.AddRange(piece); return result.ToArray();
    }
    static void Require(bool pass, string reason) { if (!pass) throw new Exception(reason); }

    public static int Main()
    {
        try {
            memory=unchecked((uint)VirtualAlloc(IntPtr.Zero,(UIntPtr)0x800000,0x3000,0x40).ToInt64());
            if(memory==0) throw new Exception("Native fixture allocation failed");
            uint code=memory, data=memory+0x3000, globals=memory+0x4000;
            uint world=memory+0x5000, players=memory+0x6000, owner=memory+0x7000;
            uint buckets=memory+0x10000, objects=memory+0x20000, helpers=memory+0x600000;
            uint module=helpers+0x100, body=helpers+0x200, vtable=helpers+0x300;
            uint create=helpers+0x400, append=helpers+0x500, health=helpers+0x600, repairing=helpers+0x700;
            W(globals,world); W(globals+8,players); W(globals+12,helpers);
            W(players+0x28,owner); W(world+0x50,16); W(world+0xC0,buckets); W(world+0xC4,1741); W(world+0xC8,2000);
            for(uint i=0;i<2000;i++) {
                uint obj=objects+i*0x800, node=obj+0x500, template=obj+0x520, slot=buckets+(i%1741)*4;
                W(obj+4,template); W(template+0xC0,0x202); W(obj+0x418,owner); W(obj+0xDC,i+1);
                W(obj+0x33C,body); W(obj+0x384,module);
                W(node,i+1); W(node+4,obj); W(node+8,R(slot)); W(slot,node);
            }
            W(body,vtable); W(vtable+0x40,health); W(body+4,0x3F800000);
            Bytes(health,new byte[]{0xD9,0x41,4,0xC3});
            Bytes(repairing,new byte[]{0x0F,0xB6,0x41,0x30,0x83,0xE0,1,0xC2,4,0});
            Bytes(create,Join(new byte[]{0xB8},Pointer(helpers),new byte[]{0xC2,4,0}));
            Bytes(append,Join(new byte[]{0x8B,0x44,0x24,4,0xA3},Pointer(helpers+0x800),
                new byte[]{0xB8},Pointer(module+0x30),new byte[]{0xC6,0,1,0xC2,4,0}));
            uint counter=unchecked((uint)GetProcAddress(GetModuleHandle("kernel32.dll"),"QueryPerformanceCounter").ToInt64());
            var sites=new AutoRepair.Sites {Game=globals,Network=globals+4,Players=globals+8,Queue=globals+12,
                CreateMessage=create,AddObjectId=append,IsRepairing=repairing};
            Bytes(code,AutoRepair.MakeStub(code,code+0x2000,data,sites,counter,false));
            Bytes(code+0x2000,new byte[]{0xC3}); W(data,1);
            var scan=(Entry)Marshal.GetDelegateForFunctionPointer((IntPtr)code,typeof(Entry));
            scan(); Require(R(data+16)==1 && R(data+20)==2000 && R(data+24)==0,"Healthy native scan failed");
            long hz; QueryPerformanceFrequency(out hz);
            long before=Marshal.ReadInt64((IntPtr)(data+48));
            for(uint i=0;i<200;i++) { W(world+0x50,24+i*8); scan(); }
            long elapsed=Marshal.ReadInt64((IntPtr)(data+48))-before;
            Console.WriteLine("Native synthetic scan: 2000 structures, mean {0:F3} ms per pass (200 passes); not an in-game FPS benchmark",
                elapsed*1000.0/hz/200);
            // Only one damaged building, to verify exact native message arguments.
            for(uint i=1;i<2000;i++) W(objects+i*0x800+0x80,1);
            W(body+4,0x3F000000); W(world+0x50,2000); scan();
            Require(R(data+24)==1 && R(helpers+0x800)==1,"Native command ID/argument failed");
            W(world+0x50,2008); scan(); Require(R(data+24)==1,"Native self-repair query did not deduplicate");
            W(module+0x30,0); W(world+0x50,2016); scan(); Require(R(data+24)==2,"Subsequent native injury failed");
            W(globals+4,0xDEADBEEF); W(globals,0); scan();
            Require(R(data+4)==3 && R(data+24)==2,"Network guard touched an invalid world or issued a command");
            W(data,0); scan(); Require(R(data+4)==3,"Network mode must take priority over the local switch");
            W(globals+4,0); W(globals,world); scan(); Require(R(data+4)==2,"Native switch did not disable commands");
            Console.WriteLine("PASS: real x86 execution, native call ABI, scan, repair command, deduplication, repeated injury and network/off guards");
            return 0;
        } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { if(memory!=0) VirtualFree((IntPtr)memory,UIntPtr.Zero,0x8000); }
    }

    [DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr address,UIntPtr size,uint kind,uint protection);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr address,UIntPtr size,uint kind);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long value);
}
