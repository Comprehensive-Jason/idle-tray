using System;

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Pauses Superwhisper's page after each dictation, and wakes it the moment its shortcut goes down.
// Attached = Superwhisper found, keyboard hook in place. When Superwhisper closes, it detaches and waits for the next start.
internal sealed class WhisperModule : Module {
    delegate IntPtr KeyProc(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookExW(int id,KeyProc cb,IntPtr mod,uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr msg,IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandleW(IntPtr name);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);

    readonly Claim claim=new Claim(@"Local\WhisperIdle-20261226");
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Cycle cycle=new Cycle();
    readonly long[] modHookDown=new long[11];
    readonly KeyProc key;
    readonly Baseline baseline=new Baseline();
    int sinceMeasured;
    Control dispatcher;
    Timer reload;
    Target target;
    FileSystemWatcher watch, prefsWatch;
    IntPtr hook;
    HotkeyConfig hotkeys;
    int reloadRetries;
    long nextAttempt;
    int misses;
    bool failed;
    DateTime started;
    string lastProblem;
    volatile bool stopping, pauseAsked;
    volatile bool trimWhenPaused=Settings.Read(Settings.TrimWhenPaused,true);

    public WhisperModule():base("Whisper","Superwhisper","Superwhisper.exe"){key=OnKey;}
    public bool TrimWhenPaused {get{return trimWhenPaused;}}
    public bool SetTrimWhenPaused(bool on){trimWhenPaused=on; return Settings.Write(Settings.TrimWhenPaused,on);}
    public void PauseNow(){pauseAsked=true;}
    long Now {get{return clock.ElapsedMilliseconds;}}

    static int ModSlot(int vk){
        switch(vk){
            case 0xA0: return 0;
            case 0xA1: return 1;
            case 0xA2: return 2;
            case 0xA3: return 3;
            case 0xA4: return 4;
            case 0xA5: return 5;
            case 0x5B: return 6;
            case 0x5C: return 7;
            case 0x10: return 8;
            case 0x11: return 9;
            case 0x12: return 10;
            default: return -1;
        }
    }
    bool SlotDown(int slot,int vk){
        if((GetAsyncKeyState(vk)&0x8000)!=0)return true;
        long at=modHookDown[slot];
        return at!=0 && (Now-(at-1))<500;
    }
    Mods ActiveModsExcluding(int vk){
        Mods m=Mods.None;
        if((vk!=0xA0 && SlotDown(0,0xA0)) || (vk!=0xA1 && SlotDown(1,0xA1)) || (vk!=0x10 && vk!=0xA0 && vk!=0xA1 && SlotDown(8,0x10)))m|=Mods.Shift;
        if((vk!=0xA2 && SlotDown(2,0xA2)) || (vk!=0xA3 && SlotDown(3,0xA3)) || (vk!=0x11 && vk!=0xA2 && vk!=0xA3 && SlotDown(9,0x11)))m|=Mods.Control;
        if((vk!=0xA4 && SlotDown(4,0xA4)) || (vk!=0xA5 && SlotDown(5,0xA5)) || (vk!=0x12 && vk!=0xA4 && vk!=0xA5 && SlotDown(10,0x12)))m|=Mods.Alt;
        if((vk!=0x5B && SlotDown(6,0x5B)) || (vk!=0x5C && SlotDown(7,0x5C)))m|=Mods.Meta;
        return m;
    }
    bool InApp(){
        uint id;
        return GetWindowThreadProcessId(GetForegroundWindow(),out id)==0 || target.Owns(id);
    }

    void Attach(){
        target=new Target();
        AppPath=Path.Combine(target.InstallDir,"Superwhisper.exe");
        hotkeys=HotkeyConfig.LoadFile(target.PreferencesPath);
        failed=pauseAsked=false;
        cycle.Cancel();
        Array.Clear(modHookDown,0,modHookDown.Length);
        watch=new FileSystemWatcher(target.Root,"performance.json"){
            IncludeSubdirectories=true, SynchronizingObject=dispatcher,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite
        };
        watch.Created+=History;
        watch.Changed+=History;
        watch.Renamed+=History;
        watch.Error+=delegate {failed=true;};
        watch.EnableRaisingEvents=true;
        prefsWatch=new FileSystemWatcher(target.AppDataRoot,"preferences.json"){
            IncludeSubdirectories=false, SynchronizingObject=dispatcher,
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
        };
        prefsWatch.Created+=PrefsChanged;
        prefsWatch.Changed+=PrefsChanged;
        prefsWatch.Renamed+=PrefsChanged;
        prefsWatch.Error+=delegate {ScheduleReload();};
        prefsWatch.EnableRaisingEvents=true;
        hook=SetWindowsHookExW(13,key,GetModuleHandleW(IntPtr.Zero),0);
        if(hook==IntPtr.Zero)throw new Win32Exception();
        misses=0; lastProblem=null;
        Log.Write(Name,"found Superwhisper, "+hotkeys.Summary());
    }
    void Detach(string why){
        reload.Stop();
        cycle.Cancel();
        if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);
        hook=IntPtr.Zero;
        if(watch!=null)watch.Dispose();
        if(prefsWatch!=null)prefsWatch.Dispose();
        watch=prefsWatch=null;
        if(target!=null){
            target.Dispose(); // Wakes the page first.
            if(why!=null)Log.Write(Name,why);
        }
        target=null;
    }
    void Wake(){if(!target.View.Wake())failed=true;}

    void PrefsChanged(object sender,FileSystemEventArgs e){ScheduleReload();}
    void ScheduleReload(){
        if(target==null)return;
        reloadRetries=3;
        reload.Stop();
        reload.Start();
    }
    void ReloadTick(object sender,EventArgs e){
        reload.Stop();
        if(target==null)return;
        var loaded=HotkeyConfig.LoadFile(target.PreferencesPath);
        if(loaded.Error!=null && reloadRetries>0){
            reloadRetries--;
            reload.Start();
            return;
        }
        if(loaded.Summary()!=hotkeys.Summary())Log.Write(Name,"shortcuts now "+loaded.Summary());
        hotkeys=loaded;
        cycle.Cancel();
        Wake();
    }
    // After a lock, unlock, sleep, or wake: page awake, and no pause until the next finished dictation.
    void Power(object sender,PowerModeChangedEventArgs e){StartOver();}
    void Session(object sender,SessionSwitchEventArgs e){StartOver();}
    void StartOver(){
        if(stopping)return;
        try {dispatcher.BeginInvoke(new Action(delegate {if(target!=null){cycle.Cancel(); Wake();}}));}
        catch(InvalidOperationException){} // Closing.
    }

    IntPtr OnKey(int code,IntPtr message,IntPtr data){
        try {
            if(code==0 && target!=null){
                int vk=Marshal.ReadInt32(data);
                int m=message.ToInt32();
                bool down=m==256 || m==260;
                bool up=m==257 || m==261;
                int slot=ModSlot(vk);
                if(slot>=0){
                    if(down)modHookDown[slot]=Now+1;
                    else if(up)modHookDown[slot]=0;
                }
                if(down){
                    if(hotkeys.CaresAboutDown(vk)){
                        KeyAction action=hotkeys.MatchDown(vk,ActiveModsExcluding(vk));
                        if(action==KeyAction.PushToTalkDown){
                            if(!cycle.Held){
                                Wake();
                                started=DateTime.UtcNow;
                                cycle.Down(false);
                            }
                        }else if(action==KeyAction.WakeOnly){
                            Wake();
                            cycle.Down(true);
                        }else if(action==KeyAction.Cancel){
                            if(cycle.Held || cycle.Waiting)cycle.Cancel();
                        }
                    }
                }else if(up && cycle.Held && hotkeys.IsPushToTalkUp(vk)){
                    cycle.Up(Now,GetClipboardSequenceNumber());
                }
            }
        }catch(Exception){failed=true;}
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    void History(object sender,FileSystemEventArgs e){
        if(target==null || !cycle.Waiting)return;
        try {
            var report=new FileInfo(e.FullPath);
            var audio=new FileInfo(Path.Combine(report.DirectoryName,"Output.wav"));
            if(report.Exists && report.Length>0 && audio.Exists && audio.Length>0 &&
                audio.CreationTimeUtc>=started && report.LastWriteTimeUtc>=audio.CreationTimeUtc)
                cycle.Completed(Now);
        }catch(IOException){cycle.Cancel();}
    }
    void Pause(){
        target.View.Pause();
        if(!trimWhenPaused)return;
        long inRam,commit;
        target.View.Measure(out inRam,out commit);
        if(target.View.Trim()){baseline.Begin(inRam,commit); sinceMeasured=0;}
    }
    // Every 5 seconds is enough for a figure in the panel.
    void Measure(){
        if(target==null || !target.View.Paused){baseline.End(); Saved=0; return;}
        if(!baseline.Active || ++sinceMeasured%10!=1)return;
        long inRam,commit;
        target.View.Measure(out inRam,out commit);
        Saved=baseline.Saved(inRam,commit);
    }

    void Step(){
        if(!Enabled){
            Detach("turned off"); claim.Release();
            nextAttempt=0;
            Status=new Status(Light.Off,"Off");
            return;
        }
        if(!claim.Take()){Status=new Status(Light.Problem,"The old WhisperIdle is still running"); return;}
        if(target!=null && (failed || target.Gone)){
            Detach(target.Gone?"Superwhisper closed":"started over after a problem");
            Processes.Renew();
            nextAttempt=Now+2000;
        }
        if(target==null){
            if(Now<nextAttempt)return;
            nextAttempt=Now+2000;
            if(Processes.Named("Superwhisper.exe").Count==0){
                misses=0;
                Status=new Status(Light.Absent,"Not running");
                return;
            }
            try {Attach();}
            catch(Exception e){
                Detach(null);
                // Superwhisper needs a moment to open its page after starting. Past a minute, it isn't coming.
                if(++misses>=30){
                    nextAttempt=Now+30000;
                    if(e.Message!=lastProblem)Log.Write(Name,"skipped: "+e.Message);
                    lastProblem=e.Message;
                    Status=new Status(Light.Problem,e.Message);
                } else Status=new Status(Light.Waiting,"Waiting for it to start");
                return;
            }
        }
        if(hotkeys.Error!=null){
            cycle.Cancel();
            if(target.View.Paused)Wake();
        }else{
            if(!hotkeys.CanAutoPause && (cycle.Held || cycle.Waiting))cycle.Cancel();
            if(target.View.Paused && (InApp() || target.MicBusy())){
                cycle.Cancel();
                Wake();
            }else if(pauseAsked){
                if(!cycle.Held && !cycle.Waiting && !InApp() && !target.MicBusy())Pause();
            }else if(hotkeys.CanAutoPause && cycle.Waiting){
                if(InApp())cycle.Cancel();
                else if(cycle.Ready(Now,GetClipboardSequenceNumber(),target.MicBusy()))Pause();
            }
        }
        pauseAsked=false;
        Status=hotkeys.Error!=null?new Status(Light.Problem,"Shortcut not understood, staying awake"):
            !hotkeys.CanAutoPause?new Status(Light.Awake,"Push to talk is off, staying awake"):
            target.View.Paused?new Status(Light.Saving,"Paused until the next dictation"):
            cycle.Held?new Status(Light.Waiting,hotkeys.PushToTalkLabel+" held"):
            cycle.Waiting?new Status(Light.Waiting,cycle.History?(cycle.Paste?"Done, pausing in a moment":"Waiting for the text to paste"):"Waiting for the transcript"):
            new Status(Light.Awake,"Awake, pauses after a dictation");
    }
    protected override void Run(){
        dispatcher=new Control();
        dispatcher.CreateControl();
        var handle=dispatcher.Handle; // Make sure it exists on this thread.
        reload=new Timer{Interval=250};
        reload.Tick+=ReloadTick;
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.SessionSwitch+=Session;
        using(var timer=new Timer{Interval=500}){
            timer.Tick+=delegate {
                timer.Stop(); // Finding Superwhisper can pump messages, so keep ticks from nesting.
                try {if(!stopping){Step(); Measure();}}
                catch(Exception e){
                    Log.Write(Name,"problem: "+e.Message);
                    Detach("started over after a problem");
                    nextAttempt=Now+30000;
                    Status=new Status(Light.Problem,e.Message);
                }
                if(stopping)Application.ExitThread(); else timer.Start();
            };
            timer.Start();
            try {if(!stopping)Application.Run();}
            finally {
                SystemEvents.PowerModeChanged-=Power;
                SystemEvents.SessionSwitch-=Session;
                Detach("closing"); claim.Release();
                reload.Dispose(); dispatcher.Dispose();
            }
        }
    }
    protected override void Poke(){}
    public override void RequestStop(){stopping=true;}
}
