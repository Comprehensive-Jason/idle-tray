using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// Pauses and trims Google Drive's WebView2 window while nothing of Drive is showing. The sync engine (GoogleDriveFS.exe) is never touched.
internal sealed class DriveModule : Module {
    delegate bool Visit(IntPtr w,IntPtr data);
    delegate void Notify(IntPtr hook,uint ev,IntPtr w,int obj,int child,uint tid,uint time);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit cb,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder s,int size);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint lo,uint hi,IntPtr mod,Notify cb,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("ntdll.dll")] static extern int NtCreateProcessStateChange(out SafeFileHandle s,uint access,IntPtr attr,IntPtr p,ulong reserved);
    [DllImport("ntdll.dll")] static extern int NtChangeProcessState(SafeFileHandle s,IntPtr p,int type,IntPtr data,UIntPtr size,ulong reserved);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr p);

    const int HiddenSeconds=30;
    readonly Notify callback;
    readonly List<SafeFileHandle> leases=new List<SafeFileHandle>();
    readonly List<Process> views=new List<Process>();
    readonly Stopwatch idle=Stopwatch.StartNew();
    readonly Baseline baseline=new Baseline();
    readonly Claim claim=new Claim(@"Local\DriveIdle-Jason");
    IntPtr shown, focused;
    Process host;
    string lastSkip;
    volatile bool stopping;
    public DriveModule():base("Drive","Google Drive","GoogleDriveFS.exe"){callback=Shown;}

    void Wake(string why){
        idle.Restart();
        if(leases.Count==0)return;
        // Closing the state objects wakes the processes. Windows also closes them if this program dies.
        foreach(var lease in leases)lease.Dispose();
        leases.Clear();
        baseline.End(); Saved=0;
        Log.Write(Name,"awake "+why);
    }
    void Reset(string why){Wake(why); Forget();}
    void Forget(){
        foreach(var p in views)p.Dispose();
        views.Clear();
        if(host!=null)host.Dispose();
        host=null;
    }
    static readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Google","Drive File Stream")+"\\";
    // For its icon, which shouldn't have to wait for the first pause.
    void FindPath(){
        foreach(int id in Processes.Named("GoogleDriveFS.exe"))try {
            using(var app=Process.GetProcessById(id)){
                string path=app.MainModule.FileName;
                if(path.StartsWith(folder,StringComparison.OrdinalIgnoreCase)){AppPath=path; return;}
            }
        } catch(ArgumentException){} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){} // It is exiting.
    }
    // Runs before every pause, because Drive starts and stops WebView2 children while it is awake.
    void Discover(){
        Forget();
        foreach(int id in Processes.Named("GoogleDriveFS.exe")){
            Process app;
            try {app=Process.GetProcessById(id);} catch(ArgumentException){continue;} // It exited meanwhile.
            try {
                string path=app.MainModule.FileName;
                if(!path.StartsWith(folder,StringComparison.OrdinalIgnoreCase))continue;
                AppPath=path;
                using(var query=new ManagementObjectSearcher("SELECT ProcessId,ParentProcessId,CommandLine FROM Win32_Process WHERE Name='msedgewebview2.exe'"))
                using(var rows=query.Get()){
                    int root=0;
                    foreach(ManagementObject r in rows){
                        if(Convert.ToInt32(r["ParentProcessId"])!=app.Id)continue;
                        string cmd=((string)r["CommandLine"]??"").Replace("\"","")+" ";
                        if(!cmd.Contains("--webview-exe-name=GoogleDriveFS.exe ") || cmd.Contains("--type="))continue;
                        if(root!=0)throw new InvalidOperationException("Multiple roots");
                        root=Convert.ToInt32(r["ProcessId"]);
                    }
                    if(root==0)continue;
                    host=app;
                    AddView(root,app);
                    foreach(ManagementObject r in rows)
                        if(Convert.ToInt32(r["ParentProcessId"])==root)AddView(Convert.ToInt32(r["ProcessId"]),views[0]);
                    if(views.Count<2)throw new InvalidOperationException("Incomplete tree");
                    return;
                }
            } finally {if(app!=host)app.Dispose();}
        }
    }
    void AddView(int id,Process parent){
        var p=Process.GetProcessById(id);
        views.Add(p);
        // Pin the process identity before checking it, and keep that same handle.
        var handle=p.Handle;
        if(p.ProcessName!="msedgewebview2" || p.SessionId!=host.SessionId || p.StartTime<parent.StartTime || parent.HasExited)
            throw new InvalidOperationException("Target changed");
    }
    static string ClassOf(IntPtr w){
        var name=new StringBuilder(128);
        GetClassName(w,name,name.Capacity);
        return name.ToString();
    }
    bool IsHost(IntPtr w){
        int pid;
        GetWindowThreadProcessId(w,out pid);
        return host!=null && host.Id==pid;
    }
    // Opening the hidden-icons flyout also counts, so Drive is awake before its icon can be clicked.
    bool Relevant(IntPtr w){
        if(IsHost(w))return true;
        var name=ClassOf(w);
        return name=="TopLevelWindowForOverflowXamlIsland" || name=="NotifyIconOverflowWindow";
    }
    void Shown(IntPtr hook,uint ev,IntPtr w,int obj,int child,uint tid,uint time){
        if(obj==0 && child==0 && w!=IntPtr.Zero && Relevant(w))Wake("window "+ClassOf(w));
    }
    static bool AnyWindow(Predicate<IntPtr> match){
        bool found=false;
        EnumWindows((w,data)=>!(found=match(w)),IntPtr.Zero);
        return found;
    }
    void Measure(out long inRam,out long commit){
        inRam=commit=0;
        foreach(var p in views)Memory.Add(p.Handle,ref inRam,ref commit);
    }
    void Pause(){
        long inRam,commit;
        Measure(out inRam,out commit);
        foreach(var p in views){
            SafeFileHandle s;
            if(NtCreateProcessStateChange(out s,1,IntPtr.Zero,p.Handle,0)!=0)throw new InvalidOperationException("State unavailable");
            leases.Add(s);
            if(NtChangeProcessState(s,p.Handle,0,IntPtr.Zero,UIntPtr.Zero,0)!=0)throw new InvalidOperationException("Pause failed");
        }
        foreach(var p in views)if(!EmptyWorkingSet(p.Handle))throw new InvalidOperationException("Trim failed");
        baseline.Begin(inRam,commit);
        Log.Write(Name,"paused "+views.Count+" Drive WebViews, host "+host.Id);
        lastSkip=null;
    }
    bool Watch(){
        if(shown!=IntPtr.Zero && focused!=IntPtr.Zero)return true;
        if(shown==IntPtr.Zero)shown=SetWinEventHook(0x8002,0x8002,IntPtr.Zero,callback,0,0,2);
        if(focused==IntPtr.Zero)focused=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,2);
        return shown!=IntPtr.Zero && focused!=IntPtr.Zero;
    }
    void Unwatch(){
        if(shown!=IntPtr.Zero)UnhookWinEvent(shown);
        if(focused!=IntPtr.Zero)UnhookWinEvent(focused);
        shown=focused=IntPtr.Zero;
    }
    void Step(){
        if(AppPath==null)FindPath();
        if(!Enabled){
            Reset("turned off"); Unwatch(); claim.Release();
            Status=new Status(Light.Off,"Off");
            return;
        }
        if(!claim.Take()){Status=new Status(Light.Problem,"The old DriveIdle is still running"); return;}
        if(!Watch()){Status=new Status(Light.Problem,"No window events, leaving Drive awake"); return;}
        if(leases.Count>0){
            if(host.HasExited || views.Exists(p=>p.HasExited))Reset("target changed");
            // Opening a window can freeze Drive on its paused WebView before Windows reports any
            // window event. Windows marks it as not responding after 5 seconds. (It still answers sent
            // messages then, so a ping with SendMessageTimeout can't tell.)
            else if(AnyWindow(w=>IsHost(w) && IsHungAppWindow(w)))Wake("stuck");
            else if(AnyWindow(w=>IsWindowVisible(w) && Relevant(w)))Wake("visible");
            else {
                long inRam,commit;
                Measure(out inRam,out commit);
                Saved=baseline.Saved(inRam,commit);
            }
        } else if(idle.Elapsed.TotalSeconds>=HiddenSeconds){
            Discover();
            if(host==null)idle.Restart();
            else if(idle.Elapsed.TotalSeconds>=HiddenSeconds){ // Otherwise a window appeared during the scan.
                // Keep the UI awake while visible, even if the user is only reading it.
                if(AnyWindow(w=>IsWindowVisible(w) && Relevant(w)))Wake("visible");
                else Pause();
            }
        }
        Status=leases.Count>0?new Status(Light.Saving,"Paused, still syncing"):
            Processes.Named("GoogleDriveFS.exe").Count==0?new Status(Light.Absent,"Not running"):
            new Status(Light.Awake,"Awake, pauses after "+HiddenSeconds+" s hidden");
    }
    protected override void Run(){
        using(var timer=new Timer{Interval=1}){ // The first look is right away.
            timer.Tick+=delegate {
                timer.Stop(); timer.Interval=2000; // Process queries can pump messages, so keep ticks from nesting.
                try {if(!stopping)Step();}
                catch(Exception e){
                    Reset("after a problem");
                    if(e.Message!=lastSkip)Log.Write(Name,"skipped: "+e.Message);
                    lastSkip=e.Message;
                    Status=new Status(Light.Awake,"Awake, retrying");
                }
                if(stopping)Application.ExitThread(); else timer.Start();
            };
            timer.Start();
            try {if(!stopping)Application.Run();} finally {Reset("closing"); Unwatch(); claim.Release();}
        }
    }
    protected override void Poke(){}
    public override void RequestStop(){stopping=true;}
}
