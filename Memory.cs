using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Memory {
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool K32GetProcessMemoryInfo(IntPtr process,ref Counters counters,int size);
    [StructLayout(LayoutKind.Sequential)] struct Counters { // PROCESS_MEMORY_COUNTERS_EX2
        public int Size; public uint Faults;
        public UIntPtr PeakWorkingSet,WorkingSet,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile,Private,PrivateWorkingSet;
        public ulong SharedCommit;
    }
    // Adds one process: private memory in RAM (what Task Manager shows), and everything private it has asked for.
    public static void Add(IntPtr process,ref long inRam,ref long commit){
        var c=new Counters(); c.Size=Marshal.SizeOf(typeof(Counters));
        if(!K32GetProcessMemoryInfo(process,ref c,c.Size))throw new Win32Exception(Marshal.GetLastWin32Error());
        inRam+=(long)c.PrivateWorkingSet;
        commit+=(long)c.Private;
    }
}

// How much RAM an app would hold if it had been left alone, against what it holds now.
// The estimate shrinks with the memory the app has asked for, so an app that frees memory by itself isn't counted as a saving.
// This and Compressed are adapted from RamPilot (MIT), see THIRD-PARTY-NOTICES.md.
internal sealed class Baseline {
    long inRam, commit;
    public bool Active {get{return commit>0;}}
    public long Expected(long commitNow){return !Active ? 0 : commitNow>=commit ? inRam : (long)((double)inRam*commitNow/commit);}
    public long Saved(long inRamNow,long commitNow){return Math.Max(0,Expected(commitNow)-inRamNow);}
    // Before every trim. Later trims keep the first size, because without them the app would still be that big.
    public void Begin(long inRamNow,long commitNow){inRam=Math.Max(Expected(commitNow),inRamNow); commit=commitNow;}
    public void End(){inRam=commit=0;}
}

// Windows keeps part of what is trimmed in RAM, compressed. This learns how large that part is by watching
// the compressed memory grow after a trim. Other programs feed it too, so the figure errs toward a smaller saving.
internal sealed class Compressed {
    public static readonly Compressed Shared=new Compressed();
    const double Guess=0.35, GuessWeight=32<<20, Least=0.25, Decay=0.9;
    readonly object gate=new object();
    double trimmed, stored;
    public double Share {get{lock(gate)return Math.Min(1,Math.Max(Least,(Guess*GuessWeight+stored)/(GuessWeight+trimmed)));}}
    public void Observe(long trimmedBytes,long grownBytes){
        if(trimmedBytes<4<<20)return;
        lock(gate){
            trimmed=trimmed*Decay+trimmedBytes;
            stored=stored*Decay+Math.Min(1.5*trimmedBytes,Math.Max(0,grownBytes));
        }
    }
    public long Net(long saved){return (long)(saved*(1-Share));}
    // Size of Windows' compressed memory, or 0 when compression is off.
    public static long Size(){
        long size=0;
        foreach(var p in Process.GetProcessesByName("Memory Compression"))using(p)size+=p.WorkingSet64;
        return size;
    }
}
