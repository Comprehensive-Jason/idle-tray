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
        BackColor=theme.Back; // Row changes it to match itself.
        this.theme=theme; this.s=s;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        AutoSize=false; Size=new Size((int)(46*s),(int)(26*s)); Cursor=Cursors.Hand;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(BackColor);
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
        this.theme=theme; this.s=s; Cursor=Cursors.Hand; BackColor=theme.Back; // Row changes it to match itself.
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnMouseEnter(EventArgs e){over=true; Invalidate(); base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){over=false; Invalidate(); base.OnMouseLeave(e);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var p=Card(0,0,Width-1,Height-1,8*s)){
            using(var b=new SolidBrush(over?theme.Hover:theme.Card))g.FillPath(b,p);
            using(var pen=new Pen(Focused && ShowFocusCues?theme.Text:theme.Line,s))g.DrawPath(pen,p);
        }
        TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(10*s),0,Width-(int)(32*s),Height),theme.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
        float cx=Width-16*s, cy=Height/2f;
        using(var pen=new Pen(theme.Dim,1.4f*s))g.DrawLines(pen,new PointF[]{new PointF(cx-4*s,cy-2*s),new PointF(cx,cy+2*s),new PointF(cx+4*s,cy-2*s)});
    }
    public static GraphicsPath Card(float x,float y,float w,float h,float r){
        var p=new GraphicsPath();
        p.AddArc(x,y,r,r,180,90); p.AddArc(x+w-r,y,r,r,270,90); p.AddArc(x+w-r,y+h-r,r,r,0,90); p.AddArc(x,y+h-r,r,r,90,90); p.CloseFigure();
        return p;
    }
}

// One app, or Idle Tray itself at the top: its icon, name, and status. Clicking it puts that app in the tray icon, so it is a radio button drawn as a row.
internal sealed class Row : RadioButton {
    readonly Module module; readonly Theme theme; readonly float s; readonly Font small; readonly Control aside; // The switch or button on its right.
    bool over; string shown;
    public Row(Module module,Theme theme,float s,Font name,Font small,Control aside){
        this.module=module; this.theme=theme; this.s=s; this.small=small; this.aside=aside;
        Font=name; AutoSize=false; Cursor=Cursors.Hand; AccessibleName="Show "+module.Name+" in the tray icon";
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    int S(int v){return (int)Math.Round(v*s);}
    // Only draws again when something it shows is different.
    public void Changed(){
        var status=module.Status;
        string now=status.Text+"|"+status.Light+"|"+module.AppPath;
        if(now!=shown){shown=now; Invalidate();}
    }
    protected override void OnMouseEnter(EventArgs e){over=true; Invalidate(); base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){over=false; Invalidate(); base.OnMouseLeave(e);}
    protected override void OnCheckedChanged(EventArgs e){Invalidate(); base.OnCheckedChanged(e);}
    protected override void OnPaint(PaintEventArgs e){
        const TextFormatFlags one=TextFormatFlags.Left|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
        var g=e.Graphics;
        g.Clear(theme.Back);
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var back=over?theme.Hover:Checked?theme.Card:theme.Back;
        if(aside.BackColor!=back)aside.BackColor=back;
        bool ring=Focused && ShowFocusCues;
        using(var p=Picker.Card(S(8),S(2),Width-2*S(8),Height-2*S(2),8*s)){
            using(var b=new SolidBrush(back))g.FillPath(b,p);
            if(Checked || ring)using(var pen=new Pen(ring?theme.Text:theme.Line,s))g.DrawPath(pen,p);
        }
        int pad=S(20), icon=S(28), left=pad+icon+S(14), right=aside.Left-S(10);
        if(Checked)using(var b=new SolidBrush(theme.Accent))using(var bar=Picker.Card(S(9),Height/2-S(9),S(3),S(18),3*s))g.FillPath(b,bar);
        var image=Icons.ForApp(module.AppPath,icon);
        if(image!=null)g.DrawImage(image,pad,(Height-icon)/2,icon,icon);
        else using(var b=new SolidBrush(theme.Line))g.FillEllipse(b,pad,(Height-icon)/2,icon,icon);
        int end=right;
        if(Checked || over){
            string tag=Checked?"In tray icon":"Show in tray icon";
            int wide=TextRenderer.MeasureText(g,tag,small,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width+S(2);
            TextRenderer.DrawText(g,tag,small,new Rectangle(right-wide,S(8),wide,S(22)),Checked?theme.Accent:theme.Dim,one);
            end=right-wide-S(8);
        }
        TextRenderer.DrawText(g,module.Name,Font,new Rectangle(left,S(8),end-left,S(22)),theme.Text,one);
        var status=module.Status;
        using(var b=new SolidBrush(Icons.ColorOf(status.Light)))g.FillEllipse(b,left,S(37),S(8),S(8));
        TextRenderer.DrawText(g,status.Text,small,new Rectangle(left+S(14),S(31),right-left-S(14),S(20)),theme.Dim,one);
    }
}

// Holds the rows, and scrolls when there are more than fit.
internal sealed class RowList : ScrollableControl {
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr w,string app,string ids);
    readonly bool dark;
    public RowList(Theme theme){dark=theme.Dark; BackColor=theme.Back; DoubleBuffered=true; TabStop=false;} // Tab goes straight to the rows.
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        SetWindowTheme(Handle,dark?"DarkMode_Explorer":"Explorer",null); // For the scroll bar.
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
    readonly Overview overview;
    public readonly Point At; // Where the mouse was, so the panel can be opened again in the same place.
    readonly Theme theme;
    readonly float s;
    readonly Font title, name, small;
    readonly List<Row> rows=new List<Row>();
    readonly Row header;
    public readonly RowList List;
    readonly Timer refresh=new Timer{Interval=500};
    ContextMenuStrip menu;
    readonly ContextMenuStrip rowMenu=new ContextMenuStrip(); // For the apps the user added.
    public Panel(IList<Module> modules,Overview overview,Func<Module> chosen,Action<Module> choose,Action<string> warn,Action<Candidate> add,Action<AddedApp> remove,Theme theme,Point at,Rectangle area){
        this.modules=modules; this.overview=overview; this.theme=theme;
        At=at;
        uint dx,dy;
        s=GetDpiForMonitor(MonitorFromPoint(at,2),0,out dx,out dy)==0 ? dx/96f : 1f;
        string family="Segoe UI Variable Text";
        using(var probe=new Font(family,10f))if(probe.Name!=family)family="Segoe UI";
        title=new Font(family,15*s,FontStyle.Bold,GraphicsUnit.Pixel);
        name=new Font(family,14*s,FontStyle.Regular,GraphicsUnit.Pixel);
        small=new Font(family,12*s,FontStyle.Regular,GraphicsUnit.Pixel);
        int top=S(68), row=S(60), below=S(6); // With the 2 inside each row, 8 above and below, as at the sides.
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false; TopMost=true; KeyPreview=true; DoubleBuffered=true;
        BackColor=theme.Back; Text="Idle Tray";
        // At most about 60% of the screen's height. Half a row at the bottom shows that there is more to scroll to.
        int most=Math.Max(2,(int)((area.Height*0.6-top-below)/row-0.5));
        bool scrolls=modules.Count>most;
        int firstAdded=0, gap=S(13);
        while(firstAdded<modules.Count && !(modules[firstAdded] is AddedApp))firstAdded++;
        bool split=firstAdded>0 && firstAdded<modules.Count; // A line between the built-in apps and the added ones.
        List=new RowList(theme){Location=new Point(0,top),Size=new Size(S(380),scrolls?most*row+row/2:row*modules.Count+(split?gap:0)),TabIndex=2};
        ClientSize=new Size(S(380),top+List.Height+below);
        int wide=List.Width-(scrolls?SystemInformation.VerticalScrollBarWidth:0);
        rowMenu.Font=small;
        rowMenu.Opening+=(o,e)=>{
            while(rowMenu.Items.Count>0)rowMenu.Items[0].Dispose();
            int index=rows.IndexOf(rowMenu.SourceControl as Row);
            var app=index<0 ? null : modules[index] as AddedApp;
            if(app==null){e.Cancel=true; return;}
            var item=new ToolStripMenuItem("Remove "+app.Name.Replace("&","&&")+" from the list");
            item.Click+=delegate {remove(app);};
            rowMenu.Items.Add(item);
            MenuColors.Apply(rowMenu,theme);
            e.Cancel=false;
        };
        for(int i=0;i<modules.Count;i++){
            var m=modules[i];
            if(split && i==firstAdded)List.Controls.Add(new Control{BackColor=theme.Line,TabStop=false,AccessibleRole=AccessibleRole.Separator,Bounds=new Rectangle(S(20),i*row+gap/2,wide-2*S(20),Math.Max(1,S(1)))});
            var sw=new Switch(theme,s){Checked=m.Enabled,AccessibleName=m.Name+" on or off"};
            sw.Location=new Point(wide-(scrolls?S(14):S(17))-sw.Width,(row-sw.Height)/2);
            sw.CheckedChanged+=delegate {if(!m.SetEnabled(sw.Checked))warn(m.Name);};
            var r=new Row(m,theme,s,name,small,sw){Checked=m==chosen(),Bounds=new Rectangle(0,i*row+(split && i>=firstAdded?gap:0),wide,row),TabIndex=i};
            if(m is AddedApp)r.ContextMenuStrip=rowMenu;
            r.Controls.Add(sw);
            r.CheckedChanged+=delegate {if(r.Checked){header.Checked=false; header.TabStop=true; choose(m);}};
            List.Controls.Add(r);
            rows.Add(r);
        }
        List.AutoScroll=true;
        Controls.Add(List);
        var adder=new Picker(theme,s){Font=small,Text="Add an app",AccessibleName="Add an app",Size=new Size(S(104),S(32)),TabIndex=0};
        adder.Location=new Point(Width-S(20)-adder.Width,S(20));
        adder.Click+=delegate {
            NewMenu();
            FillAdder(add);
            MenuColors.Apply(menu,theme);
            menu.Show(adder,new Point(adder.Width,adder.Height+S(4)),ToolStripDropDownDirection.BelowLeft);
        };
        Controls.Add(adder);
        // Not in the list, so it stays in view, and so the two sides have to untick each other. The button sits on top of it
        // instead of inside it: it gets the focus when the panel opens, and a radio button ticks itself when something inside it does.
        overview.Update();
        header=new Row(overview,theme,s,title,small,adder){Checked=chosen()==overview,Bounds=new Rectangle(0,S(6),Width,row),TabIndex=1};
        header.CheckedChanged+=delegate {
            if(!header.Checked)return;
            foreach(var r in rows)r.Checked=false;
            rows[0].TabStop=true; // Otherwise Tab would skip a list with nothing ticked.
            choose(overview);
        };
        Controls.Add(header);
        header.TabStop=true;
        if(header.Checked)rows[0].TabStop=true;
        int x=Math.Max(area.Left+S(12),Math.Min(at.X-Width/2,area.Right-Width-S(12)));
        Location=new Point(x,area.Bottom-Height-S(12));
        refresh.Tick+=delegate {Changed();};
        refresh.Start();
    }
    void NewMenu(){
        if(menu!=null)menu.Dispose();
        menu=new ContextMenuStrip{Font=small,ImageScalingSize=new Size(S(16),S(16))};
    }
    void FillAdder(Action<Candidate> add){
        var taken=new List<string>();
        foreach(var m in modules)taken.Add(m.Exe);
        var found=Candidate.Find(taken);
        if(found.Count==0)menu.Items.Add(new ToolStripMenuItem("No other large apps are running"){Enabled=false});
        foreach(var c in found){
            var pick=c;
            var item=new ToolStripMenuItem(c.Name.Replace("&","&&"),Icons.ForApp(c.Path,S(16))){ShortcutKeyDisplayString=(c.Bytes>>20)+" MB"};
            item.Click+=delegate {add(pick);};
            menu.Items.Add(item);
        }
    }
    int S(int v){return (int)Math.Round(v*s);}
    void Changed(){
        foreach(var r in rows)r.Changed();
        overview.Update();
        header.Changed();
    }
    // Scrolls to an app.
    public void Reveal(Module m){List.ScrollControlIntoView(rows[modules.IndexOf(m)]);}
    protected override CreateParams CreateParams {get{var p=base.CreateParams; p.ExStyle|=0x80; p.ClassStyle|=0x20000; return p;}} // Tool window with a shadow.
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        int round=2, dark=theme.Dark?1:0;
        DwmSetWindowAttribute(Handle,33,ref round,4);
        DwmSetWindowAttribute(Handle,20,ref dark,4);
    }
    protected override void OnDeactivate(EventArgs e){base.OnDeactivate(e); Close();}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close(); base.OnKeyDown(e);}
    protected override void Dispose(bool disposing){
        if(disposing){refresh.Dispose(); rowMenu.Dispose(); if(menu!=null)menu.Dispose(); title.Dispose(); name.Dispose(); small.Dispose();}
        base.Dispose(disposing);
    }
}
