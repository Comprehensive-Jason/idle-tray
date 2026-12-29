using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

// An app picked in the panel's "Add an app" menu. It is only ever trimmed, never paused.
internal sealed class AddedApp : TrimModule {
    public AddedApp(string exe,string name):base("App:"+exe.ToLowerInvariant(),name,exe,@"Local\IdleTray-"+exe.ToLowerInvariant()){}
    public static List<AddedApp> Load(ICollection<string> taken){
        var list=new List<AddedApp>();
        var seen=new HashSet<string>(taken,StringComparer.OrdinalIgnoreCase);
        foreach(var line in Settings.ReadList(Settings.AddedApps)){
            int bar=line.IndexOf('|');
            if(bar<=0)continue;
            string exe=line.Substring(0,bar);
            if(!NeverTouch.Exe(exe) && seen.Add(exe))list.Add(new AddedApp(exe,line.Substring(bar+1)));
        }
        list.Sort((a,b)=>ByName(a,b));
        return list;
    }
    public static int ByName(Module a,Module b){return String.Compare(a.Name,b.Name,StringComparison.CurrentCultureIgnoreCase);}
    public static bool Save(IEnumerable<Module> modules){
        var lines=new List<string>();
        foreach(var m in modules)if(m is AddedApp)lines.Add(m.Exe+"|"+m.Name);
        return Settings.Write(Settings.AddedApps,lines.ToArray());
    }
}

// Finds the running programs worth offering in that menu.
internal sealed class Candidate {
    delegate bool Visit(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,IntPtr data);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    public string Exe, Name, Path;
    public long Bytes;
    public static List<Candidate> Find(ICollection<string> taken){
        // Only programs with a window of their own, open or hidden. The rest are background parts of something.
        var windowed=new HashSet<int>();
        EnumWindows((w,data)=>{
            int pid;
            if((GetWindowLongPtr(w,-16).ToInt64() & 0x40000000)==0 && (GetWindowLongPtr(w,-20).ToInt64() & 0x80)==0 && GetWindowTextLengthW(w)>0 && GetWindowThreadProcessId(w,out pid)!=0)windowed.Add(pid);
            return true;
        },IntPtr.Zero);
        var found=new List<Candidate>();
        var skip=new HashSet<string>(taken,StringComparer.OrdinalIgnoreCase);
        Processes.Renew();
        foreach(var exe in Processes.Names()){
            if(skip.Contains(exe) || NeverTouch.Exe(exe) || !Processes.Named(exe).Exists(windowed.Contains))continue;
            var app=new App(exe);
            long bytes, commit, kept;
            try {app.Size(out bytes,out commit,out kept);} catch(Win32Exception){continue;} // Runs as administrator, so it can't be trimmed.
            if(Memory.Locked(bytes,kept))continue; // Trimming would do nothing.
            // Goes by all its memory, not just what is in RAM: when RAM is short, Windows has moved some out already.
            if(commit>Rule.TrimAbove && app.Path!=null)found.Add(new Candidate{Exe=exe,Path=app.Path,Bytes=bytes,Name=NameOf(app.Path)});
        }
        found.Sort((a,b)=>b.Bytes.CompareTo(a.Bytes));
        if(found.Count>12)found.RemoveRange(12,found.Count-12);
        return found;
    }
    static string NameOf(string path){
        string name=null;
        try {name=FileVersionInfo.GetVersionInfo(path).FileDescription;} catch(System.IO.IOException){}
        name=(name??"").Replace("|"," ").Trim();
        if(name=="" || name.Length>30)name=System.IO.Path.GetFileNameWithoutExtension(path);
        return name;
    }
}
