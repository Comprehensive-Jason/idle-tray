using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

// Pictures: each app's own icon (read from its exe, so no logos ship with this program), and the tray badge.
internal static class Icons {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint PrivateExtractIconsW(string file,int index,int cx,int cy,IntPtr[] icons,uint[] ids,uint count,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    public static Color ColorOf(Light light){
        switch(light){
            case Light.Awake: return Color.FromArgb(52,211,153);
            case Light.Waiting: return Color.FromArgb(251,191,36);
            case Light.Saving: return Color.FromArgb(96,165,250);
            case Light.Problem: return Color.FromArgb(248,113,113);
            default: return Color.FromArgb(156,163,175);
        }
    }
    static readonly Dictionary<string,Bitmap> cache=new Dictionary<string,Bitmap>();
    // The app's icon at the size asked for, or null when the app has not been seen yet.
    public static Bitmap ForApp(string exe,int size){
        if(exe==null)return null;
        string key=size+"|"+exe;
        Bitmap found;
        if(cache.TryGetValue(key,out found))return found;
        var h=new IntPtr[1];
        uint n=PrivateExtractIconsW(exe,0,size,size,h,new uint[1],1,0);
        if(n==1 && h[0]!=IntPtr.Zero){
            using(var icon=Icon.FromHandle(h[0]))found=icon.ToBitmap();
            DestroyIcon(h[0]);
            cache[key]=found;
        }
        return found;
    }
    static Bitmap SuperwhisperMask(string exe){
        if(exe==null)return null;
        string p=Path.Combine(Path.GetDirectoryName(exe),"icons","tray-icons","Ready.png");
        try {using(var img=Image.FromFile(p))return new Bitmap(img);} catch(Exception){return null;}
    }
    // Superwhisper's plain logo is drawn in the state's color. Other apps keep their own icon and get a colored corner dot.
    // Both show pause bars while the app is paused or trimmed. An app not seen yet borrows Idle Tray's logo.
    // Idle Tray's own choice is the plain logo, at the taskbar's size so the face stays sharp, with a red dot if an app has a problem.
    public static Icon Badge(Module m,out IntPtr handle){
        var status=m.Status;
        bool plain=m is Overview && status.Light!=Light.Problem;
        int sz=plain ? System.Windows.Forms.SystemInformation.SmallIconSize.Width : 32;
        if(plain){
            var logo=ForApp(m.AppPath,sz);
            if(logo!=null){handle=logo.GetHicon(); return Icon.FromHandle(handle);}
        }
        var fill=ColorOf(status.Light);
        bool dim=status.Light==Light.Off || status.Light==Light.Absent;
        using(var bmp=new Bitmap(sz,sz,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            bool tinted=false;
            using(var mask=m is WhisperModule ? SuperwhisperMask(m.AppPath) : null){
                var app=mask==null ? ForApp(m.AppPath,sz) ?? ForApp(System.Windows.Forms.Application.ExecutablePath,sz) : null;
                if(mask!=null){
                    tinted=true;
                    Draw(g,mask,new ColorMatrix(new float[][]{
                        new float[]{0,0,0,0,0}, new float[]{0,0,0,0,0}, new float[]{0,0,0,0,0}, new float[]{0,0,0,1,0},
                        new float[]{fill.R/255f,fill.G/255f,fill.B/255f,0,1}}));
                } else if(app!=null) {
                    float r=0.30f, gr=0.59f, b=0.11f; // Gray and fainter while off.
                    Draw(g,app,dim ? new ColorMatrix(new float[][]{
                        new float[]{r,r,r,0,0}, new float[]{gr,gr,gr,0,0}, new float[]{b,b,b,0,0}, new float[]{0,0,0,0.6f,0}, new float[]{0,0,0,0,1}}) : new ColorMatrix());
                }
            }
            if(status.Light==Light.Saving){
                using(var bg=new SolidBrush(Color.FromArgb(235,15,23,42)))g.FillEllipse(bg,15,15,16,16);
                using(var ring=new Pen(Color.FromArgb(240,255,255,255),1.5f))g.DrawEllipse(ring,16,16,14,14);
                using(var w=new SolidBrush(Color.White)){g.FillRectangle(w,20,19,2,8); g.FillRectangle(w,24,19,2,8);}
            } else if(!tinted){
                using(var bg=new SolidBrush(Color.FromArgb(235,15,23,42)))g.FillEllipse(bg,17,17,14,14);
                using(var dot=new SolidBrush(fill))g.FillEllipse(dot,19,19,10,10);
            }
            handle=bmp.GetHicon();
            return Icon.FromHandle(handle);
        }
    }
    static void Draw(Graphics g,Bitmap image,ColorMatrix matrix){
        using(var ia=new ImageAttributes()){
            ia.SetColorMatrix(matrix);
            g.DrawImage(image,new Rectangle(1,1,30,30),0,0,image.Width,image.Height,GraphicsUnit.Pixel,ia);
        }
    }
    public static void Release(Icon icon,IntPtr handle){if(icon!=null){icon.Dispose(); DestroyIcon(handle);}}
}
