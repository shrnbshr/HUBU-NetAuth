// The glyph is authored at 100 units. Windows uses the small drawings for notification icons.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class IconArt {
    static Color Ink(string hex) => (Color)ColorConverter.ConvertFromString("#"+hex);
    static LinearGradientBrush Gradient(double x1, double y1, double x2, double y2, params string[] colors) {
        var fill = new LinearGradientBrush {
            MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x1,y1),
            EndPoint = new Point(x2,y2), ColorInterpolationMode = ColorInterpolationMode.SRgbLinearInterpolation
        };
        for (int i=0; i<colors.Length; i++) fill.GradientStops.Add(new GradientStop(Ink(colors[i]),(double)i/(colors.Length-1)));
        return fill;
    }

    static void Draw(DrawingContext d, int size) {
        bool tiny = size <= 24;
        Geometry tile = Geometry.Parse(
            "M50,0 C90,0 100,6 100,48 L100,52 C100,94 91,100 50,100 C9,100 0,94 0,52 L0,48 C0,6 10,0 50,0 Z");
        d.PushClip(tile);
        d.DrawRectangle(Gradient(12,0,65,94,"1BCBBC","00868C","014064"),null,new Rect(0,0,100,100));
        if (!tiny) {
            d.DrawGeometry(Gradient(0,0,100,55,"58FFFFFF","00FFFFFF"),null,
                Geometry.Parse("M0,56 Q39,58 61,21 Q72,3 109,5 L109,-4 L0,-4Z"));
            d.DrawGeometry(Gradient(4,67,86,62,"006AADDB","A424DFC6"),null,
                Geometry.Parse("M0,84 Q18,71 47,70 Q66,72 80,61 Q94,51 100,53 L100,110 L0,110 Z"));
        }
        // The bottom two curves are lake ripples. Keep just one silhouette on the taskbar.
        d.DrawGeometry(Gradient(10,62,50,99,"9CFDE3","24D9C3","00A4B9"),null,
            Geometry.Parse(tiny
                ? "M0,68 C36,53 58,94 100,65 L100,100 L0,100Z"
                : "M0,66 C33,49 53,96 100,64 L100,100 L0,100Z"));
        if (!tiny)
            d.DrawGeometry(Gradient(0,98,89,81,"01889B","00B5BC","78FFE1"),null,
                Geometry.Parse("M0,84 Q22,70 51,83 Q85,97 100,76 L100,100 L0,100Z"));
        var pen = new Pen(Brushes.White,tiny ? 10.5 : 9.0) {
            StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round
        };
        d.DrawGeometry(null,pen,Geometry.Parse(tiny ? "M18,31 Q50,3 82,31" : "M20,33 Q50,6 80,33"));
        d.DrawGeometry(null,pen,Geometry.Parse(tiny ? "M32,45 Q50,30 68,45" : "M32,46 Q50,30 68,46"));
        double r=tiny?8.3:7.8;
        d.DrawEllipse(Gradient(45,54,49,68,"FFF8AA","FFB342"),null,new Point(50,tiny?60:59.5),r,r);
        d.Pop();
        if(!tiny) d.DrawGeometry(null,new Pen(Gradient(0,0,0,100,"65FFFFFF","28004362"),1.0),tile);
    }

    static byte[] Render(int size) {
        // Supersample in premultiplied space to keep translucent edges clean on both themes.
        int n=size<=64 ? 8 : 4, width=size*n;
        var drawing=new DrawingVisual();
        using(var d=drawing.RenderOpen()){
            d.PushTransform(new ScaleTransform(width/100.0,width/100.0));
            Draw(d,size);
            d.Pop();
        }
        var target=new RenderTargetBitmap(width,width,96,96,PixelFormats.Pbgra32);
        target.Render(drawing);
        byte[] pixels=new byte[width*width*4], result=new byte[size*size*4];
        target.CopyPixels(pixels,width*4,0);
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)for(int c=0;c<4;c++){
            int sum=0;
            for(int sy=0;sy<n;sy++)for(int sx=0;sx<n;sx++)
                sum+=pixels[((y*n+sy)*width+x*n+sx)*4+c];
            result[(y*size+x)*4+c]=(byte)((sum+n*n/2)/(n*n));
        }
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,result,size*4)));
        using(var s=new MemoryStream()){encoder.Save(s);return s.ToArray();}
    }

    [STAThread] static void Main(){
        int[] sizes={16,20,24,28,32,40,48,64,96,128,256};
        var frames=Array.ConvertAll(sizes,Render);
        using(var data=new MemoryStream())
        using(var ico=new BinaryWriter(data)){
            ico.Write((short)0);ico.Write((short)1);ico.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                ico.Write((byte)sizes[i]);ico.Write((byte)sizes[i]);ico.Write((short)0);
                ico.Write((short)1);ico.Write((short)32);ico.Write(frames[i].Length);ico.Write(offset);
                offset+=frames[i].Length;
                File.WriteAllBytes("obj/icon-"+sizes[i]+".png",frames[i]);
            }
            foreach(var frame in frames)ico.Write(frame);
            File.WriteAllBytes("hubu.ico",data.ToArray());
        }
    }
}
