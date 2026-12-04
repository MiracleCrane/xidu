using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Pt = System.Drawing.Point;

namespace LensReader {
    internal sealed class PageWindow : Window {
        const int PageWidth=568, PageHeight=222, PadX=14, PadY=10;
        readonly Grid surface=new Grid();
        readonly Border shade=new Border {IsHitTestVisible=false};
        readonly Border contrastTint=new Border {IsHitTestVisible=false,Opacity=0.62};
        readonly SolidColorBrush fallbackShadeBrush=new SolidColorBrush();
        readonly SolidColorBrush sampledTextBrush=new SolidColorBrush();
        readonly SolidColorBrush previewBgBrush=new SolidColorBrush();
        Backdrop backdrop;
        readonly DispatcherTimer liveColor=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        int sampleVersion;
        bool sampleInFlight;
        internal bool InvertSampledInk;
        readonly TextBlock text=new TextBlock(), measure=new TextBlock();
        readonly StackPanel menu=new StackPanel { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center };
        readonly TextBlock info=new TextBlock { Margin=new Thickness(8), HorizontalAlignment=HorizontalAlignment.Center };
        readonly Slider shadeSlider=new Slider {Minimum=0,Maximum=100,TickFrequency=5,SmallChange=5,LargeChange=10,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Width=146,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock shadeLabel=new TextBlock {Foreground=Brushes.WhiteSmoke,Width=105,VerticalAlignment=VerticalAlignment.Center};
        internal int ShadePercent=100;
        internal const int DefaultClarity=22;
        internal int Clarity=DefaultClarity;
        readonly Slider claritySlider=new Slider {Minimum=15,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Width=146,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock clarityLabel=new TextBlock {Foreground=Brushes.WhiteSmoke,Width=105,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock clarityPreview=new TextBlock {Text="示例",Padding=new Thickness(4,1,4,1),Margin=new Thickness(5,0,0,0)};
        readonly Border menuPanel=new Border();
        readonly Grid controls=new Grid();
        readonly DockPanel shelf=new DockPanel {Margin=new Thickness(14,7,14,8)};
        readonly ListBox shelfList=new ListBox();
        readonly TextBlock shelfEmpty=new TextBlock {Text="书架还是空的，导入一本小说开始阅读。",VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        readonly DockPanel directory=new DockPanel { Margin=new Thickness(12,8,12,8) };
        readonly ListBox chapterList=new ListBox();
        readonly TextBox chapterSearch=new TextBox {MinWidth=90,Margin=new Thickness(5,0,0,3)};
        readonly StackPanel dimensions=new StackPanel {VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(18,3,18,3)};
        readonly Slider widthSlider=new Slider { Minimum=340,Maximum=1400,TickFrequency=1,IsSnapToTickEnabled=true };
        readonly Slider heightSlider=new Slider { Minimum=180,Maximum=900,TickFrequency=1,IsSnapToTickEnabled=true };
        readonly TextBlock widthLabel=new TextBlock {Foreground=Brushes.WhiteSmoke}, heightLabel=new TextBlock {Foreground=Brushes.WhiteSmoke};
        internal int PreferredWidth=PageWidth, PreferredHeight=PageHeight;
        internal bool Bold=true;
        readonly DispatcherTimer outside=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(25) };
        Pt pressPoint;
        Point grabFraction;
        System.Drawing.Size dragThreshold;
        bool holding,dragged;
        readonly Stack<int> previous=new Stack<int>();
        Book book=Book.Demo();
        int start,end,wheel;
        internal int SizePx=15;
        internal bool LightInk=true;
        internal string Notice="";
        internal event Action Import,Quit,Changed,Concealed;
        internal event Action Shelf;
        internal event Action<LibraryEntry> BookSelected;
        internal Book Current { get { return book; } }
        internal int Offset { get { return start; } }
        internal string Displayed { get { return text.Text; } }
        internal bool MenuOpen { get { return menuPanel.Visibility==Visibility.Visible; } }
        internal PageWindow() {
            Title="隙读"; Width=PageWidth; Height=PageHeight;
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; ShowInTaskbar=false;
            AllowsTransparency=true; Topmost=true; WindowStartupLocation=WindowStartupLocation.Manual;
            Content=surface; surface.Children.Add(text); text.Margin=new Thickness(PadX,PadY,PadX,PadY);
            Background=new SolidColorBrush(Color.FromArgb(1,0,0,0));
            BorderThickness=new Thickness(0);
            UseLayoutRounding=true;
            shade.Child=contrastTint;Panel.SetZIndex(shade,-1);surface.Children.Add(shade);
            text.SizeChanged+=delegate {UpdateGlyphMask();};
            shade.SizeChanged+=delegate {UpdateGlyphMask();};
            foreach(var t in new[]{measure,text}) {
                t.FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI, Microsoft YaHei");
                t.Language=System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
                t.TextWrapping=TextWrapping.Wrap; t.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
                TextOptions.SetTextFormattingMode(t,TextFormattingMode.Display);
                TextOptions.SetTextRenderingMode(t,TextRenderingMode.Grayscale);
            }
            using(var stream=typeof(PageWindow).Assembly.GetManifestResourceStream("LensReader.Theme.xaml"))
                controls.Resources=(ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
            menuPanel.Child=controls;
            var menuScroll=new ScrollViewer {Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            controls.Children.Add(menuScroll);controls.Children.Add(directory);controls.Children.Add(dimensions);controls.Children.Add(shelf);
            shelf.Visibility=Visibility.Collapsed;
            menuPanel.Background=new SolidColorBrush(Color.FromRgb(32,38,40));
            menuPanel.BorderBrush=new SolidColorBrush(Color.FromRgb(70,83,80));menuPanel.BorderThickness=new Thickness(1);
            menuPanel.CornerRadius=new CornerRadius(12); menuPanel.Margin=new Thickness(3);
            menuPanel.Visibility=Visibility.Collapsed; surface.Children.Add(menuPanel);
            info.Foreground=Brushes.WhiteSmoke;info.FontSize=14;info.FontWeight=FontWeights.SemiBold;
            info.TextTrimming=TextTrimming.CharacterEllipsis;menu.Children.Add(info);
            var navigation=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Center};menu.Children.Add(navigation);
            Button(navigation,"我的书架",delegate {if(Shelf!=null)Shelf();}).Style=(Style)controls.Resources["AccentButton"];
            Button(navigation,"章节目录",OpenDirectory);
            Button(navigation,"导入小说",delegate {if(Import!=null)Import();});
            var clarityRow=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,4)};
            clarityRow.Children.Add(clarityLabel);clarityRow.Children.Add(claritySlider);clarityRow.Children.Add(clarityPreview);menu.Children.Add(clarityRow);
            System.Windows.Automation.AutomationProperties.SetName(claritySlider,"文字清晰度");
            claritySlider.ValueChanged+=delegate {
                int value=(int)claritySlider.Value;
                if(value==Clarity)return;
                Clarity=value;InvertSampledInk=false;ApplyShade();Notify();
            };
            var shadeRow=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,5)};
            shadeRow.Children.Add(shadeLabel);shadeRow.Children.Add(shadeSlider);menu.Children.Add(shadeRow);
            System.Windows.Automation.AutomationProperties.SetName(shadeSlider,"字边衬底");
            shadeSlider.ValueChanged+=delegate {
                int value=(int)shadeSlider.Value;
                if(value==ShadePercent) return;
                ShadePercent=value;ApplyShade();Notify();
            };
            var row=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Center}; menu.Children.Add(row);
            Button(row,"窗口大小",OpenDimensions);
            Button(row,"字号 −",delegate {ChangeSize(-1);}); Button(row,"字号 +",delegate {ChangeSize(1);});
            Button(row,"切换粗细",delegate {Bold=!Bold;previous.Clear();RefreshPage();Notify();});
            Button(row,"切换字色",delegate {if(backdrop==null) LightInk=!LightInk;else InvertSampledInk=!InvertSampledInk; RefreshPage(); Notify();});
            Button(row,"继续阅读",delegate {Menu(false);}); Button(row,"退出",delegate {if(Quit!=null) Quit();});
            var shelfHeader=new DockPanel();DockPanel.SetDock(shelfHeader,Dock.Top);shelf.Children.Add(shelfHeader);
            var shelfActions=new WrapPanel();DockPanel.SetDock(shelfActions,Dock.Right);shelfHeader.Children.Add(shelfActions);
            Button(shelfActions,"＋ 导入",delegate {if(Import!=null)Import();});
            Button(shelfActions,"返回",delegate {Menu(true);});
            shelfHeader.Children.Add(new TextBlock {Text="我的书架",FontSize=17,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
            var openBar=new DockPanel();DockPanel.SetDock(openBar,Dock.Bottom);shelf.Children.Add(openBar);
            var openButtons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};openBar.Children.Add(openButtons);
            var openBook=Button(openButtons,"继续阅读",OpenSelectedBook);openBook.Style=(Style)controls.Resources["AccentButton"];
            openBook.IsEnabled=false;shelfList.SelectionChanged+=delegate {openBook.IsEnabled=shelfList.SelectedItem!=null;};
            var shelfBody=new Grid();shelf.Children.Add(shelfBody);
            shelfList.ItemTemplate=(DataTemplate)controls.Resources["LibraryRow"];
            shelfBody.Children.Add(shelfList);shelfBody.Children.Add(shelfEmpty);
            shelfList.MouseDoubleClick+=delegate(object sender,MouseButtonEventArgs e) {
                if(ItemsControl.ContainerFromElement(shelfList,e.OriginalSource as DependencyObject)!=null)OpenSelectedBook();
            };
            shelfList.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;OpenSelectedBook();}};
            var searchBar=new DockPanel();DockPanel.SetDock(searchBar,Dock.Top);directory.Children.Add(searchBar);
            searchBar.Children.Add(new TextBlock {Text="搜索章节",Foreground=Brushes.WhiteSmoke,VerticalAlignment=VerticalAlignment.Center});
            searchBar.Children.Add(chapterSearch);chapterSearch.TextChanged+=delegate {FilterChapters();};
            var dirBar=new DockPanel();DockPanel.SetDock(dirBar,Dock.Bottom);directory.Children.Add(dirBar);
            var dirButtons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};dirBar.Children.Add(dirButtons);
            Button(dirButtons,"返回",delegate {Menu(true);});Button(dirButtons,"跳转",JumpSelected);
            directory.Children.Add(chapterList);
            chapterList.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                var source=e.OriginalSource as DependencyObject;
                var entry=source==null?null:ItemsControl.ContainerFromElement(chapterList,source) as ListBoxItem;
                if(entry!=null){chapterList.SelectedItem=entry.Content;e.Handled=true;JumpSelected();}
            };
            chapterList.KeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;JumpSelected();}};
            dimensions.Children.Add(widthLabel);dimensions.Children.Add(widthSlider);
            dimensions.Children.Add(heightLabel);dimensions.Children.Add(heightSlider);
            widthSlider.ValueChanged+=delegate {widthLabel.Text="宽度   "+(int)widthSlider.Value;};
            heightSlider.ValueChanged+=delegate {heightLabel.Text="高度   "+(int)heightSlider.Value;};
            var sizeBar=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Center};dimensions.Children.Add(sizeBar);
            Button(sizeBar,"返回",delegate {Menu(true);});
            Button(sizeBar,"默认大小",delegate {widthSlider.Value=PageWidth;heightSlider.Value=PageHeight;});
            Button(sizeBar,"应用",delegate {SetDimensions((int)widthSlider.Value,(int)heightSlider.Value);Menu(false);});
            outside.Tick+=delegate {CheckPointer(Forms.Cursor.Position);};
            liveColor.Tick+=delegate {UpdateLiveColor();};
            MouseLeave+=delegate {CheckPointer(Forms.Cursor.Position);};
            Deactivated+=delegate {Conceal();};
            PreviewMouseRightButtonUp+=delegate(object s,MouseButtonEventArgs e) {if(!holding) Menu(!MenuOpen); e.Handled=true;};
            PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) {
                if(!MenuOpen) {BeginPress(Forms.Cursor.Position);e.Handled=true;}
            };
            PreviewMouseMove+=delegate {if(holding) MovePress(Forms.Cursor.Position);};
            PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e) {
                if(holding) {EndPress(Forms.Cursor.Position);e.Handled=true;}
            };
            LostMouseCapture+=delegate {if(holding && !IsMouseCaptured) CancelPress();};
            PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e) {
                if(MenuOpen) return;
                wheel+=e.Delta; while(Math.Abs(wheel)>=120){int direction=Math.Sign(wheel); wheel-=direction*120; Flip(-direction);}
                e.Handled=true;
            };
            PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                if(e.Key==Key.Escape) Conceal();
                else if(e.Key==Key.O && Keyboard.Modifiers==ModifierKeys.Control && Import!=null) Import();
                else if(!MenuOpen && (e.Key==Key.PageDown || e.Key==Key.Right || e.Key==Key.Space)) Flip(1);
                else if(!MenuOpen && (e.Key==Key.PageUp || e.Key==Key.Left)) Flip(-1);
                else return;
                e.Handled=true;
            };
            SourceInitialized+=delegate {
                var handle=new WindowInteropHelper(this).Handle;
                int ex=GetWindowLong(handle,-20);
                SetWindowLong(handle,-20,(ex | 0x80) & ~0x40000);
                int noBorder=-2,square=1;
                DwmSetWindowAttribute(handle,34,ref noBorder,4);
                DwmSetWindowAttribute(handle,33,ref square,4);
            };
            RefreshPage();
        }
        [System.Runtime.InteropServices.DllImport("user32")] static extern int GetWindowLong(IntPtr h,int i);
        [System.Runtime.InteropServices.DllImport("user32")] static extern int SetWindowLong(IntPtr h,int i,int v);
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out System.Drawing.Rectangle rect);
        [System.Runtime.InteropServices.DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
        [System.Runtime.InteropServices.DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int size);
        [System.Runtime.InteropServices.DllImport("dwmapi")] static extern int DwmFlush();
        void BeginPress(Pt point) {
            System.Drawing.Rectangle r;
            if(!IsVisible || MenuOpen || !GetWindowRect(new WindowInteropHelper(this).Handle,out r)) return;
            int width=r.Width-r.X,height=r.Height-r.Y; // GetWindowRect returns left/top/right/bottom.
            if(width<=0 || height<=0 || !CaptureMouse())return;
            holding=true;dragged=false;pressPoint=point;
            grabFraction=new Point((point.X-r.X)/(double)width,(point.Y-r.Y)/(double)height);
            double scale=Native.ScaleAt(point);
            dragThreshold=new System.Drawing.Size((int)Math.Ceiling(SystemParameters.MinimumHorizontalDragDistance*scale),
                (int)Math.Ceiling(SystemParameters.MinimumVerticalDragDistance*scale));
        }
        void MovePress(Pt point) {
            if(!holding)return;
            if(!dragged && Math.Abs(point.X-pressPoint.X)<dragThreshold.Width &&
                Math.Abs(point.Y-pressPoint.Y)<dragThreshold.Height)return;
            dragged=true;
            var hwnd=new WindowInteropHelper(this).Handle;
            System.Drawing.Rectangle r;
            if(!GetWindowRect(hwnd,out r))return;
            int x=point.X-(int)Math.Round(grabFraction.X*(r.Width-r.X));
            int y=point.Y-(int)Math.Round(grabFraction.Y*(r.Height-r.Y));
            if((x!=r.X || y!=r.Y) && SetWindowPos(hwnd,IntPtr.Zero,x,y,0,0,0x15))sampleVersion++;
        }
        void EndPress(Pt point) {
            if(!holding)return;
            MovePress(point);
            bool moved=dragged;
            CancelPress();
            if(moved) UpdateLiveColor();else Conceal();
        }
        void CancelPress() {
            holding=dragged=false;
            if(IsMouseCaptured) ReleaseMouseCapture();
        }
        void UpdateGlyphMask() {
            if(text.ActualWidth<=0 || text.ActualHeight<=0 || shade.ActualWidth<=0 || shade.ActualHeight<=0) {
                shade.OpacityMask=Brushes.Transparent;
                return;
            }
            // Reuse the actual laid-out glyphs so wrapping, fallback fonts, and DPI
            // match the foreground. Only their alpha contributes to this brush.
            var bounds=new Rect(0,0,text.ActualWidth,text.ActualHeight);
            var origin=text.TranslatePoint(new Point(),surface);
            var glyphs=new VisualBrush(text){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(origin,bounds.Size),Stretch=Stretch.Fill};
            var strokes=new DrawingGroup();
            const double radius=1.25;
            using(var dc=strokes.Open()) {
                dc.DrawRectangle(glyphs,null,new Rect(origin,bounds.Size));
                for(int i=0;i<8;i++) {
                    double angle=i*Math.PI/4;
                    var at=new Point(origin.X+radius*Math.Cos(angle),origin.Y+radius*Math.Sin(angle));
                    dc.DrawRectangle(glyphs,null,new Rect(at,bounds.Size));
                }
            }
            shade.OpacityMask=new DrawingBrush(strokes){ViewboxUnits=BrushMappingMode.Absolute,
                Viewbox=new Rect(0,0,shade.ActualWidth,shade.ActualHeight),Stretch=Stretch.Fill};
        }
        static Button Button(Panel panel,string title,Action act) {
            var b=new Button { Content=title,Margin=new Thickness(3),Padding=new Thickness(7,4,7,4),FontSize=13 };
            b.Click+=delegate {act();}; panel.Children.Add(b);return b;
        }
        internal void Menu(bool show) {
            menuPanel.Visibility=show?Visibility.Visible:Visibility.Collapsed;menu.Visibility=Visibility.Visible;
            shelf.Visibility=dimensions.Visibility=directory.Visibility=Visibility.Collapsed;
            if(show) {shadeSlider.Value=ShadePercent;claritySlider.Value=Clarity;UpdateInfo();}
            else {chapterList.ItemsSource=null;shelfList.ItemsSource=null;}
        }
        internal void ShowShelf(IList<LibraryEntry> entries,LibraryEntry active) {
            Menu(true);menu.Visibility=Visibility.Collapsed;shelf.Visibility=Visibility.Visible;
            shelfList.ItemsSource=entries.ToList();shelfList.SelectedItem=active??entries.FirstOrDefault();
            shelfEmpty.Visibility=entries.Count==0?Visibility.Visible:Visibility.Collapsed;
            if(shelfList.SelectedItem!=null)shelfList.ScrollIntoView(shelfList.SelectedItem);
            shelfList.Focus();
        }
        void OpenSelectedBook(){if(BookSelected!=null && shelfList.SelectedItem!=null)BookSelected((LibraryEntry)shelfList.SelectedItem);}
        void OpenDirectory() {
            menu.Visibility=Visibility.Collapsed;directory.Visibility=Visibility.Visible;
            chapterSearch.Clear();FilterChapters();chapterList.Focus();
        }
        void FilterChapters() {
            string query=chapterSearch.Text.Trim();
            chapterList.ItemsSource=query.Length==0?book.Chapters:book.Chapters.Where(c=>c.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            chapterList.SelectedIndex=query.Length==0?book.Chapters.FindLastIndex(c=>c.Offset<=start):(chapterList.Items.Count>0?0:-1);
            if(chapterList.SelectedItem!=null) chapterList.ScrollIntoView(chapterList.SelectedItem);
        }
        void JumpSelected() {
            var selected=chapterList.SelectedItem as Chapter;if(selected==null)return;
            start=selected.Offset;previous.Clear();RefreshPage();Menu(false);Notify();
        }
        void OpenDimensions() {
            menu.Visibility=Visibility.Collapsed;dimensions.Visibility=Visibility.Visible;
            widthSlider.Value=PreferredWidth;heightSlider.Value=PreferredHeight;
        }
        internal void SetDimensions(int width,int height) {
            PreferredWidth=Math.Max(340,Math.Min(1400,width)); PreferredHeight=Math.Max(180,Math.Min(900,height));
            previous.Clear();
            if(IsVisible) {Conceal();DwmFlush();Reveal(Forms.Cursor.Position);}
            else {Place(Forms.Cursor.Position);RefreshPage();}
            Notify();
        }
        void Notify() {if(Changed!=null) Changed();}
        void UpdateInfo() {info.Text=book.Title+"   ·   "+SizePx+" px   ·   "+(100L*end/book.Text.Length)+"%"+(Notice.Length>0?"   ·   "+Notice:"");}
        void ChangeSize(int step) {SizePx=Math.Max(11,Math.Min(24,SizePx+step)); previous.Clear(); RefreshPage(); Notify();}
        internal void Load(Book next,int offset) {
            book=next; start=Math.Max(0,Math.Min(offset,book.Text.Length-1));
            if(start>0 && char.IsLowSurrogate(book.Text[start])) start--;
            previous.Clear(); RefreshPage();
        }
        bool Fits(int offset,int count,string prefix) {
            string slice=book.Text.Substring(offset,count);
            measure.Text=book.HasHeadings?prefix+slice.TrimEnd():slice;
            measure.Measure(new Size(Width-2*PadX,double.PositiveInfinity));
            return measure.DesiredSize.Height<=Height-2*PadY;
        }
        int FitLength(int anchor,int available,bool backward,string prefix) {
            int lo=1, hi=Math.Min(4096,available);
            while(lo<hi) {
                int mid=(lo+hi+1)/2;
                if(Fits(backward?anchor-mid:anchor,mid,prefix)) lo=mid; else hi=mid-1;
            }
            return lo;
        }
        void ApplyShade() {
            var fallback=LightInk?Color.FromRgb(40,42,53):Color.FromRgb(249,249,249);
            fallbackShadeBrush.Color=fallback;
            shade.Background=backdrop==null?(Brush)fallbackShadeBrush:backdrop.Fill;
            shade.Opacity=ShadePercent/100.0;
            shadeLabel.Text="字边衬底  "+ShadePercent+"%";
            bool light=backdrop==null?LightInk:backdrop.Dark!=InvertSampledInk;
            var surfaceColor=backdrop==null?fallback:backdrop.Surface;
            if(InvertSampledInk) text.Foreground=light?LightText:DarkText;
            else { sampledTextBrush.Color=Backdrop.PageInk(surfaceColor,Clarity); text.Foreground=sampledTextBrush; }
            clarityLabel.Text="文字清晰度  "+Clarity+"%";
            previewBgBrush.Color=surfaceColor;
            clarityPreview.Background=previewBgBrush;
            clarityPreview.Foreground=text.Foreground;
            contrastTint.Opacity=InvertSampledInk?0.62:0;
            contrastTint.Background=light?Brushes.Black:Brushes.White;
        }
        static readonly Brush LightText=Brushes.White,DarkText=Brushes.Black;
        async void UpdateLiveColor() {
            if(!IsVisible || sampleInFlight) return;
            var hwnd=new WindowInteropHelper(this).Handle;
            System.Drawing.Rectangle edges;
            if(!GetWindowRect(hwnd,out edges)) return;
            var area=System.Drawing.Rectangle.FromLTRB(edges.X,edges.Y,edges.Width,edges.Height);
            if(area.Width<=0 || area.Height<=0) return;
            int version=sampleVersion;
            float scale=Native.ScaleAt(new Pt(area.Left+area.Width/2,area.Top+area.Height/2));
            var previous=backdrop;
            sampleInFlight=true;
            try {
                var next=await System.Threading.Tasks.Task.Run(()=>LiveBackdrop.Read(hwnd,area,scale,previous));
                if(version==sampleVersion && IsVisible && next!=null && next!=backdrop){backdrop=next;ApplyShade();}
            } catch(System.Runtime.InteropServices.ExternalException) {}
              catch(ArgumentException) {}
            finally {sampleInFlight=false;}
        }
        void RefreshPage() {
            ApplyShade();
            text.FontSize=measure.FontSize=SizePx; text.LineHeight=measure.LineHeight=SizePx*1.55;
            text.FontWeight=measure.FontWeight=Bold?FontWeights.Bold:FontWeights.Normal;
            int chapter=book.ChapterAt(start);
            string prefix=start==book.Chapters[chapter].Offset?book.HeadingPrefix(chapter):"";
            end=PageEnd(start,book.ChapterEnd(chapter),prefix);
            text.Text=prefix+book.Text.Substring(start,end-start).TrimEnd(); UpdateInfo();
        }
        int PageEnd(int offset,int limit,string prefix) {
            int last=offset+FitLength(offset,limit-offset,false,prefix);
            if(last<limit && char.IsLowSurrogate(book.Text[last])) last=last==offset+1?last+1:last-1;
            // Keep Latin words together when the final line would cut through a word.
            if(last<limit && IsLatinWord(book.Text[last]) && IsLatinWord(book.Text[last-1])) {
                int word=last; while(word>offset && IsLatinWord(book.Text[word-1])) word--;
                if(word>offset && last-word<40) last=word;
            }
            return last;
        }
        static bool IsLatinWord(char c) {return c<128 && char.IsLetterOrDigit(c);}
        int SkipWhitespace(int pos,int limit) {
            while(pos<limit && char.IsWhiteSpace(book.Text[pos])) pos++;
            return pos;
        }
        internal void Flip(int direction) {
            if(direction>0) {
                if(end>=book.Text.Length) return;
                int next=SkipWhitespace(end,book.Text.Length);
                if(next==book.Text.Length) return;
                previous.Push(start); start=next;
            } else {
                if(start==0) return;
                if(previous.Count>0) start=previous.Pop();
                else if(book.HasHeadings) {
                    // After a directory jump or restart, recover the same page breaks
                    // as forward navigation, including the space used by the heading.
                    int chapter=book.ChapterAt(start-1), pos=book.Chapters[chapter].Offset;
                    int limit=book.ChapterEnd(chapter);
                    string prefix=book.HeadingPrefix(chapter);
                    while(pos<start) {
                        int next=SkipWhitespace(PageEnd(pos,limit,prefix),limit);
                        if(next>=start)break;
                        previous.Push(pos);pos=next;prefix="";
                    }
                    start=pos;
                } else {
                    start-=FitLength(start,start,true,"");
                    if(start>0 && char.IsLowSurrogate(book.Text[start])) start--;
                }
            }
            RefreshPage(); Notify();
        }
        internal void Reveal(Pt point) {
            if(IsVisible) return;
            var rect=Place(point);
            try {backdrop=Backdrop.Sample(rect,Native.ScaleAt(point));}
            catch(System.ComponentModel.Win32Exception) {backdrop=null;}
            catch(System.Runtime.InteropServices.ExternalException) {backdrop=null;}
            wheel=0;RefreshPage();Show();Place(point);Activate();outside.Start();liveColor.Start();
            if(shade.OpacityMask==Brushes.Transparent) UpdateGlyphMask();
        }
        System.Drawing.Rectangle Place(Pt point) {
            var area=Forms.Screen.FromPoint(point).Bounds;
            float scale=Native.ScaleAt(point);
            Width=Math.Min(PreferredWidth,area.Width/scale); Height=Math.Min(PreferredHeight,area.Height/scale);
            int w=(int)Math.Round(Width*scale),h=(int)Math.Round(Height*scale);
            int x=Math.Max(area.Left,Math.Min(point.X-w/2,area.Right-w));
            int y=Math.Max(area.Top,Math.Min(point.Y-h/2,area.Bottom-h));
            var handle=new WindowInteropHelper(this).EnsureHandle();
            SetWindowPos(handle,new IntPtr(-1),x,y,w,h,0x10);
            return new System.Drawing.Rectangle(x,y,w,h);
        }
        internal void CheckPointer(Pt p) {
            if(!IsVisible || holding) return;
            System.Drawing.Rectangle r;
            if(GetWindowRect(new WindowInteropHelper(this).Handle,out r) &&
              (p.X<r.X || p.Y<r.Y || p.X>=r.Width || p.Y>=r.Height)) Conceal();
        }
        internal void Conceal() {
            if(!IsVisible) return;
            sampleVersion++;liveColor.Stop();outside.Stop();CancelPress(); Menu(false); Hide();
            backdrop=null;shade.Background=null;shade.OpacityMask=Brushes.Transparent;
            if(Concealed!=null) Concealed();
        }
    }
}
