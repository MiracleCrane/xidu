using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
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
        readonly List<LibraryEntry> library=new List<LibraryEntry>();
        LibraryEntry current;
        readonly string libraryFolder;
        readonly Task restored;
        readonly DispatcherTimer idleTrim=new DispatcherTimer {Interval=TimeSpan.FromSeconds(60)};
        internal Reader(string file) {
            stateFile=file;
            libraryFolder=Path.Combine(Path.GetDirectoryName(file),"Books");
            Page.Import+=Pick; Page.Quit+=delegate {Application.Current.Shutdown();};
            Page.Shelf+=ShowShelf;Page.BookSelected+=SelectBook;
            Page.Changed+=delegate {dirty=true;Save();};
            Page.Concealed+=delegate {Save();idleTrim.Stop();idleTrim.Start();};
            idleTrim.Tick+=delegate {idleTrim.Stop();if(!closing && !Page.IsVisible) TrimWorkingSet();};
            Page.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e) {if(!closing && !Application.Current.Dispatcher.HasShutdownStarted){ e.Cancel=true; Page.Conceal(); }};
            input=new MouseInput(Trigger);
            resumeItem=trayMenu.Items.Add("继续阅读",null,delegate {Trigger();});
            trayMenu.Items.Add("我的书架",null,delegate {ShowShelf();});
            importItem=trayMenu.Items.Add(PickerTitle,null,delegate {Pick();});
            trayMenu.Items.Add(new Forms.ToolStripSeparator());
            trayMenu.Items.Add("退出隙读",null,delegate {Quit();});
            trayIcon=BookIcon();
            tray=new Forms.NotifyIcon {Icon=trayIcon,Text="隙读 · 三击鼠标中键阅读",ContextMenuStrip=trayMenu,Visible=true};
            tray.MouseClick+=delegate(object s,Forms.MouseEventArgs e) {if(e.Button==Forms.MouseButtons.Left) Trigger();};
            restored=Restore();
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
        [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(IntPtr process,IntPtr min,IntPtr max);
        static void TrimWorkingSet() {
            try { SetProcessWorkingSetSize(GetCurrentProcess(),new IntPtr(-1),new IntPtr(-1)); } catch {}
        }
        static void ReclaimMemory() {
            GCSettings.LargeObjectHeapCompactionMode=GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2,GCCollectionMode.Forced,true,true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2,GCCollectionMode.Forced,true,true);
        }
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
        internal async void Trigger() {
            await restored;
            if(closing) return;
            idleTrim.Stop();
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
        async Task Restore() {
            if(!File.Exists(stateFile)) return;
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
                library.AddRange(x.Elements("library").Elements("book").Select(LibraryEntry.FromXml).Where(b=>b!=null));
                var entry=library.Find(b=>b.Key==(string)x.Attribute("active"));
                if(entry!=null) await OpenEntry(entry);
                else if(!string.IsNullOrEmpty(path)) await ImportFile(path,offset);
                else Page.Load(Book.Demo(),offset);
            } catch { if(!closing) Page.Notice="上次的书未能读取，可从书架选择或重新导入"; }
            finally { if(!closing) { ReclaimMemory(); if(!Page.IsVisible) { idleTrim.Stop(); idleTrim.Start(); } } }
        }
        internal async void ShowShelf() {
            await restored;
            if(closing)return;
            idleTrim.Stop();
            if(picking || loading){Trigger();return;}
            Page.Reveal(Forms.Cursor.Position);
            Page.ShowShelf(library,current);
        }
        async void SelectBook(LibraryEntry entry) {
            if(entry==null || closing || loading || picking)return;
            loading=true;
            try {await OpenEntry(entry);if(!closing)Page.Menu(false);}
            catch(Exception ex){if(!closing) MessageBox.Show("无法打开此书。\n"+ex.Message,"隙读");}
            finally {loading=false;if(wakeAfterLoad && !closing)Trigger();wakeAfterLoad=false;}
        }
        async Task OpenEntry(LibraryEntry entry) {
            string stored=Path.Combine(libraryFolder,entry.Key);
            if(!File.Exists(stored))throw new FileNotFoundException("书架副本缺失，请重新导入原文件。");
            var book=await Task.Run(()=>Books.Read(stored,entry.Name));
            if(!closing)ActivateBook(entry,book);
        }
        internal async Task ImportFile(string path,int initialOffset=0) {
            string key=null;
            var book=await Task.Run(()=>Library.Import(libraryFolder,path,out key));
            if(closing)return;
            var entry=library.Find(b=>b.Key==key);
            if(entry==null) {
                entry=new LibraryEntry {Key=key,Source=path,Name=book.Title,Offset=initialOffset};
                library.Add(entry);
            }
            ActivateBook(entry,book);
        }
        void ActivateBook(LibraryEntry entry,Book book) {
            Save();
            Page.Load(book,entry.Offset);current=entry;Page.Notice="";
            dirty=true;Save();
            ReclaimMemory();
        }
        async void Pick() {
            await restored;
            if(closing) return;
            if(picking || loading) {Trigger();return;}
            picking=true; Page.Conceal();
            resumeItem.Text="找回导入窗口"; importItem.Enabled=false;
            try {
                using(var dlg=new Forms.OpenFileDialog {Title=PickerTitle,Filter="支持的书籍|*.txt;*.text;*.md;*.epub;*.docx;*.fb2|所有文件|*.*",RestoreDirectory=true}) {
                    if(dlg.ShowDialog(dialogOwner)!=Forms.DialogResult.OK || closing) return;
                    loading=true; resumeItem.Text="读入后继续阅读";
                    await ImportFile(dlg.FileName);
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
                if(current!=null) {
                    current.Offset=Page.Offset;current.Length=Page.Current.Text.Length;
                    current.Chapter=Page.Current.HasHeadings?Page.Current.Chapters[Page.Current.ChapterAt(Page.Offset)].Title:"";
                }
                var x=new XElement("reading",new XAttribute("path",current==null?"":current.Source),new XAttribute("active",current==null?"":current.Key),
                    new XElement("library",library.Select(entry=>entry.ToXml())),new XAttribute("offset",Page.Offset),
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
            closing=true; idleTrim.Stop(); Save(); tray.Visible=false;tray.Dispose();trayMenu.Dispose();trayIcon.Dispose();
            input.Dispose(); Page.Conceal();dialogOwner.Dispose();
        }
    }
    internal static class Program {
        [STAThread] static void Main(string[] args) {
            try {Native.SetProcessDpiAwareness(2);} catch {Native.SetProcessDPIAware();}
            System.Windows.Media.RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            bool owner;
            using(var showShelf=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\XiduPageReader_ShowShelf_5216B"))
            using(var mutex=new Mutex(true,@"Local\XiduPageReader_5216B",out owner)) {
                if(!owner) {showShelf.Set();return;}
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                Reader reader=null;
                RegisteredWaitHandle listener=null;
                app.Startup+=delegate {
                    try {
                        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string state=Path.Combine(local,"XiduPageReader","reading.xml");
                        Library.RecoverPackagedState(state,Path.Combine(local,@"Packages\OpenAI.Codex_2p2nqsd0c76g0\LocalCache\Local\XiduPageReader"));
                        reader=new Reader(state);
                        listener=ThreadPool.RegisterWaitForSingleObject(showShelf,delegate {
                            if(!app.Dispatcher.HasShutdownStarted)app.Dispatcher.BeginInvoke(new Action(reader.ShowShelf));
                        },null,Timeout.Infinite,false);
                        if(args.Contains("--shelf"))reader.ShowShelf();
                    } catch(Exception ex) {MessageBox.Show(ex.Message,"隙读");app.Shutdown(1);}
                };
                app.Exit+=delegate {if(listener!=null)listener.Unregister(null);if(reader!=null) reader.Dispose();};
                app.Run();
            }
        }
    }
}
