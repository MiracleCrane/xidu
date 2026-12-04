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
        internal readonly System.Windows.Media.Color Surface;
        internal readonly bool Dark;
        readonly byte[] colors;
        readonly int columns;
        [ThreadStatic] static byte[] scratchCounts;
        [ThreadStatic] static int[] scratchTouched;
        Backdrop(Brush fill,System.Windows.Media.Color surface,byte[] colors,int columns) {
            Fill=fill;Surface=surface;Dark=IsDark(surface);this.colors=colors;this.columns=columns;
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
            var counts=scratchCounts??(scratchCounts=new byte[32768]);
            var touched=scratchTouched??(scratchTouched=new int[81]);
            int width=region.Width,height=region.Height;
            var data=bitmap.LockBits(region,System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try {
                IntPtr scan0=data.Scan0;
                int rawStride=data.Stride;
                for(int y=0;y<rows;y++) {
                    int y0=y*height/rows,y1=(y+1)*height/rows;
                    for(int x=0;x<cols;x++) {
                        int x0=x*width/cols,x1=(x+1)*width/cols,best=0,pick=0,touchedCount=0;
                        for(int j=0;j<9;j++) for(int i=0;i<9;i++) {
                            int sy=y0+(2*j+1)*(y1-y0)/18;
                            int sx=x0+(2*i+1)*(x1-x0)/18;
                            int px=Marshal.ReadInt32(scan0,sy*rawStride+sx*4);
                            int b=px&255, g=(px>>8)&255, r=(px>>16)&255;
                            int key=((r>>3)<<10)|((g>>3)<<5)|(b>>3);
                            byte c=counts[key];
                            if(c==0) touched[touchedCount++]=key;
                            counts[key]=++c;
                            if(c>best){best=c;pick=px;}
                        }
                        for(int t=0;t<touchedCount;t++) counts[touched[t]]=0;
                        int k=(y*cols+x)*4;
                        pixels[k]=(byte)(pick&255);
                        pixels[k+1]=(byte)((pick>>8)&255);
                        pixels[k+2]=(byte)((pick>>16)&255);
                        pixels[k+3]=255;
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
            return new Backdrop(brush,surface,pixels,cols);
        }
        static int Rgb(byte[] b,int i){return b[i+2]<<16|b[i+1]<<8|b[i];}
        static bool IsDark(System.Windows.Media.Color color) {
            return 299*color.R+587*color.G+114*color.B<128000;
        }
        internal static System.Windows.Media.Color PageInk(System.Windows.Media.Color surface,int clarity) {
            int toward=IsDark(surface)?255:0;
            return System.Windows.Media.Color.FromRgb(Nudge(surface.R,toward,clarity),Nudge(surface.G,toward,clarity),Nudge(surface.B,toward,clarity));
        }
        static byte Nudge(byte channel,int toward,int clarity) {
            return (byte)Math.Round(channel+clarity/100.0*(toward-channel));
        }
    }
}
