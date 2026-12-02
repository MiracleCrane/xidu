using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace LensReader {
    internal static class Native {
        [StructLayout(LayoutKind.Sequential)] internal struct Device {
            internal ushort page, usage;
            internal uint flags;
            internal IntPtr target;
        }
        [DllImport("user32",SetLastError=true)] internal static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
        [DllImport("user32")] internal static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint header);
        [DllImport("user32")] internal static extern bool SetProcessDPIAware();
        [DllImport("shcore")] internal static extern int SetProcessDpiAwareness(int mode);
        [DllImport("user32")] internal static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("shcore")] internal static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
        internal static float ScaleAt(Point p) {
            try { uint x,y; if(GetDpiForMonitor(MonitorFromPoint(p,2),0,out x,out y)==0) return x/96f; }
            catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
            using(var g=Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX/96f;
        }
    }
    internal sealed class ThreeClicks {
        int count;
        long last;
        Point first;
        internal void Clear() { count=0; }
        internal bool Down(long ms, Point p) {
            if(count==0 || ms-last>SystemInformation.DoubleClickTime || Math.Abs(p.X-first.X)>14 || Math.Abs(p.Y-first.Y)>14) {
                first=p; count=0;
            }
            last=ms;
            if(++count<3) return false;
            Clear(); return true;
        }
    }
    internal sealed class MouseInput : NativeWindow, IDisposable {
        readonly Action trigger;
        readonly ThreeClicks clicks = new ThreeClicks();
        readonly Stopwatch clock = Stopwatch.StartNew();
        IntPtr buffer = Marshal.AllocHGlobal(128);
        internal MouseInput(Action onTrigger) {
            trigger=onTrigger;
            CreateHandle(new CreateParams { Parent=new IntPtr(-3), Caption="隙读输入" });
            var d = new Native.Device { page=1, usage=2, flags=0x100, target=Handle };
            if(!Native.RegisterRawInputDevices(new[]{d},1,(uint)Marshal.SizeOf(d))) {
                Dispose(); throw new InvalidOperationException("系统未能注册鼠标中键手势。");
            }
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0xff) {
                uint size=128, header=(uint)(8+IntPtr.Size*2);
                uint got=Native.GetRawInputData(m.LParam,0x10000003,buffer,ref size,header);
                if(got!=uint.MaxValue && got>=header+8 && Marshal.ReadInt32(buffer)==0) {
                    int flags=(ushort)Marshal.ReadInt16(buffer,(int)header+4);
                    if((flags & (1|4|64|256|1024|2048))!=0) clicks.Clear();
                    if((flags & 16)!=0 && clicks.Down(clock.ElapsedMilliseconds,Cursor.Position)) trigger();
                }
            }
            base.WndProc(ref m);
        }
        public void Dispose() {
            if(Handle!=IntPtr.Zero) {
                var d=new Native.Device { page=1, usage=2, flags=1 };
                Native.RegisterRawInputDevices(new[]{d},1,(uint)Marshal.SizeOf(d)); DestroyHandle();
            }
            if(buffer!=IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer=IntPtr.Zero; }
        }
    }
}
