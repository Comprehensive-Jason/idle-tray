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
    public static readonly TimeSpan OffFor=TimeSpan.FromSeconds(10), Between=TimeSpan.FromMinutes(2), Longest=TimeSpan.FromMinutes(16);
    public const long TrimAbove=150L<<20;
    public const double BusyCores=0.10; // Above this share of one CPU core, the app is doing real work (a call, a clip, a sync).
    public const double Worthwhile=1/3.0; // An app that keeps less than this out of RAM, on average, reads it straight back. Trim it less often.
    TimeSpan? offSince, lastTrim, lastTick;
    TimeSpan wait=Between;
    double shares; int readings;
    // How much of the app is out of RAM, from 0 to 1. Called on every tick after a trim.
    public void Observe(double share){shares+=share; readings++;}
    public bool ShouldTrim(TimeSpan now,bool onScreen,long bytes,bool busy) {
        // Ticks stop during sleep, so a long gap says nothing about how long the app was out of sight.
        if(lastTick.HasValue && now-lastTick.Value>TimeSpan.FromMinutes(1))offSince=null;
        lastTick=now;
        if(onScreen){offSince=null; wait=Between; shares=readings=0; return false;}
        if(!offSince.HasValue)offSince=now;
        if(now-offSince.Value<OffFor || bytes<=TrimAbove || busy)return false;
        if(lastTrim.HasValue && now-lastTrim.Value<wait)return false;
        if(readings>0)wait=shares/readings>=Worthwhile ? Between : wait+wait<Longest ? wait+wait : Longest;
        shares=readings=0;
        lastTrim=now;
        return true;
    }
    public void Forget(){offSince=null; lastTrim=null; wait=Between; shares=readings=0;}
}

internal struct Reading {
    public int Processes;
    public bool OnScreen;
    public long Bytes;      // Private memory in RAM, the figure Task Manager shows.
    public long Commit;     // All private memory it has asked for, in RAM or not.
    public long Kept;       // The part of Bytes the app insists on keeping in RAM.
    public bool Locked {get{return Memory.Locked(Bytes,Kept);}}
    public List<int> Ids;
    public TimeSpan Cpu;
}

// Looks at one desktop app from outside. It never pauses, injects into, or changes the app.
internal sealed class App {
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool K32EmptyWorkingSet(IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder path,ref int size);
    const uint QueryLimited=0x1000, SetQuota=0x0100;
    readonly string exe;
    public string Path;
    public App(string exe){this.exe=exe;}

    // These processes come and go, and one that is shutting down refuses access, so skip those.
    // If none can be opened, something else is wrong (such as the app running as administrator).
    int Each(List<int> ids,uint access,Action<IntPtr> act) {
        int done=0;
        bool mine=false; // The app's own processes come first; WebView2 ones count only once one of those has passed.
        Win32Exception problem=null;
        foreach(int id in ids) {
            IntPtr h=OpenProcess(access,false,id);
            if(h==IntPtr.Zero){problem=new Win32Exception(Marshal.GetLastWin32Error()); continue;}
            try {if(IsApp(h,ref mine)){act(h); done++;}} catch(Win32Exception e) {problem=e;} finally {CloseHandle(h);}
        }
        const int gone=87;
        if(done==0 && problem!=null && problem.NativeErrorCode!=gone)throw problem;
        return done;
    }
    // The list of ids may be a few seconds old, and Windows reuses ids.
    bool IsApp(IntPtr h,ref bool mine) {
        var path=new StringBuilder(1024); int size=path.Capacity;
        if(!QueryFullProcessImageNameW(h,0,path,ref size))return false; // It is shutting down.
        string file=System.IO.Path.GetFileName(path.ToString());
        if(String.Equals(file,Processes.WebView,StringComparison.OrdinalIgnoreCase))return mine;
        if(!String.Equals(file,exe,StringComparison.OrdinalIgnoreCase) || NeverTouch.Path(path.ToString()))return false;
        Path=path.ToString();
        return mine=true;
    }
    static void Need(bool ok){if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
    public Reading Read() {
        var ids=Processes.WithWebViews(exe);
        var r=new Reading{Ids=ids};
        if(ids.Count==0)return r;
        r.OnScreen=ScreenView.Shows(ids);
        r.Processes=Each(ids,QueryLimited,h=>{
            Memory.Add(h,ref r.Bytes,ref r.Commit,ref r.Kept);
            long created,exited,kernel,user;
            Need(GetProcessTimes(h,out created,out exited,out kernel,out user));
            r.Cpu+=TimeSpan.FromTicks(kernel+user);
        });
        if(r.Processes==0)Processes.Renew(); // It closed since the list was made.
        return r;
    }
    public bool Listening(){return Path!=null && Microphone.Busy(Microphone.KeyFor(Path));}
    public void Trim(){Each(Processes.WithWebViews(exe),QueryLimited|SetQuota,h=>Need(K32EmptyWorkingSet(h)));}
    // For choosing apps: its memory, or an exception if Windows wouldn't let it be trimmed.
    public void Size(out long bytes,out long commit,out long kept){
        long b=0, c=0, k=0;
        Each(Processes.WithWebViews(exe),QueryLimited|SetQuota,h=>Memory.Add(h,ref b,ref c,ref k));
        bytes=b; commit=c; kept=k;
    }
}

// Moves an app's idle memory out of RAM while none of its windows can be seen.
internal abstract class TrimModule : Module {
    const int TickSeconds=5, SettleSeconds=30; // Windows needs about that long to compress what was trimmed.
    readonly App app;
    readonly Claim claim;
    readonly AutoResetEvent poke=new AutoResetEvent(false);
    volatile bool stopping;
    protected TrimModule(string id,string name,string exe,string mutex):base(id,name,exe) {
        app=new App(exe); claim=new Claim(mutex);
    }
    static string Mb(long bytes){return (bytes>>20)+" MB";}
    protected override void Run() {
        var rule=new Rule();
        var clock=Stopwatch.StartNew();
        TimeSpan lastCpu=TimeSpan.Zero, lastTime=TimeSpan.Zero;
        int lastCount=0;
        long lastSize=0;
        long before=0;      // Set for the one tick after a trim, to record what stayed out of RAM.
        var baseline=new Baseline();    // From the first trim until the app is on screen again.
        TimeSpan trimmedAt=TimeSpan.Zero;
        long compressed=-1; // Windows' compressed memory just before the latest trim, or -1 once compared.
        string lastError=null;
        bool wasLocked=false;
        while(!stopping) {
            if(!Enabled) {
                claim.Release(); rule.Forget(); before=lastCount=0; compressed=-1; baseline.End(); Saved=0;
                Status=new Status(Light.Off,"Off");
                poke.WaitOne();
                continue;
            }
            if(!claim.Take())Status=new Status(Light.Problem,"An older helper for it is still running");
            else try {
                var r=app.Read();
                if(app.Path!=null)AppPath=app.Path;
                var now=clock.Elapsed;
                // CPU can only be compared between two readings of the same set of processes.
                bool comparable=r.Processes>0 && r.Processes==lastCount && r.Cpu>=lastCpu && now>lastTime;
                bool busy=!comparable || (r.Cpu-lastCpu).TotalSeconds/(now-lastTime).TotalSeconds>Rule.BusyCores || app.Listening();
                bool sound=!busy && !r.OnScreen && r.Bytes>Rule.TrimAbove && Audio.Playing(r.Ids);
                lastCpu=r.Cpu; lastTime=now; lastCount=r.Processes;
                if(before>0 && r.Processes>0)Log.Write(Name,"trimmed "+Mb(before)+" to "+Mb(r.Bytes)+" after "+TickSeconds+" s");
                before=0;
                if(r.Processes==0) {
                    rule.Forget(); baseline.End(); compressed=-1; Saved=0;
                    Status=new Status(Light.Absent,"Not running");
                } else {
                    if(r.OnScreen){baseline.End(); compressed=-1;}
                    if(compressed>=0 && (now-trimmedAt).TotalSeconds>=SettleSeconds) {
                        Compressed.Shared.Observe(lastSize-r.Bytes,Compressed.Size()-compressed);
                        compressed=-1;
                    }
                    if(baseline.Active)rule.Observe(baseline.Share(r.Bytes,r.Commit));
                    if(r.Locked && !wasLocked)Log.Write(Name,"keeps "+Mb(r.Kept)+" of its "+Mb(r.Bytes)+" locked in RAM, so it is not trimmed");
                    wasLocked=r.Locked;
                    if(rule.ShouldTrim(now,r.OnScreen,r.Locked ? 0 : r.Bytes-r.Kept,busy || sound)) {
                        before=lastSize=r.Bytes; trimmedAt=now; compressed=Compressed.Size();
                        app.Trim();
                        baseline.Begin(r.Bytes,r.Commit);
                        Status=new Status(Light.Saving,"Trimming "+Mb(before));
                        poke.WaitOne(TickSeconds*1000);
                        continue;
                    }
                    Saved=baseline.Saved(r.Bytes,r.Commit);
                    Status=r.OnScreen ? new Status(Light.Awake,"On screen, "+Mb(r.Bytes)) :
                        r.Locked ? new Status(Light.Awake,"Can't trim, locks its RAM, "+Mb(r.Bytes)) :
                        Saved>0 ? new Status(Light.Saving,"Off screen, "+Mb(r.Bytes)+" (was "+Mb(r.Bytes+Saved)+")") :
                        r.Bytes-r.Kept<=Rule.TrimAbove ? new Status(Light.Saving,"Off screen, "+Mb(r.Bytes)) :
                        new Status(Light.Waiting,(sound?"Playing sound off screen, ":busy?"Busy off screen, ":"Off screen, trimming soon, ")+Mb(r.Bytes));
                }
                lastError=null;
            } catch(Exception e) {
                before=0; Saved=0;
                if(e.Message!=lastError)Log.Write(Name,"skipped: "+e.Message); // Once per problem, not every tick.
                lastError=e.Message;
                Status=new Status(Light.Problem,"Can't read it: "+e.Message);
            }
            poke.WaitOne(TickSeconds*1000);
        }
        claim.Release();
    }
    protected override void Poke(){poke.Set();}
    public override void RequestStop(){stopping=true; poke.Set();}
}
