using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Answers one question: can the user see any window of these processes right now?
// Closed, minimized, on another virtual desktop, or fully covered by other windows all count as "no".
internal static class ScreenView {
    delegate bool Visit(IntPtr window,IntPtr data);
    [StructLayout(LayoutKind.Sequential)] struct Edges {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int what,out Edges value,int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int what,out int value,int size);

    public struct Pane {
        public Rectangle Area;
        public bool Ours, Active;
        public bool Solid;   // Certainly hides what is behind it.
    }
    const double Sliver=0.03; // A window with less than this share showing (an edge, a rounded corner) counts as covered.

    const int Speck=20; // Some apps keep a tiny helper window open all the time.

    public static bool Shows(ICollection<int> pids){
        var panes=new List<Pane>();
        IntPtr active=GetForegroundWindow();
        bool any=false;
        EnumWindows((w,data)=>{ // Front to back.
            if(!IsWindowVisible(w) || IsIconic(w))return true;
            int cloaked; // Set for windows on other virtual desktops and for suspended Store apps.
            if(DwmGetWindowAttribute(w,14,out cloaked,4)==0 && cloaked!=0)return true;
            Edges e;
            if(DwmGetWindowAttribute(w,9,out e,16)!=0)return true;
            int pid; GetWindowThreadProcessId(w,out pid);
            long style=GetWindowLongPtr(w,-16).ToInt64(), extra=GetWindowLongPtr(w,-20).ToInt64();
            var p=new Pane{Area=Rectangle.FromLTRB(e.Left,e.Top,e.Right,e.Bottom),Ours=pids.Contains(pid),Active=w==active};
            // Only an ordinary titled window counts as cover: overlays can be see-through while claiming the whole screen.
            p.Solid=(style & 0xC00000)==0xC00000 && (extra & (0x80000|0x20))==0;
            any|=p.Ours;
            panes.Add(p);
            return true;
        },IntPtr.Zero);
        if(!any)return false;
        var screens=new List<Rectangle>();
        foreach(var s in Screen.AllScreens)screens.Add(s.Bounds);
        return AnyShowing(panes,screens);
    }
    public static bool AnyShowing(List<Pane> frontToBack,List<Rectangle> screens){
        var cover=new List<Rectangle>();
        foreach(var p in frontToBack){
            if(p.Area.Width<=0 || p.Area.Height<=0)continue;
            if(p.Ours && (p.Area.Width>Speck || p.Area.Height>Speck)){
                if(p.Active)return true;
                var left=new List<Rectangle>();
                foreach(var s in screens){var part=Rectangle.Intersect(s,p.Area); if(part.Width>0 && part.Height>0)left.Add(part);}
                foreach(var c in cover)left=Minus(left,c);
                double seen=0;
                foreach(var r in left)seen+=(double)r.Width*r.Height;
                if(seen>Sliver*p.Area.Width*p.Area.Height)return true;
            }
            if(p.Solid)cover.Add(p.Area);
        }
        return false;
    }
    // What is left of some rectangles once another is laid on top: up to four strips each.
    static List<Rectangle> Minus(List<Rectangle> from,Rectangle c){
        var rest=new List<Rectangle>();
        foreach(var r in from){
            var hit=Rectangle.Intersect(r,c);
            if(hit.Width<=0 || hit.Height<=0){rest.Add(r); continue;}
            if(hit.Top>r.Top)rest.Add(Rectangle.FromLTRB(r.Left,r.Top,r.Right,hit.Top));
            if(hit.Bottom<r.Bottom)rest.Add(Rectangle.FromLTRB(r.Left,hit.Bottom,r.Right,r.Bottom));
            if(hit.Left>r.Left)rest.Add(Rectangle.FromLTRB(r.Left,hit.Top,hit.Left,hit.Bottom));
            if(hit.Right<r.Right)rest.Add(Rectangle.FromLTRB(hit.Right,hit.Top,r.Right,hit.Bottom));
        }
        return rest;
    }
}
