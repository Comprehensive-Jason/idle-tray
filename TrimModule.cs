using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Decides when to trim. No Windows calls, so Checks.cs can run it on a made-up clock.
internal sealed class Rule {
    // The short wait keeps a quick Alt+Tab away and back from costing a trim.
    public static readonly TimeSpan OffFor=TimeSpan.FromSeconds(10), Between=TimeSpan.FromMinutes(2);
    public const long TrimAbove=150L<<20;
    public const double BusyCores=0.10; // Above this share of one CPU core, the app is doing real work (a call, a clip, a sync).
    TimeSpan? offSince, lastTrim, lastTick;
    public bool ShouldTrim(TimeSpan now,bool onScreen,long bytes,bool busy) {
        // Ticks stop during sleep, so a long gap says nothing about how long the app was out of sight.
        if(lastTick.HasValue && now-lastTick.Value>TimeSpan.FromMinutes(1))offSince=null;
        lastTick=now;
        if(onScreen){offSince=null; return false;}
        if(!offSince.HasValue)offSince=now;
        if(now-offSince.Value<OffFor || bytes<=TrimAbove || busy)return false;
        if(lastTrim.HasValue && now-lastTrim.Value<Between)return false;
        lastTrim=now;
        return true;
    }
    public void Forget(){offSince=null; lastTrim=null;}
}

internal struct Reading {
    public int Processes;
    public bool OnScreen;
    public long Bytes;      // Private memory in RAM, the figure Task Manager shows.
    public TimeSpan Cpu;
}

// Looks at one desktop app from outside. It never pauses, injects into, or changes the app.
internal sealed class App {
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool K32EmptyWorkingSet(IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool K32GetProcessMemoryInfo(IntPtr process,ref Counters counters,int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder path,ref int size);
    [StructLayout(LayoutKind.Sequential)] struct Counters { // PROCESS_MEMORY_COUNTERS_EX2
        public int Size; public uint Faults;
        public UIntPtr PeakWorkingSet,WorkingSet,PeakPaged,Paged,PeakNonPaged,NonPaged,Pagefile,PeakPagefile,Private,PrivateWorkingSet;
        public ulong SharedCommit;
    }
    const uint QueryLimited=0x1000, SetQuota=0x0100;
    readonly string exe;
    public string Path;
    public App(string exe){this.exe=exe;}

    // These processes come and go, and one that is shutting down refuses access, so skip those.
    // If none can be opened, something else is wrong (such as the app running as administrator).
    int Each(List<int> ids,uint access,Action<IntPtr> act) {
        int done=0;
        Win32Exception problem=null;
        foreach(int id in ids) {
            IntPtr h=OpenProcess(access,false,id);
            if(h==IntPtr.Zero){problem=new Win32Exception(Marshal.GetLastWin32Error()); continue;}
            try {if(IsApp(h)){act(h); done++;}} catch(Win32Exception e) {problem=e;} finally {CloseHandle(h);}
        }
        const int gone=87;
        if(done==0 && problem!=null && problem.NativeErrorCode!=gone)throw problem;
        return done;
    }
    // The list of ids may be a few seconds old, and Windows reuses ids.
    bool IsApp(IntPtr h) {
        var path=new StringBuilder(1024); int size=path.Capacity;
        if(!QueryFullProcessImageNameW(h,0,path,ref size))return false; // It is shutting down.
        if(!String.Equals(System.IO.Path.GetFileName(path.ToString()),exe,StringComparison.OrdinalIgnoreCase))return false;
        Path=path.ToString();
        return true;
    }
    static void Need(bool ok){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
    public Reading Read() {
        var ids=Processes.Named(exe);
        var r=new Reading();
        if(ids.Count==0)return r;
        r.OnScreen=ScreenView.Shows(ids);
        r.Processes=Each(ids,QueryLimited,h=>{
            var c=new Counters(); c.Size=Marshal.SizeOf(typeof(Counters));
            Need(K32GetProcessMemoryInfo(h,ref c,c.Size));
            r.Bytes+=(long)c.PrivateWorkingSet;
            long created,exited,kernel,user;
            Need(GetProcessTimes(h,out created,out exited,out kernel,out user));
            r.Cpu+=TimeSpan.FromTicks(kernel+user);
        });
        if(r.Processes==0)Processes.Renew(); // It closed since the list was made.
        return r;
    }
    public bool Listening(){return Path!=null && Microphone.Busy(Microphone.KeyFor(Path));}
    public void Trim(){Each(Processes.Named(exe),QueryLimited|SetQuota,h=>Need(K32EmptyWorkingSet(h)));}
}

// Moves an app's idle memory out of RAM while none of its windows can be seen.
internal sealed class TrimModule : Module {
    const int TickSeconds=5;
    readonly string appName;
    readonly App app;
    readonly Claim claim;
    readonly AutoResetEvent poke=new AutoResetEvent(false);
    volatile bool stopping;
    public TrimModule(string id,string name,string appName,string exe,string oldMutex):base(id,name) {
        this.appName=appName; app=new App(exe); claim=new Claim(oldMutex);
    }
    static string Mb(long bytes){return (bytes>>20)+" MB";}
    protected override void Run() {
        var rule=new Rule();
        var clock=Stopwatch.StartNew();
        TimeSpan lastCpu=TimeSpan.Zero, lastTime=TimeSpan.Zero;
        int lastCount=0;
        long before=0;      // Set for the one tick after a trim, to record what stayed out of RAM.
        long saved=0;       // Size before the latest trim, kept until the app is on screen again.
        string lastError=null;
        while(!stopping) {
            if(!Enabled) {
                claim.Release(); rule.Forget(); before=saved=lastCount=0;
                Status=new Status(Light.Off,"Off");
                poke.WaitOne();
                continue;
            }
            if(!claim.Take())Status=new Status(Light.Problem,"The old "+Name.Replace(" ","")+" is still running");
            else try {
                var r=app.Read();
                if(app.Path!=null)AppPath=app.Path;
                var now=clock.Elapsed;
                // CPU can only be compared between two readings of the same set of processes.
                bool comparable=r.Processes>0 && r.Processes==lastCount && r.Cpu>=lastCpu && now>lastTime;
                bool busy=!comparable || (r.Cpu-lastCpu).TotalSeconds/(now-lastTime).TotalSeconds>Rule.BusyCores || app.Listening();
                lastCpu=r.Cpu; lastTime=now; lastCount=r.Processes;
                if(before>0 && r.Processes>0)Log.Write(Name,"trimmed "+Mb(before)+" to "+Mb(r.Bytes)+" after "+TickSeconds+" s");
                before=0;
                if(r.Processes==0) {
                    rule.Forget(); saved=0;
                    Status=new Status(Light.Absent,appName+" isn't running");
                } else {
                    if(r.OnScreen)saved=0;
                    if(rule.ShouldTrim(now,r.OnScreen,r.Bytes,busy)) {
                        before=saved=r.Bytes;
                        app.Trim();
                        Status=new Status(Light.Saving,"Trimming "+Mb(before));
                        poke.WaitOne(TickSeconds*1000);
                        continue;
                    }
                    Status=r.OnScreen ? new Status(Light.Awake,"On screen, "+Mb(r.Bytes)) :
                        saved>r.Bytes ? new Status(Light.Saving,"Off screen, "+Mb(r.Bytes)+" (was "+Mb(saved)+")") :
                        r.Bytes<=Rule.TrimAbove ? new Status(Light.Saving,"Off screen, "+Mb(r.Bytes)) :
                        new Status(Light.Waiting,(busy?"Busy off screen, ":"Off screen, trimming soon, ")+Mb(r.Bytes));
                }
                lastError=null;
            } catch(Exception e) {
                before=0;
                if(e.Message!=lastError)Log.Write(Name,"skipped: "+e.Message); // Once per problem, not every tick.
                lastError=e.Message;
                Status=new Status(Light.Problem,"Can't read "+appName+": "+e.Message);
            }
            poke.WaitOne(TickSeconds*1000);
        }
        claim.Release();
    }
    protected override void Poke(){poke.Set();}
    public override void RequestStop(){stopping=true; poke.Set();}
}
