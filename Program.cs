using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// The tray icon, its menu, and starting and stopping the modules.
internal sealed class Program : ApplicationContext {
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    readonly List<Module> modules;
    readonly WhisperModule whisper;
    readonly Overview overview;
    readonly NotifyIcon tray=new NotifyIcon();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=500};
    readonly EventWaitHandle show, quit;
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    Icon icon; IntPtr iconHandle;
    Module chosen;
    Status drawn; Module drawnFor; string drawnPath;
    Panel panel;
    int closedAt;

    Program(EventWaitHandle show,EventWaitHandle quit){
        this.show=show; this.quit=quit;
        whisper=new WhisperModule();
        modules=new List<Module>{
            whisper,
            new ClickUp(),
            new Todoist(),
            new DriveModule()
        };
        modules.AddRange(AddedApp.Load(Taken()).ToArray());
        string saved=Settings.Read(Settings.TrayModule,whisper.Id);
        overview=new Overview(modules);
        chosen=saved==overview.Id ? overview : modules.Find(m=>m.Id==saved) ?? whisper;
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(o,e)=>{if(e.Button==MouseButtons.Left)Toggle();};
        menu.Opening+=(o,e)=>{FillMenu(); e.Cancel=false;};
        timer.Tick+=delegate {
            if(quit.WaitOne(0)){ExitThread(); return;}
            if(show.WaitOne(0))Open();
            Refresh();
        };
        foreach(var m in modules)m.Start();
        Refresh();
        tray.Visible=true;
        timer.Start();
    }
    void Warn(string what){tray.ShowBalloonTip(5000,"Idle Tray","Could not save the setting for "+what+". It applies until Idle Tray exits.",ToolTipIcon.Warning);}
    // Clicking the icon while the panel is open closes the panel first (it lost focus), so don't open it straight away again.
    void Toggle(){if(panel==null && unchecked(Environment.TickCount-closedAt)>300)Open();}
    void Open(){Open(Cursor.Position);}
    void Open(Point at){
        if(panel!=null){panel.Activate(); return;}
        var made=panel=new Panel(modules,overview,()=>chosen,Choose,Warn,Add,Remove,new Theme(),at,Screen.FromPoint(at).WorkingArea);
        panel.FormClosed+=delegate {if(panel==made)panel=null; closedAt=Environment.TickCount;};
        panel.Show();
        panel.Activate();
    }
    List<string> Taken(){return modules.ConvertAll(m=>m.Exe);}
    void Add(Candidate c){
        if(Taken().Exists(e=>e.Equals(c.Exe,StringComparison.OrdinalIgnoreCase)))return;
        var app=new AddedApp(c.Exe,c.Name);
        int before=modules.FindIndex(m=>m is AddedApp && AddedApp.ByName(m,app)>0);
        modules.Insert(before<0?modules.Count:before,app); // Alphabetical, after the built-in ones.
        if(!app.Enabled)app.SetEnabled(true); // Left off when it was removed earlier.
        app.Start();
        ListChanged("added "+c.Name,app);
    }
    void Remove(AddedApp app){
        app.RequestStop();
        app.Join(4000);
        modules.Remove(app);
        if(chosen==app)Choose(whisper);
        ListChanged("removed "+app.Name,null);
    }
    void ListChanged(string what,Module added){
        Log.Write("Idle Tray",what);
        if(!AddedApp.Save(modules))Warn("the added apps");
        // Open a new panel with the right rows, once the menu that led here has closed.
        var old=panel;
        if(old!=null)SynchronizationContext.Current.Post(delegate {
            var at=old.At; int scrolled=-old.List.AutoScrollPosition.Y;
            old.Close();
            Open(at);
            if(added!=null)panel.Reveal(added); else panel.List.AutoScrollPosition=new Point(0,scrolled);
        },null);
    }
    void Choose(Module m){chosen=m; if(!Settings.Write(Settings.TrayModule,m.Id))Warn("the tray icon"); Refresh();}
    void Refresh(){
        if(chosen==overview)overview.Update();
        var status=chosen.Status;
        if(status==drawn && chosen==drawnFor && chosen.AppPath==drawnPath)return;
        // A new size in MB alone needs no new picture.
        bool redraw=drawn==null || status.Light!=drawn.Light || chosen!=drawnFor || chosen.AppPath!=drawnPath;
        drawn=status; drawnFor=chosen; drawnPath=chosen.AppPath;
        string tip=chosen.Name+": "+status.Text;
        tray.Text=tip.Length>63?tip.Substring(0,63):tip;
        if(!redraw)return;
        Icon old=icon; IntPtr oldHandle=iconHandle;
        icon=Icons.Badge(chosen,out iconHandle);
        tray.Icon=icon;
        Icons.Release(old,oldHandle);
    }
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", RunName="IdleTray";
    static string RunCommand {get{return "\""+Application.ExecutablePath+"\"";}}
    static bool StartsAtSignIn(){using(var k=Registry.CurrentUser.OpenSubKey(RunKey))return k!=null && (k.GetValue(RunName) as string)==RunCommand;}
    static void SetStartsAtSignIn(bool on){
        using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){if(on)k.SetValue(RunName,RunCommand); else k.DeleteValue(RunName,false);}
    }
    static ToolStripMenuItem Item(string text,bool ticked,Action act){
        var i=new ToolStripMenuItem(text){Checked=ticked};
        i.Click+=delegate {act();};
        return i;
    }
    void FillMenu(){
        while(menu.Items.Count>0)menu.Items[0].Dispose();
        menu.Items.Add(Item("Open",false,Open));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Pause Superwhisper now",false,whisper.PauseNow));
        menu.Items[2].Enabled=whisper.Status.Light==Light.Awake;
        menu.Items.Add(Item("Trim Superwhisper's RAM when paused",whisper.TrimWhenPaused,()=>{if(!whisper.SetTrimWhenPaused(!whisper.TrimWhenPaused))Warn("Superwhisper");}));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Start at sign-in",StartsAtSignIn(),()=>SetStartsAtSignIn(!StartsAtSignIn())));
        menu.Items.Add(Item("Open the log",false,()=>{
            try {using(Process.Start(Log.File)){}} catch(Exception e){tray.ShowBalloonTip(5000,"Idle Tray",e.Message,ToolTipIcon.Warning);}
        }));
        menu.Items.Add(Item("Wake everything and exit",false,ExitThread));
        MenuColors.Apply(menu,new Theme());
    }
    protected override void ExitThreadCore(){
        timer.Stop();
        if(panel!=null)panel.Close();
        foreach(var m in modules)m.RequestStop();
        foreach(var m in modules)m.Join(4000); // Whatever is left wakes anyway when this process ends.
        tray.Visible=false;
        tray.Dispose();
        base.ExitThreadCore();
    }
    // Opens the panel of the copy already running; --quit closes that copy.
    [STAThread] static int Main(string[] args){
        bool first;
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\IdleTray-show"))
        using(var quit=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\IdleTray-quit"))
        using(var single=new Mutex(true,@"Local\IdleTray",out first)){
            bool quitting=args.Length==1 && args[0]=="--quit";
            if(args.Length>0 && !quitting)return 2;
            if(!first){
                AllowSetForegroundWindow(-1); // Lets the running copy's panel take the focus, so that a click elsewhere closes it.
                (quitting?quit:show).Set(); return 0;
            }
            if(quitting)return 0;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Log.Write("Idle Tray","started, version "+Application.ProductVersion);
            try {Application.Run(new Program(show,quit));}
            catch(Exception e){Log.Write("Idle Tray","stopped by a problem: "+e); throw;}
            Log.Write("Idle Tray","stopped");
        }
        return 0;
    }
}
