using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush=System.Windows.Media.Brush;

namespace LensReader {
    internal sealed class Backdrop {
        internal readonly Brush Fill;
        internal readonly SolidColorBrush Ink;
        internal readonly bool Dark;
        readonly byte[] colors;
        readonly int columns;
        Backdrop(Brush fill,SolidColorBrush ink,bool dark,byte[] colors,int columns) {
            Fill=fill;Ink=ink;Dark=dark;this.colors=colors;this.columns=columns;
        }

        internal static Backdrop Sample(Rectangle area,float scale) {
            using(var bitmap=new Bitmap(area.Width,area.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb)) {
                using(var graphics=Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
                return Estimate(bitmap,scale);
            }
        }
        // Each cell votes with its most frequent surface colour, filtering out sparse text.
        internal static Backdrop Estimate(Bitmap bitmap,float scale,Backdrop previous=null,Rectangle? sampleArea=null) {
            var region=sampleArea??new Rectangle(0,0,bitmap.Width,bitmap.Height);
            int cell=Math.Max(12,(int)Math.Round(24*scale));
            int cols=(region.Width+cell-1)/cell, rows=(region.Height+cell-1)/cell;
            var pixels=new byte[checked(cols*rows*4)];
            var counts=new int[32768];var touched=new List<int>(81);
            int width=region.Width,height=region.Height,stride=width*4;
            var lines=new byte[stride*9];
            var data=bitmap.LockBits(region,System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try {
                for(int y=0;y<rows;y++) {
                    int y0=y*height/rows,y1=(y+1)*height/rows;
                    for(int j=0;j<9;j++) {
                        int sy=y0+(2*j+1)*(y1-y0)/18;
                        Marshal.Copy(IntPtr.Add(data.Scan0,sy*data.Stride),lines,j*stride,stride);
                    }
                    for(int x=0;x<cols;x++) {
                        int x0=x*width/cols,x1=(x+1)*width/cols,best=0,pick=0;
                        for(int j=0;j<9;j++) for(int i=0;i<9;i++) {
                            int n=j*stride+4*(x0+(2*i+1)*(x1-x0)/18);
                            int key=((lines[n+2]>>3)<<10)|((lines[n+1]>>3)<<5)|(lines[n]>>3);
                            if(counts[key]++==0)touched.Add(key);
                            if(counts[key]>best){best=counts[key];pick=n;}
                        }
                        foreach(int key in touched) counts[key]=0;
                        touched.Clear();
                        int k=(y*cols+x)*4;Buffer.BlockCopy(lines,pick,pixels,k,3);pixels[k+3]=255;
                    }
                }
            } finally {bitmap.UnlockBits(data);}
            if(previous!=null && previous.columns==cols && pixels.SequenceEqual(previous.colors)) return previous;
            var image=BitmapSource.Create(cols,rows,96,96,PixelFormats.Bgra32,null,pixels,cols*4);
            image.Freeze();
            var brush=new ImageBrush(image){Stretch=Stretch.Fill};brush.Freeze();
            // Cluster close surface shades, then retain the hue of the largest area.
            var dominant=Enumerable.Range(0,cols*rows).Select(i=>Rgb(pixels,4*i))
                .GroupBy(c=>c & 0xf0f0f0).OrderByDescending(group=>group.Count()).First();
            var surface=System.Windows.Media.Color.FromRgb((byte)dominant.Average(c=>c>>16),
                (byte)dominant.Average(c=>(c>>8)&255),(byte)dominant.Average(c=>c&255));
            bool dark=IsDark(surface);
            var foreground=new SolidColorBrush(PageInk(surface));
            foreground.Freeze();
            return new Backdrop(brush,foreground,dark,pixels,cols);
        }
        static int Rgb(byte[] b,int i){return b[i+2]<<16|b[i+1]<<8|b[i];}
        static bool IsDark(System.Windows.Media.Color color) {
            return 299*color.R+587*color.G+114*color.B<128000;
        }
        internal static System.Windows.Media.Color PageInk(System.Windows.Media.Color surface) {
            int toward=IsDark(surface)?255:0;
            return System.Windows.Media.Color.FromRgb(Nudge(surface.R,toward),Nudge(surface.G,toward),Nudge(surface.B,toward));
        }
        static byte Nudge(byte channel,int toward) {
            return (byte)Math.Round(channel+0.22*(toward-channel));
        }
    }
}
