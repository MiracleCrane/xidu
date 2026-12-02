using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace LensReader {
    internal static class LiveBackdrop {
        [StructLayout(LayoutKind.Sequential)] struct Bounds {
            internal int left,top,right,bottom;
            internal Rectangle Rectangle { get {return Rectangle.FromLTRB(left,top,right,bottom);} }
        }
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
        [DllImport("dwmapi",EntryPoint="DwmGetWindowAttribute")] static extern int GetFrameBounds(IntPtr hwnd,int attribute,out Bounds value,int size);
        [DllImport("user32")] static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);

        // The visible reader stays in place. Render the exposed portions of the windows
        // below it in z-order, using each target's window origin (including invisible borders).
        internal static Backdrop Read(IntPtr reader,Rectangle area,float scale,Backdrop previous) {
            var missing=new List<Rectangle>{area};
            var visited=new HashSet<IntPtr>();
            Bitmap composite=null;
            try {
                for(var h=GetWindow(reader,2);h!=IntPtr.Zero && missing.Count>0;h=GetWindow(h,2)) {
                    if(!visited.Add(h)) return null;
                    Bounds bounds,frame;int cloaked;
                    if(!IsWindowVisible(h)||IsIconic(h)||!GetWindowRect(h,out bounds)) continue;
                    var window=bounds.Rectangle;
                    if(!window.IntersectsWith(area)) continue;
                    if(DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0) continue;
                    var coverage=window;
                    if(GetFrameBounds(h,9,out frame,16)==0 && !frame.Rectangle.IsEmpty)
                        coverage=Rectangle.Intersect(window,frame.Rectangle);
                    if(!missing.Exists(gap=>gap.IntersectsWith(coverage)))continue;
                    uint affinity;
                    if(IsHungAppWindow(h)||(GetWindowDisplayAffinity(h,out affinity)&&affinity!=0) ||
                        (long)window.Width*window.Height>48000000) return null;

                    // Chromium paints at the window origin and can ignore a translated DC.
                    // Render once at native size; crop in physical pixels afterwards.
                    using(var image=new Bitmap(window.Width,window.Height,PixelFormat.Format32bppRgb)) {
                        if(!RenderWindow(h,image))return null;
                        var remaining=new List<Rectangle>();
                        foreach(var gap in missing) {
                            var part=Rectangle.Intersect(gap,coverage);
                            if(part.Width<=0||part.Height<=0) {remaining.Add(gap);continue;}
                            var source=new Rectangle(part.Left-window.Left,part.Top-window.Top,part.Width,part.Height);
                            if(part==area)return Backdrop.Estimate(image,scale,previous,source);
                            if(composite==null)composite=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
                            var destination=new Rectangle(part.Left-area.Left,part.Top-area.Top,part.Width,part.Height);
                            using(var g=Graphics.FromImage(composite))g.DrawImage(image,destination,source,GraphicsUnit.Pixel);
                            if(gap.Top<part.Top)remaining.Add(Rectangle.FromLTRB(gap.Left,gap.Top,gap.Right,part.Top));
                            if(part.Bottom<gap.Bottom)remaining.Add(Rectangle.FromLTRB(gap.Left,part.Bottom,gap.Right,gap.Bottom));
                            if(gap.Left<part.Left)remaining.Add(Rectangle.FromLTRB(gap.Left,part.Top,part.Left,part.Bottom));
                            if(part.Right<gap.Right)remaining.Add(Rectangle.FromLTRB(part.Right,part.Top,gap.Right,part.Bottom));
                        }
                        missing=remaining;
                    }
                    if(missing.Count>32)return null;
                }
                return missing.Count==0 && composite!=null?Backdrop.Estimate(composite,scale,previous):null;
            }finally{if(composite!=null)composite.Dispose();}
        }
        static bool RenderWindow(IntPtr hwnd,Bitmap target) {
            // Some applications return success without painting anything. Distinct
            // sentinel pixels distinguish that case from a genuine single-colour surface.
            target.SetPixel(0,0,Color.Magenta);
            int lastX=target.Width-1,lastY=target.Height-1;
            target.SetPixel(lastX,lastY,Color.Lime);
            using(var graphics=Graphics.FromImage(target)) {
                var dc=graphics.GetHdc();
                try {
                    if(!PrintWindow(hwnd,dc,2))return false;
                } finally {graphics.ReleaseHdc(dc);}
            }
            return target.GetPixel(lastX,lastY).ToArgb()!=Color.Lime.ToArgb() ||
                ((lastX!=0 || lastY!=0) && target.GetPixel(0,0).ToArgb()!=Color.Magenta.ToArgb());
        }
    }
}
