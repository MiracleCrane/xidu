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
        // Estimate the surface and its contrasting text separately from the same samples.
        internal static Backdrop Estimate(Bitmap bitmap,float scale,Backdrop previous=null,Rectangle? sampleArea=null) {
            var region=sampleArea??new Rectangle(0,0,bitmap.Width,bitmap.Height);
            int cell=Math.Max(12,(int)Math.Round(24*scale));
            int cols=(region.Width+cell-1)/cell, rows=(region.Height+cell-1)/cell;
            var pixels=new byte[checked(cols*rows*4)];
            var candidates=new int[cols*rows];
            var counts=new int[32768];var touched=new List<int>(81);
            int darkCells=0;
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
                        int bg=Rgb(lines,pick),candidate=0;double bestScore=0;
                        double luminance=Luminance(bg);
                        foreach(int key in touched) {
                            int rgb=((key>>10)*8+4)<<16 | (((key>>5)&31)*8+4)<<8 | ((key&31)*8+4);
                            double ratio=Contrast(luminance,Luminance(rgb));
                            // Text cores usually recur, separated from the surface by antialiasing shades.
                            if(counts[key]>=2 && counts[key]<=32 && ratio>=2.5) {
                                double score=Math.Sqrt(counts[key])*ratio;
                                if(score>bestScore){bestScore=score;candidate=rgb;}
                            }
                            counts[key]=0;
                        }
                        candidates[y*cols+x]=candidate;
                        touched.Clear();
                        int k=(y*cols+x)*4;Buffer.BlockCopy(lines,pick,pixels,k,3);pixels[k+3]=255;
                        if(pixels[k+2]*299+pixels[k+1]*587+pixels[k]*114<128000)darkCells++;
                    }
                }
            } finally {bitmap.UnlockBits(data);}
            var ink=PageInk(pixels,candidates);
            if(previous!=null && previous.columns==cols && pixels.SequenceEqual(previous.colors) && ink==previous.Ink.Color) return previous;
            var image=BitmapSource.Create(cols,rows,96,96,PixelFormats.Bgra32,null,pixels,cols*4);
            image.Freeze();
            var brush=new ImageBrush(image){Stretch=Stretch.Fill};brush.Freeze();
            var foreground=new SolidColorBrush(ink);
            foreground.Freeze();
            return new Backdrop(brush,foreground,darkCells*2>=cols*rows,pixels,cols);
        }
        static readonly double[] linear=Enumerable.Range(0,256).Select(i=>{
            double s=i/255.0;return s<=0.04045?s/12.92:Math.Pow((s+0.055)/1.055,2.4);
        }).ToArray();
        static int Rgb(byte[] b,int i){return b[i+2]<<16|b[i+1]<<8|b[i];}
        static double Luminance(int c){return .2126*linear[c>>16]+.7152*linear[(c>>8)&255]+.0722*linear[c&255];}
        static double Contrast(double a,double b){return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);}
        static System.Windows.Media.Color PageInk(byte[] background,int[] candidates) {
            // Group similar antialiased text colours so an isolated link or heading
            // does not outweigh the main body text. Blank cells supply no ink votes.
            var group=candidates.Where(c=>c!=0).GroupBy(c=>c & 0xe0e0e0)
                .OrderByDescending(g=>g.Sum(c=>Luminance(c)>.92 ? .65 : 1.0)).FirstOrDefault();
            var surfaces=new double[candidates.Length];
            for(int i=0;i<surfaces.Length;i++) surfaces[i]=Luminance(Rgb(background,4*i));
            Array.Sort(surfaces);
            double surface=surfaces[surfaces.Length/2];
            int target=surface<.179?255:0;
            int neutral=target==255?189:68;
            int r=neutral,gc=neutral,b=neutral;
            if(group!=null) {
                r=(int)group.Average(c=>c>>16);
                gc=(int)group.Average(c=>(c>>8)&255);
                b=(int)group.Average(c=>c&255);
            }
            while(Contrast(surface,Luminance(r<<16|gc<<8|b))<4.5) {
                int bias=target==255?3:0;
                r=(3*r+target+bias)/4;
                gc=(3*gc+target+bias)/4;
                b=(3*b+target+bias)/4;
            }
            return System.Windows.Media.Color.FromRgb((byte)r,(byte)gc,(byte)b);
        }
    }
}
