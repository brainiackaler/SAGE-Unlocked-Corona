using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

// One sequential pass for the bridge. Cache offsets only for its private,
// immutable image. Ad-hoc or modified test images still use a fresh search.
public sealed class SignatureIndex
{
    static readonly ConditionalWeakTable<byte[], SignatureIndex> snapshots =
        new ConditionalWeakTable<byte[], SignatureIndex>();

    sealed class Signature
    {
        internal int[] Bytes;
        internal int Anchor;
        internal int Result = -1;
        internal Signature Next;
    }

    readonly Dictionary<string, Signature> signatures = new Dictionary<string, Signature>();

    internal static int[] Parse(string pattern)
    {
        string[] parts = pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        int[] bytes = new int[parts.Length];
        for (int i = 0; i < parts.Length; ++i)
            bytes[i] = parts[i] == "??" ? -1 : byte.Parse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return bytes;
    }

    public SignatureIndex(byte[] image, params string[] patterns)
    {
        var pairs = new Signature[65536];
        foreach (string pattern in patterns)
        {
            if (signatures.ContainsKey(pattern)) continue;
            int[] bytes = Parse(pattern);
            int anchor = 0;
            while (anchor + 1 < bytes.Length && (bytes[anchor] < 0 || bytes[anchor + 1] < 0)) ++anchor;
            if (anchor + 1 >= bytes.Length) throw new InvalidDataException("Need two consecutive literal bytes");
            int key = (bytes[anchor] << 8) | bytes[anchor + 1];
            var sig = new Signature { Anchor = anchor, Bytes = bytes, Next = pairs[key] };
            signatures.Add(pattern, sig);
            pairs[key] = sig;
        }
        for (int i = 0; i < image.Length - 1; ++i)
        {
            int key = (image[i] << 8) | image[i + 1];
            for (Signature s = pairs[key]; s != null; s = s.Next)
            {
                int start = i - s.Anchor;
                if (s.Result == -2 || start < 0 || start > image.Length - s.Bytes.Length) continue;
                int n = 0;
                while (n < s.Bytes.Length && (s.Bytes[n] < 0 || s.Bytes[n] == image[start + n])) ++n;
                if (n == s.Bytes.Length) s.Result = s.Result < 0 ? start : -2;
            }
        }
    }

    public int FindUnique(string pattern)
    {
        int result = signatures[pattern].Result;
        if (result == -2) throw new InvalidDataException("Game signature was ambiguous");
        if (result < 0) throw new InvalidDataException("Game signature was not found");
        return result;
    }

    internal static void Prepare(byte[] image)
    {
        snapshots.Add(image, new SignatureIndex(image,
            AutoZoom.ResetPattern, AutoZoom.NetworkPattern, TraceHooks.FramePattern,
            TraceHooks.SetterPattern, StartupZoom.ClockPattern, AutoRepair.ContextPattern,
            AutoRepair.QueuePattern, AutoRepair.ArgumentPattern, AutoRepair.RepairingPattern,
            AutoRepair.RepairModulePattern, AutoRepair.ReplayPattern, ParticleBuffers.Init,
            ParticleBuffers.Expand, ParticleBuffers.Allocate, ParticleBuffers.Load, FrameWait.Loop));
    }

    internal static bool TryFind(byte[] image, string pattern, out int value)
    {
        SignatureIndex index;
        value = -1;
        if (!snapshots.TryGetValue(image, out index) || !index.signatures.ContainsKey(pattern)) return false;
        value = index.FindUnique(pattern);
        return true;
    }
}
