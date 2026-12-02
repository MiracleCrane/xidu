using System;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Xml.Linq;
using Forms=System.Windows.Forms;

namespace LensReader {
    internal sealed class Reader : IDisposable {
        internal readonly PageWindow Page=new PageWindow();
        readonly MouseInput input;
        readonly Forms.Form dialogOwner=new Forms.Form {ShowInTaskbar=false,FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow};
        readonly Forms.NotifyIcon tray;
        readonly Forms.ContextMenuStrip trayMenu=new Forms.ContextMenuStrip();
        readonly Icon trayIcon;
        readonly Forms.ToolStripItem resumeItem,importItem;
        readonly string stateFile;
        bool picking,loading,wakeAfterLoad,dirty,closing;
        const string PickerTitle="导入小说";
        int revision;
        internal Reader(string file) {
            stateFile=file;
            Page.Import+=Pick; Page.Quit+=delegate {Application.Current.Shutdown();};
            Page.Changed+=delegate {dirty=true;}; Page.Concealed+=Save;
            Page.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e) {if(!closing && !Application.Current.Dispatcher.HasShutdownStarted){ e.Cancel=true; Page.Conceal(); }};
            input=new MouseInput(Trigger);
            resumeItem=trayMenu.Items.Add("继续阅读",null,delegate {Trigger();});
            importItem=trayMenu.Items.Add(PickerTitle,null,delegate {Pick();});
            trayMenu.Items.Add(new Forms.ToolStripSeparator());
            trayMenu.Items.Add("退出隙读",null,delegate {Quit();});
            trayIcon=BookIcon();
            tray=new Forms.NotifyIcon {Icon=trayIcon,Text="隙读 · 三击鼠标中键阅读",ContextMenuStrip=trayMenu,Visible=true};
            tray.MouseClick+=delegate(object s,Forms.MouseEventArgs e) {if(e.Button==Forms.MouseButtons.Left) Trigger();};
            Restore();
        }
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder text,int length);
        delegate bool WindowVisitor(IntPtr hwnd,IntPtr ignored);
        [DllImport("user32")] static extern bool EnumThreadWindows(uint thread,WindowVisitor visit,IntPtr ignored);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd,int cmd);
        [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr order,int x,int y,int w,int h,uint flags);
        [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
        static Icon BookIcon() {
            using(var bmp=new Bitmap(32,32))
            using(var g=Graphics.FromImage(bmp))
            using(var fill=new SolidBrush(Color.FromArgb(66,114,101)))
            using(var pen=new Pen(Color.WhiteSmoke,2)) {
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(fill,1,1,30,30);
                g.DrawLines(pen,new[]{new PointF(6,10),new PointF(10,10),new PointF(16,12),new PointF(22,10),new PointF(26,10),new PointF(26,22),new PointF(22,22),new PointF(16,24),new PointF(10,22),new PointF(6,22),new PointF(6,10)});
                g.DrawLine(pen,16,12,16,24);
                var h=bmp.GetHicon();
                try {using(var icon=Icon.FromHandle(h)) return (Icon)icon.Clone();} finally {DestroyIcon(h);}
            }
        }
        IntPtr ActiveDialog() {
            IntPtr owner=dialogOwner.Handle;
            IntPtr found=IntPtr.Zero;
            EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr candidate,IntPtr ignored) {
                if(!IsWindowEnabled(candidate)) return true;
                var kind=new StringBuilder(64);
                GetClassName(candidate,kind,kind.Capacity);
                if(kind.ToString()!="#32770") return true;
                for(var parent=GetWindow(candidate,4);parent!=IntPtr.Zero;parent=GetWindow(parent,4))
                    if(parent==owner) {found=candidate;return false;}
                return true;
            },IntPtr.Zero);
            return found;
        }
        internal void Trigger() {
            if(closing) return;
            if(loading) {wakeAfterLoad=true; return;}
            if(!picking) {Page.Reveal(Forms.Cursor.Position);return;}
            IntPtr hwnd=ActiveDialog();
            if(hwnd==IntPtr.Zero) return;
            ShowWindow(hwnd,IsIconic(hwnd)?9:5);
            SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,3);
            SetForegroundWindow(hwnd);
            SetWindowPos(hwnd,new IntPtr(-2),0,0,0,0,0x13);
        }
        void Quit() {
            if(picking && !loading) {
                var dialog=ActiveDialog();
                if(dialog!=IntPtr.Zero) PostMessage(dialog,0x10,IntPtr.Zero,IntPtr.Zero);
            }
            Application.Current.Shutdown();
        }
        async void Restore() {
            if(!File.Exists(stateFile)) return;
            int version=revision;
            try {
                var x=XElement.Load(stateFile); string path=(string)x.Attribute("path");
                Page.SizePx=Math.Max(11,Math.Min(24,(int?)x.Attribute("size")??15));
                Page.LightInk=(bool?)x.Attribute("lightInk")??true;
                Page.ShadePercent=Math.Max(0,Math.Min(100,(int?)x.Attribute("shade")??100));
                Page.Clarity=Math.Max(15,Math.Min(100,(int?)x.Attribute("clarity")??PageWindow.DefaultClarity));
                Page.InvertSampledInk=(bool?)x.Attribute("invertSampledInk")??false;
                Page.Bold=(bool?)x.Attribute("bold")??true;
                Page.PreferredWidth=Math.Max(340,Math.Min(1400,(int?)x.Attribute("width")??568));
                Page.PreferredHeight=Math.Max(180,Math.Min(900,(int?)x.Attribute("height")??222));
                int offset=(int?)x.Attribute("offset")??0;
                var book=string.IsNullOrEmpty(path)?Book.Demo():await Task.Run(()=>Books.Read(path));
                if(!closing && version==revision) Page.Load(book,offset);
            } catch { if(!closing && version==revision) Page.Notice="上次的书未能读取，可重新导入"; }
        }
        async void Pick() {
            if(closing) return;
            if(picking) {Trigger();return;}
            picking=true; Page.Conceal();
            resumeItem.Text="找回导入窗口"; importItem.Enabled=false;
            try {
                using(var dlg=new Forms.OpenFileDialog {Title=PickerTitle,Filter="支持的书籍|*.txt;*.text;*.md;*.epub;*.docx;*.fb2|所有文件|*.*",RestoreDirectory=true}) {
                    if(dlg.ShowDialog(dialogOwner)!=Forms.DialogResult.OK || closing) return;
                    loading=true; resumeItem.Text="读入后继续阅读";
                    revision++; string path=dlg.FileName;
                    var book=await Task.Run(()=>Books.Read(path));
                    if(closing) return;
                    Page.Notice=""; Page.Load(book,0); dirty=true; Save();
                }
            } catch(Exception ex) {
                loading=false;
                if(!closing) Forms.MessageBox.Show(dialogOwner,"无法导入这本书。\n"+ex.Message,"隙读");
            } finally {
                picking=false;loading=false;
                if(!closing) {
                    resumeItem.Text="继续阅读";importItem.Enabled=true;
                    if(wakeAfterLoad) Trigger();
                }
                wakeAfterLoad=false;
            }
        }
        void Save() {
            if(!dirty) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(stateFile));
                var x=new XElement("reading",new XAttribute("path",Page.Current.PathName),new XAttribute("offset",Page.Offset),
                    new XAttribute("size",Page.SizePx),new XAttribute("lightInk",Page.LightInk),new XAttribute("bold",Page.Bold),
                    new XAttribute("width",Page.PreferredWidth),new XAttribute("height",Page.PreferredHeight),new XAttribute("shade",Page.ShadePercent),
                    new XAttribute("invertSampledInk",Page.InvertSampledInk),new XAttribute("clarity",Page.Clarity));
                string tmp=stateFile+".tmp"; x.Save(tmp);
                if(File.Exists(stateFile)) File.Replace(tmp,stateFile,null); else File.Move(tmp,stateFile);
                dirty=false;
            } catch {Page.Notice="进度未能保存";}
        }
        public void Dispose() {
            if(closing) return;
            closing=true; Save(); tray.Visible=false;tray.Dispose();trayMenu.Dispose();trayIcon.Dispose();
            input.Dispose(); Page.Conceal();dialogOwner.Dispose();
        }
    }
    internal static class Program {
        [STAThread] static void Main() {
            try {Native.SetProcessDpiAwareness(2);} catch {Native.SetProcessDPIAware();}
            bool owner;
            using(var mutex=new Mutex(true,@"Local\XiduPageReader_5216B",out owner)) {
                if(!owner) return;
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                Reader reader=null;
                app.Startup+=delegate {
                    try {
                        reader=new Reader(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiduPageReader","reading.xml"));
                    } catch(Exception ex) {MessageBox.Show(ex.Message,"隙读");app.Shutdown(1);}
                };
                app.Exit+=delegate {if(reader!=null) reader.Dispose();};
                app.Run();
            }
        }
    }
}
