using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Colors that follow Windows' light or dark setting and accent color.
internal sealed class Theme {
    public readonly bool Dark;
    public readonly Color Back, Card, Line, Text, Dim, Accent, Knob, Hover;
    public Theme():this(WindowsIsDark()){}
    static bool WindowsIsDark(){
        object light=Registry.GetValue(Themes+@"Themes\Personalize","AppsUseLightTheme",1);
        return light is int && (int)light==0;
    }
    const string Themes=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\";
    public Theme(bool dark){
        Dark=dark;
        Back=Dark?Color.FromArgb(36,36,36):Color.FromArgb(243,243,243);
        Card=Dark?Color.FromArgb(45,45,45):Color.FromArgb(251,251,251);
        Hover=Dark?Color.FromArgb(58,58,58):Color.FromArgb(234,234,234);
        Line=Dark?Color.FromArgb(62,62,62):Color.FromArgb(222,222,222);
        Text=Dark?Color.White:Color.FromArgb(26,26,26);
        Dim=Dark?Color.FromArgb(190,190,190):Color.FromArgb(92,92,92);
        Knob=Dark?Color.FromArgb(20,20,20):Color.White;
        Accent=Dark?Color.FromArgb(76,194,255):Color.FromArgb(0,95,184);
        // Eight colors from lightest to darkest, four bytes each. Windows uses the second on dark and the fifth on light.
        var palette=Registry.GetValue(Themes+@"Explorer\Accent","AccentPalette",null) as byte[];
        int at=Dark?4:16;
        if(palette!=null && palette.Length>=at+3)Accent=Color.FromArgb(palette[at],palette[at+1],palette[at+2]);
    }
}

// A check box drawn as a Windows 11 switch, so the keyboard and screen readers work as usual.
internal sealed class Switch : CheckBox {
    readonly Theme theme; readonly float s;
    public Switch(Theme theme,float s){
        this.theme=theme; this.s=s;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        AutoSize=false; Size=new Size((int)(46*s),(int)(26*s)); Cursor=Cursors.Hand;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(theme.Back);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float w=40*s, h=20*s, x=(Width-w)/2, y=(Height-h)/2, k=(Checked?12:10)*s;
        using(var pill=Pill(x,y,w,h)){
            if(Checked)using(var b=new SolidBrush(theme.Accent))g.FillPath(b,pill);
            else using(var p=new Pen(theme.Dim,s))g.DrawPath(p,pill);
        }
        float cx=Checked ? x+w-h/2 : x+h/2;
        using(var b=new SolidBrush(Checked?theme.Knob:theme.Dim))g.FillEllipse(b,cx-k/2,y+h/2-k/2,k,k);
        if(Focused && ShowFocusCues)using(var p=new Pen(theme.Text,1.5f*s))using(var ring=Pill(1*s,1*s,Width-2*s-1,Height-2*s-1))g.DrawPath(p,ring);
    }
    public static GraphicsPath Pill(float x,float y,float w,float h){
        var p=new GraphicsPath();
        p.AddArc(x,y,h,h,90,180); p.AddArc(x+w-h,y,h,h,270,180); p.CloseFigure();
        return p;
    }
}

// A button that opens a menu.
internal sealed class Picker : Button {
    readonly Theme theme; readonly float s; bool over;
    public Picker(Theme theme,float s){
        this.theme=theme; this.s=s; Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnMouseEnter(EventArgs e){over=true; Invalidate(); base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){over=false; Invalidate(); base.OnMouseLeave(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(theme.Back);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float r=8*s, w=Width-1, h=Height-1;
        using(var p=new GraphicsPath()){
            p.AddArc(0,0,r,r,180,90); p.AddArc(w-r,0,r,r,270,90); p.AddArc(w-r,h-r,r,r,0,90); p.AddArc(0,h-r,r,r,90,90); p.CloseFigure();
            using(var b=new SolidBrush(over?theme.Hover:theme.Card))g.FillPath(b,p);
            using(var pen=new Pen(Focused && ShowFocusCues?theme.Text:theme.Line,s))g.DrawPath(pen,p);
        }
        TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(10*s),0,Width-(int)(32*s),Height),theme.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
        float cx=Width-16*s, cy=Height/2f;
        using(var pen=new Pen(theme.Dim,1.4f*s))g.DrawLines(pen,new PointF[]{new PointF(cx-4*s,cy-2*s),new PointF(cx,cy+2*s),new PointF(cx+4*s,cy-2*s)});
    }
}

internal sealed class MenuColors : ProfessionalColorTable {
    readonly Theme t;
    public MenuColors(Theme t){this.t=t; UseSystemColors=false;}
    public override Color ToolStripDropDownBackground {get{return t.Card;}}
    public override Color ImageMarginGradientBegin {get{return t.Card;}}
    public override Color ImageMarginGradientMiddle {get{return t.Card;}}
    public override Color ImageMarginGradientEnd {get{return t.Card;}}
    public override Color MenuBorder {get{return t.Line;}}
    public override Color MenuItemBorder {get{return t.Hover;}}
    public override Color MenuItemSelected {get{return t.Hover;}}
    public override Color CheckBackground {get{return t.Dark?Color.FromArgb(110,150,190):Color.FromArgb(190,215,240);}}
    public override Color CheckSelectedBackground {get{return CheckBackground;}}
    public override Color ButtonSelectedBorder {get{return t.Line;}}
    public override Color SeparatorDark {get{return t.Line;}}
    public override Color SeparatorLight {get{return t.Card;}}
    public static void Apply(ToolStripDropDown menu,Theme t){
        menu.Renderer=new ToolStripProfessionalRenderer(new MenuColors(t)){RoundedEdges=false};
        foreach(ToolStripItem i in menu.Items)i.ForeColor=t.Text;
    }
}

// The window above the tray icon. Built when opened and thrown away when closed, so it costs nothing in between.
internal sealed class Panel : Form {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w,int what,ref int value,int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    readonly IList<Module> modules;
    public readonly Point At; // Where the mouse was, so the panel can be opened again in the same place.
    readonly Theme theme;
    readonly float s;
    readonly Font title, name, small;
    readonly List<Switch> switches=new List<Switch>();
    readonly Timer refresh=new Timer{Interval=500};
    readonly int top, row, pad;
    ContextMenuStrip menu;
    string shown="";
    public Panel(IList<Module> modules,Func<Module> chosen,Action<Module> choose,Action<string> warn,Action<Candidate> add,Action<AddedApp> remove,Theme theme,Point at){
        this.modules=modules; this.theme=theme;
        At=at;
        uint dx,dy;
        s=GetDpiForMonitor(MonitorFromPoint(at,2),0,out dx,out dy)==0 ? dx/96f : 1f;
        string family="Segoe UI Variable Text";
        using(var probe=new Font(family,10f))if(probe.Name!=family)family="Segoe UI";
        title=new Font(family,15*s,FontStyle.Bold,GraphicsUnit.Pixel);
        name=new Font(family,14*s,FontStyle.Regular,GraphicsUnit.Pixel);
        small=new Font(family,12*s,FontStyle.Regular,GraphicsUnit.Pixel);
        pad=S(20); top=S(64); row=S(60);
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false; TopMost=true; KeyPreview=true; DoubleBuffered=true;
        BackColor=theme.Back; Text="Idle Tray";
        ClientSize=new Size(S(380),top+row*modules.Count+S(66));
        for(int i=0;i<modules.Count;i++){
            var m=modules[i];
            var sw=new Switch(theme,s){Checked=m.Enabled,AccessibleName=m.Name,TabIndex=i};
            sw.Location=new Point(Width-pad-sw.Width+S(3),top+i*row+(row-sw.Height)/2);
            sw.CheckedChanged+=delegate {if(!m.SetEnabled(sw.Checked))warn(m.Name);};
            switches.Add(sw);
            Controls.Add(sw);
        }
        var picker=new Picker(theme,s){Font=small,Text=chosen().Name,Size=new Size(S(150),S(32)),TabIndex=modules.Count};
        picker.AccessibleName="Tray icon shows "+picker.Text;
        picker.Location=new Point(Width-pad-picker.Width,Height-S(49));
        picker.Click+=delegate {
            NewMenu();
            foreach(var m in modules){
                var pick=m;
                var item=new ToolStripMenuItem(m.Name){Checked=m==chosen()};
                item.Click+=delegate {choose(pick); picker.Text=pick.Name; picker.AccessibleName="Tray icon shows "+pick.Name;};
                menu.Items.Add(item);
            }
            MenuColors.Apply(menu,theme);
            menu.Show(picker,new Point(0,-S(4)),ToolStripDropDownDirection.AboveRight);
        };
        Controls.Add(picker);
        var adder=new Picker(theme,s){Font=small,Text="Add an app",AccessibleName="Add or remove an app",Size=new Size(S(112),S(32)),TabIndex=modules.Count+1};
        adder.Location=new Point(Width-pad-adder.Width,S(16));
        adder.Click+=delegate {
            NewMenu();
            FillAdder(add,remove);
            MenuColors.Apply(menu,theme);
            menu.Show(adder,new Point(adder.Width,adder.Height+S(4)),ToolStripDropDownDirection.BelowLeft);
        };
        Controls.Add(adder);
        var area=Screen.FromPoint(at).WorkingArea;
        int x=Math.Max(area.Left+S(12),Math.Min(at.X-Width/2,area.Right-Width-S(12)));
        Location=new Point(x,area.Bottom-Height-S(12));
        refresh.Tick+=delegate {Changed();};
        refresh.Start();
    }
    void NewMenu(){
        if(menu!=null)menu.Dispose();
        menu=new ContextMenuStrip{Font=small,ImageScalingSize=new Size(S(16),S(16))};
    }
    void FillAdder(Action<Candidate> add,Action<AddedApp> remove){
        var added=new List<AddedApp>();
        var taken=new List<string>();
        foreach(var m in modules){taken.Add(m.Exe); var a=m as AddedApp; if(a!=null)added.Add(a);}
        if(added.Count>=AddedApp.Most)menu.Items.Add(new ToolStripMenuItem("Remove one to add another"){Enabled=false});
        else {
            var found=Candidate.Find(taken);
            if(found.Count==0)menu.Items.Add(new ToolStripMenuItem("No other large apps are running"){Enabled=false});
            foreach(var c in found){
                var pick=c;
                var item=new ToolStripMenuItem(c.Name.Replace("&","&&"),Icons.ForApp(c.Path,S(16))){ShortcutKeyDisplayString=(c.Bytes>>20)+" MB"};
                item.Click+=delegate {add(pick);};
                menu.Items.Add(item);
            }
        }
        if(added.Count>0)menu.Items.Add(new ToolStripSeparator());
        foreach(var a in added){
            var pick=a;
            var item=new ToolStripMenuItem("Remove "+a.Name.Replace("&","&&"));
            item.Click+=delegate {remove(pick);};
            menu.Items.Add(item);
        }
    }
    string Savings(){
        long saved=0;
        foreach(var m in modules)saved+=m.Saved;
        long mb=Compressed.Shared.Net(saved)>>20;
        if(mb<10)return "Nothing to save right now";
        return "Saving about "+(mb<1000 ? (mb/10*10)+" MB" : (mb/1024.0).ToString("0.0")+" GB")+" of RAM";
    }
    int S(int v){return (int)Math.Round(v*s);}
    void Changed(){
        string now=Savings();
        foreach(var m in modules)now+=m.Status.Text+"|"+m.Status.Light+"|"+m.AppPath+"\n";
        if(now==shown)return;
        shown=now;
        Invalidate();
    }
    protected override CreateParams CreateParams {get{var p=base.CreateParams; p.ExStyle|=0x80; p.ClassStyle|=0x20000; return p;}} // Tool window with a shadow.
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        int round=2, dark=theme.Dark?1:0;
        DwmSetWindowAttribute(Handle,33,ref round,4);
        DwmSetWindowAttribute(Handle,20,ref dark,4);
    }
    protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e); Close();}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close(); base.OnKeyDown(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        const TextFormatFlags one=TextFormatFlags.Left|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
        var logo=Icons.ForApp(Application.ExecutablePath,S(24));
        if(logo!=null)g.DrawImage(logo,pad+S(2),S(20),S(24),S(24)); // Centered above the apps' icons.
        TextRenderer.DrawText(g,"Idle Tray",title,new Rectangle(pad+S(42),S(11),S(170),S(24)),theme.Text,one);
        TextRenderer.DrawText(g,Savings(),small,new Rectangle(pad+S(42),S(34),Width-2*pad-S(42)-S(118),S(18)),theme.Dim,one);
        int icon=S(28), left=pad+icon+S(14), right=switches[0].Left-S(10);
        for(int i=0;i<modules.Count;i++){
            var m=modules[i];
            int y=top+i*row;
            var image=Icons.ForApp(m.AppPath,icon);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(image!=null)g.DrawImage(image,pad,y+(row-icon)/2,icon,icon);
            else using(var b=new SolidBrush(theme.Line))g.FillEllipse(b,pad,y+(row-icon)/2,icon,icon);
            TextRenderer.DrawText(g,m.Name,name,new Rectangle(left,y+S(8),right-left,S(22)),theme.Text,one);
            var status=m.Status;
            using(var b=new SolidBrush(Icons.ColorOf(status.Light)))g.FillEllipse(b,left,y+S(37),S(8),S(8));
            TextRenderer.DrawText(g,status.Text,small,new Rectangle(left+S(14),y+S(31),right-left-S(14),S(20)),theme.Dim,one);
        }
        int line=Height-S(65);
        using(var p=new Pen(theme.Line))g.DrawLine(p,0,line,Width,line);
        TextRenderer.DrawText(g,"Tray icon shows",name,new Rectangle(pad,line,Width/2-pad,S(65)),theme.Text,one);
    }
    protected override void Dispose(bool disposing){
        if(disposing){refresh.Dispose(); if(menu!=null)menu.Dispose(); title.Dispose(); name.Dispose(); small.Dispose();}
        base.Dispose(disposing);
    }
}
