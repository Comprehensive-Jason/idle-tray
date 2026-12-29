using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal enum Light {Off, Absent, Awake, Waiting, Saving, Problem}

// What a module is doing, in a form the panel and the tray icon can show. Never changed after it is made, so any thread may read it.
internal sealed class Status {
    public readonly Light Light;
    public readonly string Text;
    public Status(Light light,string text){Light=light; Text=text;}
}

// One app being looked after. Each module works on its own thread, so a slow check of one app never delays another
// (above all the keyboard hook that wakes Superwhisper). The panel only reads Status and sets Enabled.
internal abstract class Module {
    public readonly string Id, Name, Exe;
    long saved;
    volatile bool enabled;
    volatile Status status;
    volatile string appPath;
    Thread thread;
    protected Module(string id,string name,string exe){
        Id=id; Name=name; Exe=exe;
        enabled=Settings.Read(id,true);
        status=new Status(enabled?Light.Waiting:Light.Off,enabled?"Starting":"Off");
    }
    public bool Enabled {get{return enabled;}}
    public Status Status {get{return status;} protected set{status=value;}}
    public long Saved {get{return Interlocked.Read(ref saved);} protected set{Interlocked.Exchange(ref saved,value);}} // Bytes kept out of RAM right now.
    public string AppPath {get{return appPath;} protected set{appPath=value;}} // Where the app's own icon comes from.
    public bool SetEnabled(bool on){enabled=on; bool saved=Settings.Write(Id,on); Poke(); return saved;}
    public void Start(){
        thread=new Thread(Guarded){IsBackground=true,Name=Id};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    public bool Join(int ms){return thread==null || thread.Join(ms);}
    void Guarded(){
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); // For this thread, so a bug ends up below.
        try {Run();}
        catch(Exception e){Log.Write(Name,"stopped: "+e); Saved=0; Status=new Status(Light.Problem,"Stopped: "+e.Message);}
    }
    protected abstract void Run();
    protected abstract void Poke();       // Look at Enabled again soon.
    public abstract void RequestStop();   // Undo everything and end the thread.
}

// Idle Tray itself, as a choice for the tray icon: every app together. It has no thread; Update is called on the panel's thread.
internal sealed class Overview : Module {
    readonly IList<Module> modules;
    public Overview(IList<Module> modules):base("IdleTray","Idle Tray","IdleTray.exe"){
        this.modules=modules; AppPath=Application.ExecutablePath; Update();
    }
    public void Update(){
        long saved=0;
        string problem=null;
        foreach(var m in modules){
            saved+=m.Saved;
            var status=m.Status;
            if(problem==null && status.Light==Light.Problem)problem=m.Name+": "+status.Text;
        }
        long mb=Compressed.Shared.Net(saved)>>20;
        var now=problem!=null ? new Status(Light.Problem,problem) :
            mb<10 ? new Status(Light.Awake,"Nothing to save right now") :
            new Status(Light.Saving,"Saving about "+(mb<1000 ? (mb/10*10)+" MB" : (mb/1024.0).ToString("0.0")+" GB")+" of RAM");
        if(now.Text!=Status.Text || now.Light!=Status.Light)Status=now;
    }
    protected override void Run(){} protected override void Poke(){} public override void RequestStop(){}
}

// The separate WhisperIdle, DriveIdle, and ClickUpIdle programs each hold a named mutex. Holding the same one means
// an old copy and this program never manage the same app at once, whichever starts first.
internal sealed class Claim {
    readonly string name;
    Mutex held;
    public Claim(string name){this.name=name;}
    public bool Take(){
        if(held!=null)return true;
        bool first;
        var m=new Mutex(false,name,out first);
        if(!first){m.Dispose(); return false;}
        held=m;
        return true;
    }
    public void Release(){if(held!=null)held.Dispose(); held=null;}
}

// Per-user settings, kept in the registry so rebuilding or moving the exe never loses them.
internal static class Settings {
    public static string Key=@"HKEY_CURRENT_USER\Software\IdleTray";
    public const string TrayModule="TrayModule", TrimWhenPaused="TrimWhenPaused", AddedApps="AddedApps";
    public static bool Read(string name,bool otherwise){
        try {object v=Registry.GetValue(Key,name,null); return v is int ? (int)v!=0 : otherwise;}
        catch(Exception){return otherwise;}
    }
    public static string Read(string name,string otherwise){
        try {return Registry.GetValue(Key,name,null) as string ?? otherwise;}
        catch(Exception){return otherwise;}
    }
    public static string[] ReadList(string name){
        try {return Registry.GetValue(Key,name,null) as string[] ?? new string[0];}
        catch(Exception){return new string[0];}
    }
    public static bool Write(string name,object value){
        try {
            if(value is bool)Registry.SetValue(Key,name,(bool)value?1:0,RegistryValueKind.DWord);
            else Registry.SetValue(Key,name,value);
            return true;
        } catch(Exception){return false;}
    }
}

internal static class Log {
    static readonly object gate=new object();
    public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IdleTray");
    public static readonly string File=Path.Combine(Folder,"activity.log");
    public static void Write(string who,string message){
        lock(gate)try {
            Directory.CreateDirectory(Folder);
            var file=new FileInfo(File);
            if(file.Exists && file.Length>512*1024){System.IO.File.Delete(File+".old"); System.IO.File.Move(File,File+".old");}
            System.IO.File.AppendAllText(File,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ")+who+": "+message+Environment.NewLine);
        } catch(IOException){} catch(UnauthorizedAccessException){}
    }
}

internal static class Processes {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Entry {
        public int Size; public uint Usage; public int Id; public IntPtr Heap; public uint Module; public uint Threads; public int Parent; public int Priority; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Exe;
    }
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot,ref Entry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot,ref Entry entry);
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid,out int session);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    public const string WebView="msedgewebview2.exe";
    static readonly int mySession=FindMySession();
    static int FindMySession(){using(var self=Process.GetCurrentProcess())return self.SessionId;}
    // Listing every process costs about 11 ms of CPU, so all modules share one list and renew it every 20 seconds.
    // It can be out of date: callers must cope with an id that is gone or belongs to something else by now.
    static readonly object gate=new object();
    static readonly TimeSpan keep=TimeSpan.FromSeconds(20);
    static readonly Stopwatch age=new Stopwatch();
    static Dictionary<string,List<int>> list;
    static List<KeyValuePair<int,int>> webViews; // Each WebView2 process and its parent.
    public static void Renew(){lock(gate)list=null;}
    static void Fresh(){if(list==null || age.Elapsed>keep){list=Snapshot(); age.Restart();}}
    public static List<string> Names(){lock(gate){Fresh(); return new List<string>(list.Keys);}}
    // An app that draws its window with WebView2 keeps most of its memory in processes it shares a parent chain with.
    public static List<int> WithWebViews(string exe){
        lock(gate){
            var ids=Named(exe);
            if(ids.Count==0)return ids;
            var all=new HashSet<int>(ids);
            for(int before=-1;before!=all.Count;){
                before=all.Count;
                foreach(var w in webViews)if(all.Contains(w.Value))all.Add(w.Key);
            }
            return new List<int>(all);
        }
    }
    public static List<int> Named(string exe){
        lock(gate){
            Fresh();
            List<int> ids;
            return list.TryGetValue(exe,out ids) ? new List<int>(ids) : new List<int>();
        }
    }
    static Dictionary<string,List<int>> Snapshot(){
        var found=new Dictionary<string,List<int>>(StringComparer.OrdinalIgnoreCase);
        webViews=new List<KeyValuePair<int,int>>();
        IntPtr s=CreateToolhelp32Snapshot(2,0);
        if(s==new IntPtr(-1))return found;
        try {
            var e=new Entry(); e.Size=Marshal.SizeOf(typeof(Entry));
            for(bool more=Process32FirstW(s,ref e);more;more=Process32NextW(s,ref e)){
                int session;
                if(!ProcessIdToSessionId(e.Id,out session) || session!=mySession)continue; // Other users and services.
                List<int> ids;
                if(!found.TryGetValue(e.Exe,out ids))found[e.Exe]=ids=new List<int>();
                ids.Add(e.Id);
                if(e.Exe.Equals(WebView,StringComparison.OrdinalIgnoreCase))webViews.Add(new KeyValuePair<int,int>(e.Id,e.Parent));
            }
        } finally {CloseHandle(s);}
        return found;
    }
}

internal static class Microphone {
    // Windows records when each desktop program last started and stopped listening.
    public static string KeyFor(string exePath){
        return @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged\"+exePath.Replace('\\','#');
    }
    public static bool Busy(string key){
        using(var k=Registry.CurrentUser.OpenSubKey(key)){
            if(k==null)return false;
            return Convert.ToInt64(k.GetValue("LastUsedTimeStart",0L))>Convert.ToInt64(k.GetValue("LastUsedTimeStop",0L));
        }
    }
}
