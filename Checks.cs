// No arguments: run every test. --status: one live reading. --shot file.png: draw the panel.
// --windows: open small windows for 6 seconds to test what counts as on screen.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
internal class Checks {
    static void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static Process Child(string args){
        return Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,args){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true});
    }
    static void CheckHotkeys(){
        var cfg=HotkeyConfig.FromJson(@"{
            ""p2t"": true,
            ""pushToTalkShortcut"": ""CapsLock"",
            ""toggleRecordingShortcut"": ""Shift+CapsLock"",
            ""modeSelectShortcut"": ""Control+Shift+KeyM"",
            ""cancelRecordingShortcut"": ""Escape"",
            ""clickToTalkShortcut"": """"
        }");
        Assert(cfg.Error==null && cfg.CanAutoPause && cfg.PushToTalkLabel=="CapsLock","preferences json parse");
        Assert(cfg.MatchDown(0x14,Mods.None)==KeyAction.PushToTalkDown,"capslock ptt down");
        Assert(cfg.IsPushToTalkUp(0x14) && !cfg.IsPushToTalkUp(0x1B),"capslock ptt release");
        Assert(cfg.MatchDown(0x14,Mods.Shift)==KeyAction.WakeOnly,"shift+capslock wake only");
        Assert(cfg.MatchDown(0x14,Mods.Control)==KeyAction.None,"unbound modifier ignored");
        Assert(cfg.MatchDown(0x4D,Mods.Control|Mods.Shift)==KeyAction.WakeOnly,"mode select wake only");
        Assert(cfg.MatchDown(0x1B,Mods.None)==KeyAction.Cancel,"escape cancels");
        Assert(!cfg.CaresAboutDown(0x41),"unrelated key fast-skipped");

        var chord=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Control+Space""}");
        Assert(chord.CanAutoPause && chord.MatchDown(0x20,Mods.Control)==KeyAction.PushToTalkDown,"chord ptt down");
        Assert(chord.MatchDown(0x20,Mods.None)==KeyAction.None,"chord requires modifier");
        Assert(chord.IsPushToTalkUp(0x20) && chord.IsPushToTalkUp(0xA2) && chord.IsPushToTalkUp(0xA3),"chord release on key or mod");

        var sided=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""AltRight""}");
        Assert(sided.CanAutoPause && sided.MatchDown(0xA5,Mods.None)==KeyAction.PushToTalkDown,"sided modifier ptt");
        Assert(sided.MatchDown(0xA4,Mods.None)==KeyAction.None && sided.MatchDown(0xA5,Mods.Shift)==KeyAction.None,"sided modifier ignores other side or extra mod");
        Assert(sided.IsPushToTalkUp(0xA5) && !sided.IsPushToTalkUp(0xA4),"sided modifier release");

        var genericMod=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Alt""}");
        Assert(genericMod.MatchDown(0xA4,Mods.None)==KeyAction.PushToTalkDown && genericMod.MatchDown(0xA5,Mods.None)==KeyAction.PushToTalkDown,"generic modifier matches either side");

        var modChord=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Control+Alt""}");
        Assert(modChord.CanAutoPause && modChord.MatchDown(0xA4,Mods.Control)==KeyAction.PushToTalkDown && modChord.MatchDown(0xA2,Mods.Alt)==KeyAction.PushToTalkDown,"modifier-only chord both orders");
        Assert(modChord.IsPushToTalkUp(0xA2) && modChord.IsPushToTalkUp(0xA5),"modifier-only chord release");

        var disabled=HotkeyConfig.FromJson(@"{""p2t"":false,""pushToTalkShortcut"":""CapsLock"",""toggleRecordingShortcut"":""Shift+CapsLock""}");
        Assert(disabled.Error==null && !disabled.CanAutoPause && disabled.MatchDown(0x14,Mods.Shift)==KeyAction.WakeOnly,"p2t disabled stays awake");

        var sameKey=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""F8"",""toggleRecordingShortcut"":""F8""}");
        Assert(sameKey.MatchDown(0x77,Mods.None)==KeyAction.WakeOnly,"toggle beats ptt on duplicate");

        var unsupported=HotkeyConfig.FromJson(@"{""p2t"":true,""pushToTalkShortcut"":""Mouse4""}");
        Assert(unsupported.Error!=null && !unsupported.CanAutoPause,"unsupported hotkey fails safe");

        var badJson=HotkeyConfig.FromJson("{not json");
        Assert(badJson.Error!=null && !badJson.CanAutoPause,"malformed json fails safe");

        string tmp=Path.Combine(Path.GetTempPath(),"idletray-prefs-"+Guid.NewGuid().ToString("N")+".json");
        try {
            File.WriteAllText(tmp,@"{""p2t"":true,""pushToTalkShortcut"":""F9""}");
            var loaded=HotkeyConfig.LoadFile(tmp);
            Assert(loaded.CanAutoPause && loaded.MatchDown(0x78,Mods.None)==KeyAction.PushToTalkDown,"load preferences from file");
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    static void CheckSettings(){
        string sub=@"Software\IdleTrayCheck"+Guid.NewGuid().ToString("N"), real=Settings.Key;
        Settings.Key=@"HKEY_CURRENT_USER\"+sub;
        try{
            Assert(Settings.Read("Whisper",true) && Settings.Read(Settings.TrayModule,"Whisper")=="Whisper","settings have defaults");
            Assert(Settings.Write("Whisper",false) && !Settings.Read("Whisper",true),"off is remembered");
            Assert(Settings.Write("Whisper",true) && Settings.Read("Whisper",false),"on is remembered");
            Assert(Settings.Write(Settings.TrayModule,"Todoist") && Settings.Read(Settings.TrayModule,"Whisper")=="Todoist","tray choice is remembered");
        }finally{Settings.Key=real; Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sub,false);}
    }
    const long Big=600L<<20, Small=100L<<20;
    // Ticks every 5 s from one time to another; returns the second of the first trim, or -1.
    static int Until(Rule r,int from,int to,bool onScreen=false,long bytes=Big,bool busy=false){
        for(int s=from;s<=to;s+=5)if(r.ShouldTrim(TimeSpan.FromSeconds(s),onScreen,bytes,busy))return s;
        return -1;
    }
    // When it trims an app that always has this share of its memory out of RAM: the first six times, in seconds.
    static string Trims(Rule r,double share){
        var at=new List<string>();
        for(int s=0;s<=3600 && at.Count<6;s+=5){
            if(at.Count>0)r.Observe(share);
            if(r.ShouldTrim(TimeSpan.FromSeconds(s),false,Big,false))at.Add(s.ToString());
        }
        return String.Join(" ",at.ToArray());
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] static extern bool SetProcessWorkingSetSize(IntPtr process,IntPtr least,IntPtr most);
    static void CheckLocked(){
        var app=new App(Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName));
        Processes.Renew();
        var r=app.Read();
        Assert(r.Kept==0 && !r.Locked,"an ordinary app keeps nothing in RAM");
        using(var me=Process.GetCurrentProcess()){
            IntPtr least=me.MinWorkingSet, most=me.MaxWorkingSet;
            Assert(SetProcessWorkingSetSize(me.Handle,(IntPtr)(200<<20),(IntPtr)(220<<20)),"raised the minimum");
            r=app.Read();
            Assert(r.Locked && r.Kept==r.Bytes,"an app that keeps itself in RAM is recognized");
            SetProcessWorkingSetSize(me.Handle,least,most);
        }
        Assert(!Memory.Locked(300,100) && Memory.Locked(300,150) && !Memory.Locked(0,0),"a small locked part still leaves something to trim");
    }
    static void CheckRule(){
        Assert(Until(new Rule(),0,3600)==10,"trims 10 s after leaving the screen");
        Assert(Until(new Rule(),0,3600,onScreen:true)==-1,"never trims while on screen");
        Assert(Until(new Rule(),0,3600,bytes:Small)==-1,"leaves a small app alone");
        Assert(Until(new Rule(),0,3600,busy:true)==-1,"leaves a busy app alone");
        var r=new Rule(); Until(r,0,5); Until(r,10,10,onScreen:true);
        Assert(Until(r,15,3600)==25,"showing the window restarts the 10 s");
        r=new Rule(); Until(r,0,10);
        Assert(Until(r,15,3600)==130,"waits 2 minutes between trims");
        r=new Rule(); Until(r,0,60,busy:true);
        Assert(Until(r,65,3600)==65,"trims once work ends");
        r=new Rule(); Until(r,0,5);
        Assert(Until(r,7200,9000)==7210,"sleep does not count as time off screen");
        r=new Rule(); Until(r,0,10); r.Forget();
        Assert(Until(r,15,3600)==25,"a restarted app starts over");
        r=new Rule();
        Assert(Trims(r,0.2)=="10 130 370 850 1810 2770","waits longer each time an app reads its memory straight back, up to 16 minutes");
        Until(r,3605,3605,onScreen:true);
        Assert(Until(r,3610,9000)==3620 && Until(r,3625,9000)==3740,"starts over once the app was on screen");
        Assert(Trims(new Rule(),0.5)=="10 130 250 370 490 610","keeps to 2 minutes while trimming helps");
    }
    static ScreenView.Pane P(int x,int y,int w,int h,bool ours,bool solid=true,bool active=false){
        return new ScreenView.Pane{Area=new Rectangle(x,y,w,h),Ours=ours,Solid=solid,Active=active};
    }
    static bool Showing(params ScreenView.Pane[] frontToBack){
        return ScreenView.AnyShowing(new List<ScreenView.Pane>(frontToBack),new List<Rectangle>{new Rectangle(0,0,1920,1080),new Rectangle(1920,0,1920,1080)});
    }
    static void CheckScreen(){
        Assert(Showing(P(100,100,800,600,true)),"an open window shows");
        Assert(!Showing(P(0,0,1920,1080,false),P(100,100,800,600,true)),"covered by one window");
        Assert(Showing(P(100,100,800,600,true),P(0,0,1920,1080,false)),"in front of a window");
        Assert(!Showing(P(0,0,960,1080,false),P(960,0,960,1080,false),P(100,100,1500,600,true)),"covered by two side by side");
        Assert(Showing(P(0,0,960,1080,false),P(100,100,1500,600,true)),"half covered still shows");
        Assert(!Showing(P(0,0,1910,1080,false),P(0,0,1920,1080,true)),"a sliver does not count");
        Assert(Showing(P(0,0,1920,1080,false,solid:false),P(100,100,800,600,true)),"a see-through overlay is not cover");
        Assert(Showing(P(0,0,1920,1080,false),P(100,100,800,600,true,active:true)),"the active window always shows");
        Assert(Showing(P(0,0,1920,1080,false),P(1800,100,800,600,true)),"spills onto the second screen");
        Assert(!Showing(P(0,0,18,18,true)),"a tiny helper window does not count");
        Assert(!Showing(P(5000,100,800,600,true)),"parked outside every screen");
        Assert(!Showing(P(0,0,1920,1080,false),P(100,100,800,600,true),P(200,200,300,300,true)),"two covered windows");
    }
    sealed class Quiet : Form { // Opens in a corner without taking the keyboard.
        public Quiet(int x,int width,double opacity){
            var a=Screen.PrimaryScreen.WorkingArea;
            StartPosition=FormStartPosition.Manual; Bounds=new Rectangle(a.Right-420+x,a.Bottom-300,width,280);
            Text="Idle Tray check"; TopMost=true; ShowInTaskbar=false; if(opacity<1)Opacity=opacity;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
    }
    static void Settle(){var t=Stopwatch.StartNew(); while(t.ElapsedMilliseconds<500){Application.DoEvents(); Thread.Sleep(20);}}
    static bool Covered(string size){
        using(var cover=Child("cover "+size)){
            cover.StandardOutput.ReadLine(); Settle();
            bool shows=ScreenView.Shows(new[]{Process.GetCurrentProcess().Id});
            cover.Kill(); cover.WaitForExit(); Settle();
            return !shows;
        }
    }
    // An app closing and starting again, with a process list that is up to 20 seconds old.
    static void CheckRestart(){
        var app=new App(Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName));
        string name="IdleTrayCheck"+Guid.NewGuid().ToString("N");
        using(new EventWaitHandle(false,EventResetMode.AutoReset,name)){
            using(var a=Child("worker "+name)){
                Processes.Renew();
                Assert(app.Read().Processes==2 && app.Read().Bytes>0,"finds both processes");
                a.Kill(); a.WaitForExit();
                Assert(app.Read().Processes==1,"skips one that closed since the list was made");
                app.Trim();
            }
            using(var b=Child("worker "+name)){
                Processes.Renew();
                Assert(app.Read().Processes==2,"finds it after a restart");
                b.Kill(); b.WaitForExit();
            }
        }
        Assert(new App("no-such-program.exe").Read().Processes==0,"an app that isn't running");
    }
    static void CheckSavings(){
        const long mb=1<<20;
        var b=new Baseline();
        Assert(b.Saved(10*mb,100*mb)==0,"nothing saved before a trim");
        b.Begin(500*mb,1000*mb);
        Assert(b.Saved(30*mb,1000*mb)==470*mb,"counts what left RAM");
        Assert(b.Saved(30*mb,500*mb)==220*mb,"does not count memory the app freed itself");
        Assert(b.Saved(600*mb,1000*mb)==0,"never negative");
        b.Begin(160*mb,1000*mb);
        Assert(b.Saved(30*mb,1000*mb)==470*mb,"a second trim keeps the first size");
        b.End(); Assert(b.Saved(30*mb,1000*mb)==0,"ends when the app is back");
        var c=new Compressed();
        for(int i=0;i<20;i++)c.Observe(500*mb,250*mb);
        Assert(Math.Abs(c.Share-0.5)<0.01 && Math.Abs(c.Net(100*mb)-50*mb)<mb,"subtracts what stays in RAM compressed");
        for(int i=0;i<60;i++)c.Observe(500*mb,-900*mb);
        Assert(c.Share==0.25,"never claims a trim was free");
    }
    static void CheckAdding(){
        foreach(var exe in new[]{"MsMpEng.exe","explorer.exe","steam.exe","vgc.exe","msedgewebview2.exe","LogiOptionsPlus_Agent.exe",""})Assert(NeverTouch.Exe(exe),"never touches "+(exe==""?"a nameless program":exe));
        foreach(var exe in new[]{"Obsidian.exe","logioptionsplus.exe","T3 Code (Beta).exe","Raycast.exe"})Assert(!NeverTouch.Exe(exe),"may trim "+exe);
        Assert(NeverTouch.Path(@"D:\SteamLibrary\steamapps\common\x\x.exe") && NeverTouch.Path(Environment.SystemDirectory+@"\x.exe") && !NeverTouch.Path(@"C:\Program Files\x\x.exe"),"never touches games or Windows by folder");
        string sub=@"Software\IdleTrayCheck"+Guid.NewGuid().ToString("N"), real=Settings.Key;
        Settings.Key=@"HKEY_CURRENT_USER\"+sub;
        try {
            Assert(AddedApp.Load(new string[0]).Count==0,"no added apps at first");
            Assert(AddedApp.Save(new Module[]{new AddedApp("Obsidian.exe","Obsidian"),new Fake("a","Built in",Light.Off,"",null)}),"added apps are saved");
            var back=AddedApp.Load(new string[0]);
            Assert(back.Count==1 && back[0].Exe=="Obsidian.exe" && back[0].Name=="Obsidian","added apps come back");
            Settings.Write(Settings.AddedApps,new[]{"explorer.exe|Explorer","ClickUp.exe|ClickUp","junk","A.exe|A","a.exe|A"});
            Assert(AddedApp.Load(new[]{"clickup.exe"}).Count==1,"skips forbidden, built in, broken, and repeated entries");
            Settings.Write(Settings.AddedApps,new[]{"z.exe|Zed","b.exe|beta","a.exe|Alpha"});
            Assert(String.Join(" ",AddedApp.Load(new string[0]).ConvertAll(a=>a.Name).ToArray())=="Alpha beta Zed","added apps are in alphabetical order");
        } finally {Settings.Key=real; Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sub,false);}
    }
    // Read only: what the "Add an app" menu would offer, what is playing sound, and how long those take.
    static void PrintFound(){
        var t=Stopwatch.StartNew();
        var list=Candidate.Find(new string[0]);
        Console.WriteLine("Found in "+t.ElapsedMilliseconds+" ms:");
        foreach(var c in list)Console.WriteLine("  {0,6} MB  {1}  ({2})",c.Bytes>>20,c.Name,c.Exe);
        t.Restart();
        var sound=Audio.Active();
        Console.WriteLine("Sound, in "+t.ElapsedMilliseconds+" ms:");
        foreach(int id in sound)try {using(var p=Process.GetProcessById(id))Console.WriteLine("  "+id+" "+p.ProcessName);} catch(ArgumentException){}
        t.Restart();
        Console.WriteLine("Compressed memory: "+(Compressed.Size()>>20)+" MB, in "+t.ElapsedMilliseconds+" ms");
    }
    // The same question with real windows on the real screen, for about 6 seconds.
    static void CheckWindows(){
        var me=new[]{Process.GetCurrentProcess().Id};
        using(var f=new Quiet(0,400,1)){
            Assert(!ScreenView.Shows(me),"no window");
            f.Show(); Settle(); Assert(ScreenView.Shows(me),"open window");
            Assert(Covered("-5 410 1"),"covered window");
            Assert(ScreenView.Shows(me),"uncovered again");
            Assert(!Covered("-5 200 1"),"half covered window");
            Assert(!Covered("-5 410 0.5"),"window behind a see-through one");
            f.WindowState=FormWindowState.Minimized; Settle(); Assert(!ScreenView.Shows(me),"minimized window");
            f.WindowState=FormWindowState.Normal; Settle(); Assert(ScreenView.Shows(me),"restored window");
            f.Hide(); Settle(); Assert(!ScreenView.Shows(me),"hidden window");
        }
    }
    sealed class Fake : Module {
        public Fake(string id,string name,Light light,string text,string path,long saved=0):base(id,name,"fake.exe"){Status=new Status(light,text); AppPath=path; Saved=saved;}
        protected override void Run(){} protected override void Poke(){} public override void RequestStop(){}
    }
    static void CheckOverview(){
        var list=new List<Module>{new Fake("a","One",Light.Saving,"Off screen",null)};
        var o=new Overview(list);
        Assert(o.Status.Light==Light.Awake,"nothing saved is not a saving");
        list.Add(new Fake("b","Two",Light.Saving,"Off screen",null,900L<<20)); o.Update();
        Assert(o.Status.Light==Light.Saving && o.Status.Text.StartsWith("Saving about "),"savings are added up");
        var before=o.Status; o.Update();
        Assert(o.Status==before,"no change, no new status");
        list.Add(new Fake("c","Three",Light.Problem,"Broken",null)); o.Update();
        Assert(o.Status.Light==Light.Problem && o.Status.Text=="Three: Broken","a problem in any app shows");
    }
    // One reading of ClickUp and Todoist, as the trim modules see them.
    static void PrintStatus(){
        foreach(var exe in new[]{"ClickUp.exe","Todoist.exe"}){
            var r=new App(exe).Read();
            Console.WriteLine("{0:HH:mm:ss}  {1,-12} {2} processes, {3} MB in RAM, {4}, {5:0.0} s CPU so far",DateTime.Now,exe,r.Processes,r.Bytes>>20,r.OnScreen?"on screen":"off screen",r.Cpu.TotalSeconds);
        }
    }
    // Pausing without a dictation: after a start, an unlock, or a resume.
    static void CheckRest(){
        var c=new Cycle();
        c.Rest(0);
        Assert(!c.RestReady(29000,false) && c.RestReady(30000,false) && !c.RestReady(90000,false),"rests once after 30 quiet seconds");
        c.Rest(0);
        Assert(!c.RestReady(29000,true) && !c.RestReady(58000,false) && c.RestReady(59000,false),"use restarts the 30 seconds");
        c.Rest(0); c.Down(false);
        Assert(!c.RestReady(40000,false),"a dictation takes over");
        c.Cancel(); c.Down(true,0); c.Rest(1000);
        Assert(!c.RestReady(300000,false),"a recording from before a lock isn't paused");
        c.Completed(301000);
        Assert(!c.RestReady(330000,false) && c.RestReady(331000,false),"until 30 seconds after its report");
        c.Down(false,0); c.Up(5000,1); c.Rest(6000);
        Assert(!c.RestReady(60000,false),"nor is a transcript that was still on its way");
        c.Listen(604500,false); c.RestReady(604500,false);
        Assert(c.Recording,"for 10 minutes"); c.Listen(605000,false);
        Assert(!c.RestReady(605000,false) && c.RestReady(634500,false),"a report that never comes stops counting after 10 minutes");
        c.Down(true,0); c.Listen(900000,true); c.Listen(1499000,false);
        Assert(c.Recording,"the 10 minutes start when a long recording ends");
        c.Listen(1500000,null);
        Assert(c.Recording,"and wait while the microphone can't be read");
        c.Forget();
        Assert(!c.Recording,"a closed app has no recording");
        c=new Cycle(); c.Rest(0); c.Listen(500,true); c.RestReady(500,true); c.Listen(5000,false);
        Assert(!c.RestReady(60000,false),"a recording from before the start isn't paused");
        c.Completed(61000); c.Listen(65000,true);
        Assert(!c.Recording,"the microphone's last seconds aren't a new recording");
        c.Listen(66000,false); c.Listen(71000,true);
        Assert(c.Recording,"but use after a silence is");
        c=new Cycle(); c.Down(false,0); c.Up(1000,1); c.Completed(2000); c.Ready(2000,2,false);
        c.Listen(2500,false); c.Listen(3000,true);
        Assert(!c.Recording,"an answer from before the report doesn't end the last seconds");
        c.Listen(6000,false); c.Listen(8000,true); c.Listen(9000,false);
        Assert(!c.Ready(30000,2,false),"an earlier dictation doesn't pause a newer recording");
        c.Completed(31000);
        Assert(!c.Ready(40000,2,false) && c.Ready(41000,2,false),"until its report");
        c=new Cycle(); c.CatchUp(100000);
        Assert(c.CatchingUp && !c.RestReady(109000,false) && c.RestReady(110000,false) && !c.CatchingUp,"catching up takes 10 seconds");
        c.CatchUp(100000);
        Assert(!c.RestReady(105000,true) && !c.RestReady(134000,false) && c.RestReady(135000,false),"use while catching up waits the full 30");
        c.CatchUp(100000); c.Down(false,101000);
        Assert(!c.CatchingUp && !c.RestReady(200000,false),"a dictation takes over from catching up");
        Assert(!Cycle.ListNear(294999,900000) && Cycle.ListNear(295000,900000) && Cycle.ListNear(314999,900000) && !Cycle.ListNear(315000,900000),"awake from 5 seconds before the list of apps is due, until it is 15 late");
        Assert(Cycle.ListNear(0,900000) && Cycle.ListNear(2999,900000) && !Cycle.ListNear(3000,900000) && !Cycle.ListNear(-1,900000),"and for 3 seconds after it came");
        Assert(!Cycle.ListNear(264000,294999) && Cycle.ListNear(264000,295000) && Cycle.ListNear(4000,314999) && !Cycle.ListNear(14000,315000),"and for the second list after a start, which comes early");
        c=new Cycle(); c.Rest(0,90000); c.RestReady(20000,false); c.Rest(40000);
        Assert(!c.RestReady(89000,false) && c.RestReady(90000,false),"waits longer after a start, even with a lock in between");
    }
    // Prints which programs are recording, each time that changes, for a minute.
    static void WatchRecording(){
        string last=null;
        for(var t=Stopwatch.StartNew();t.ElapsedMilliseconds<60000;Thread.Sleep(200)){
            var ids=Audio.Active(Audio.Microphones);
            var app=new HashSet<int>(Processes.WithWebViews("Superwhisper.exe"));
            var names=new List<string>();
            foreach(int id in ids)try {names.Add(Process.GetProcessById(id).ProcessName+(app.Contains(id)?" (Superwhisper)":""));} catch(ArgumentException){}
            names.Sort();
            string now=names.Count==0?"nothing":String.Join(", ",names.ToArray());
            if(now!=last)Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ")+"recording: "+now);
            last=now;
        }
    }
    // Draws the panel to a picture file, with made-up states, without opening it.
    static void Shot(string file){
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var list=new List<Module>{
            new Fake("a","Superwhisper",Light.Saving,"Paused",local+@"\superwhisper\Superwhisper.exe"),
            new Fake("b","ClickUp",Light.Saving,"Off screen, 84 MB (was 541 MB)",local+@"\Programs\desktop\ClickUp.exe",457L<<20),
            new Fake("c","Todoist",Light.Problem,"Can't read it: Access is denied, and so on until the text runs out",local+@"\Programs\todoist\Todoist.exe"),
            new Fake("d","Google Drive",Light.Absent,"Not running",null)};
        var some=new List<Module>(list);
        some.Add(new AddedApp("m.exe","Obsidian"));
        Settings.Key=@"HKEY_CURRENT_USER\Software\IdleTrayShot";
        using(var all=new Bitmap(1100,760))
        using(var g=Graphics.FromImage(all)){
            g.Clear(Color.Gray);
            var many=new List<Module>(list);
            for(int i=1;i<=6;i++)many.Add(new AddedApp("m"+i+".exe","Another program "+i));
            var few=new Overview(new List<Module>{list[0],list[1]}); var lots=new Overview(many);
            // The usual few apps, then more than fit, with Idle Tray itself in the tray icon.
            for(int i=0;i<2;i++)using(var p=new Panel(i==0?some:many,i==0?few:lots,()=>i==0?list[1]:lots,m=>{},w=>{},c=>{},a=>{},new Theme(i==0),Cursor.Position,new Rectangle(0,0,1920,1020))){
                p.Location=new Point(-9000,-9000); p.Show(); // Off every screen, so the switches exist to be drawn.
                ((Switch)p.List.Controls[3].Controls[0]).Checked=false;
                if(i==1)p.Reveal(many[many.Count-1]);
                using(var b=new Bitmap(p.Width,p.Height)){p.DrawToBitmap(b,new Rectangle(Point.Empty,p.Size)); g.DrawImage(b,20+i*(p.Width+20),10,p.Width,p.Height);}
            }
            int x=20; // Tray badges: each app in each state, on a dark and a light taskbar.
            g.FillRectangle(Brushes.Black,0,670,1100,45); g.FillRectangle(Brushes.WhiteSmoke,0,715,1100,45);
            foreach(Light light in Enum.GetValues(typeof(Light)))foreach(var m in list){
                IntPtr h; var icon=Icons.Badge(new Fake(m.Id,m.Name,light,"",m.AppPath),out h);
                g.DrawIcon(icon,x,676); g.DrawIcon(icon,x,721); Icons.Release(icon,h); x+=40;
            }
            foreach(var o in new[]{few,lots}){
                IntPtr h; var icon=Icons.Badge(o,out h); // Idle Tray itself: all well, then with a problem.
                g.DrawIcon(icon,x,676); g.DrawIcon(icon,x,721); Icons.Release(icon,h); x+=40;
            }
            all.Save(file);
        }
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\IdleTrayShot",false);
    }
    [STAThread] static void Main(string[] args){
        if(args.Length==1 && args[0]=="--status"){PrintStatus(); return;}
        if(args.Length==1 && args[0]=="--found"){PrintFound(); return;}
        if(args.Length==1 && args[0]=="--recording"){WatchRecording(); return;}
        if(args.Length==1 && args[0]=="--windows"){CheckWindows(); return;}
        if(args.Length==4 && args[0]=="cover"){
            var f=new Quiet(int.Parse(args[1]),int.Parse(args[2]),double.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture));
            f.Shown+=delegate {Console.WriteLine("shown");};
            Application.Run(f); return;
        }
        if(args.Length==2 && args[0]=="--shot"){Shot(args[1]); return;}
        if(args.Length>0 && args[0]=="worker"){
            byte[] buf=new byte[12*1024*1024];
            for(int i=0;i<buf.Length;i+=4096)buf[i]=(byte)(i&255);
            var t=Stopwatch.StartNew(); var beat=EventWaitHandle.OpenExisting(args[1]);
            while(t.ElapsedMilliseconds<15000){beat.Set();Thread.Sleep(20);}
            GC.KeepAlive(buf);
            return;
        }
        if(args.Length>0 && args[0]=="owner"){
            var worker=Process.GetProcessById(int.Parse(args[1]));
            if(worker.ProcessName!=Process.GetCurrentProcess().ProcessName)throw new Exception();
            var r=new Renderer(worker);
            r.Pause();
            Console.WriteLine("paused");
            Thread.Sleep(5000);
            return;
        }
        var c=new Cycle();
        CheckHotkeys();
        CheckSettings();
        CheckRule();
        CheckScreen();
        CheckRestart();
        CheckSavings();
        CheckAdding();
        CheckOverview();
        CheckLocked();
        c.Down(false);c.Down(false);c.Completed(5);
        Assert(c.Held && !c.Ready(60000,2,false),"held and repeat");
        c.Up(0,1);
        Assert(!c.Ready(100,2,false) && !c.Ready(12000,2,false),"clipboard alone");
        c.Completed(13000);
        Assert(!c.Ready(20000,2,false) && !c.Ready(22500,3,false) && !c.Ready(32000,3,false),"clipboard restoration resets grace");
        Assert(c.Ready(32500,3,false) && !c.Ready(36000,3,false),"one pause after both signals");
        c.Down(false);c.Up(0,1);c.Completed(1);
        Assert(!c.Ready(12000,1,false) && !c.Ready(90000,2,false) && !c.Waiting,"no clipboard or timeout");
        c.Down(false);c.Up(0,1);c.Completed(1);c.Ready(100,2,false);c.Down(false);
        Assert(!c.Ready(12000,2,false) && !c.History && !c.Paste,"new hold invalidates old evidence");
        c.Cancel();c.Down(true);c.Up(0,1);
        Assert(!c.Waiting,"toggle stays awake");
        c.Down(false);c.Up(0,1);c.Completed(1);c.Ready(100,2,false);
        Assert(!c.Ready(15000,2,true) && c.Waiting && !c.Ready(24000,2,false) && c.Ready(25000,2,false),"microphone in use postpones the pause");
        c.Down(false);c.Up(0,0);c.Completed(1);c.Ready(100,1,false);
        Assert(c.Ready(10100,1,false),"first copy since Windows started counts");
        c.Down(false);c.Up(0,5);c.Completed(1);c.Ready(100,0,false);
        Assert(!c.Ready(10200,5,false) && !c.Paste,"a missing clipboard number is not a copy");
        CheckRest();
        string name="IdleTrayCheck"+Guid.NewGuid().ToString("N");
        using(var beat=new EventWaitHandle(false,EventResetMode.AutoReset,name))
        using(var child=Child("worker "+name)){
            try{
                Assert(beat.WaitOne(3000),"initial heartbeat");
                using(var r=new Renderer(Process.GetProcessById(child.Id))){
                    for(int i=0;i<2;i++){
                        r.Pause();beat.Reset();
                        Assert(!beat.WaitOne(350),"paused worker");
                        if(i==0){
                            child.Refresh();
                            long beforeWs=child.WorkingSet64;
                            Assert(r.Trim(),"trim working set");
                            child.Refresh();
                            Assert(child.WorkingSet64<beforeWs/2,"working set dropped ("+(beforeWs/1048576)+"MB -> "+(child.WorkingSet64/1048576)+"MB)");
                        }
                        Assert(r.Wake(),"resume status");
                        Assert(beat.WaitOne(2000),"worker runs again");
                    }
                }
                using(var owner=Child("owner "+child.Id)){
                    Assert(owner.StandardOutput.ReadLine()=="paused","owner suspended worker");
                    beat.Reset();
                    Assert(!beat.WaitOne(350),"worker stationary");
                    owner.Kill();owner.WaitForExit();
                    Assert(beat.WaitOne(2000),"Windows releases pause on owner crash");
                }
            }finally{if(!child.HasExited)child.Kill();}
        }
    }
}