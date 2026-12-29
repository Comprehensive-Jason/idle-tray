using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

internal sealed class Renderer : IDisposable {
    [DllImport("ntdll.dll")] static extern int NtCreateProcessStateChange(out IntPtr s,uint access,IntPtr attributes,IntPtr process,ulong reserved);
    [DllImport("ntdll.dll")] static extern int NtChangeProcessState(IntPtr s,IntPtr process,int change,IntPtr extra,UIntPtr size,ulong reserved);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool K32EmptyWorkingSet(IntPtr h);
    readonly Process process;
    readonly IntPtr handle;
    IntPtr state;
    public bool Paused {get {return state!=IntPtr.Zero;}}
    public bool Exited {get {return process.HasExited;}}
    public int Id {get {return process.Id;}}
    public Renderer(Process p) {process=p; handle=p.Handle;}
    public void Pause() {
        if(Paused || Exited) return;
        IntPtr s;
        int rc=NtCreateProcessStateChange(out s,1,IntPtr.Zero,handle,0);
        if(rc!=0) throw new InvalidOperationException("State handle failed "+rc);
        state=s;
        rc=NtChangeProcessState(s,handle,0,IntPtr.Zero,UIntPtr.Zero,0);
        if(rc!=0){CloseHandle(s); state=IntPtr.Zero; throw new InvalidOperationException("Pause failed "+rc);}
    }
    public void Measure(out long inRam,out long commit){inRam=commit=0; Memory.Add(handle,ref inRam,ref commit);}
    public bool Trim() {
        if(Exited) return false;
        return K32EmptyWorkingSet(handle);
    }
    public bool Wake() {
        if(!Paused) return true;
        IntPtr s=state;
        try {return NtChangeProcessState(s,handle,1,IntPtr.Zero,UIntPtr.Zero,0)==0;}
        finally {CloseHandle(s); state=IntPtr.Zero;}
    }
    public void Dispose(){Wake();process.Dispose();}
}

internal sealed class Target : IDisposable {
    public readonly Process App, Browser;
    public readonly Renderer View;
    public readonly string InstallDir;
    public readonly string AppDataRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"com.superwhisper.app");
    public readonly string Root;
    public readonly string PreferencesPath;
    HashSet<int> strangers=new HashSet<int>();
    static Process Child(Process parent,bool renderer) {
        Process found=null;
        using(var search=new ManagementObjectSearcher("SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='msedgewebview2.exe' AND ParentProcessId="+parent.Id))
        using(var rows=search.Get()) foreach(ManagementObject row in rows) {
            string cmd=(string)row["CommandLine"] ?? "";
            // Dictation runs on the main page. The settings and setup windows have a WebView of their own.
            if(cmd.IndexOf(@"\com.superwhisper.app\EBWebView_Main\",StringComparison.OrdinalIgnoreCase)<0)continue;
            if(renderer ? !cmd.Contains("--type=renderer") : cmd.Contains("--type="))continue;
            if(found!=null)throw new Exception("Multiple WebView targets. Leave awake.");
            found=Process.GetProcessById(Convert.ToInt32(row["ProcessId"]));
            if(found.ProcessName!="msedgewebview2" || found.StartTime<parent.StartTime || parent.HasExited)
                throw new Exception("WebView changed during discovery.");
        }
        if(found==null)throw new Exception("No matching WebView. Start Superwhisper first.");
        return found;
    }
    // Superwhisper can run a second copy of itself as its crash reporter. The app is the one that isn't.
    static Process FindApp() {
        Process found=null;
        using(var search=new ManagementObjectSearcher("SELECT ProcessId,CommandLine FROM Win32_Process WHERE Name='Superwhisper.exe'"))
        using(var rows=search.Get()) foreach(ManagementObject row in rows) {
            if(((string)row["CommandLine"] ?? "").Contains("--crash-reporter-server="))continue;
            if(found!=null)throw new Exception("Start one copy of Superwhisper first.");
            found=Process.GetProcessById(Convert.ToInt32(row["ProcessId"]));
        }
        if(found==null || found.ProcessName!="Superwhisper")throw new Exception("Start one copy of Superwhisper first.");
        return found;
    }
    public Target() {
        Root=Path.Combine(AppDataRoot,"recordings");
        PreferencesPath=Path.Combine(AppDataRoot,"preferences.json");
        App=FindApp();
        string path=App.MainModule.FileName;
        if(!String.Equals(path,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"superwhisper","Superwhisper.exe"),StringComparison.OrdinalIgnoreCase))
            throw new Exception("Unexpected Superwhisper installation.");
        InstallDir=Path.GetDirectoryName(path);
        Browser=Child(App,false);
        View=new Renderer(Child(Browser,true));
        if(!Directory.Exists(Root))throw new Exception("No recording history directory.");
    }
    public void Dispose(){View.Dispose(); Browser.Dispose(); App.Dispose();}
    public bool Gone {get{return App.HasExited || Browser.HasExited || View.Exited;}}
    public bool Owns(uint id){return id==App.Id || id==Browser.Id || id==View.Id;}
    // Whether Superwhisper is recording, or null if Windows won't say. Windows' list of when apps last used
    // the microphone doesn't follow Superwhisper, so this asks for the live recordings.
    public bool? Recording(int maxAge){
        var ids=Audio.Recording(maxAge);
        if(ids==null)return null;
        if(ids.Count==0)return false;
        if(ids.Overlaps(Processes.WithWebViews("Superwhisper.exe")))return true;
        if(ids.SetEquals(strangers))return false;
        strangers=ids;
        Processes.Renew(); // It may be a process of Superwhisper's that is newer than the list.
        return ids.Overlaps(Processes.WithWebViews("Superwhisper.exe"));
    }
    // Right after its own start, Superwhisper is still loading.
    public bool JustStarted {get{return (DateTime.Now-App.StartTime).TotalMinutes<2;}}
}
