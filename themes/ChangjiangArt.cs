// Changjiang campus. Original, offline vector source for the two 2x overview resources.
// Rebuild both JPEGs on Windows with ./build.ps1 -ChangjiangArt.
// All coordinates are in the same 880 by 302 space as the default landscape.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class ChangjiangArt {
    const int W=880,H=302;
    const double Mid=668;
    readonly bool night;
    readonly Random random=new Random(387);
    DrawingContext d;
    ChangjiangArt(bool night){this.night=night;}
    double R(double a,double b)=>a+(b-a)*random.NextDouble();
    static double Clamp(double f)=>Math.Max(0,Math.Min(f,1));
    static double Ease(double f){f=Clamp(f);return f*f*(3-2*f);}
    static byte Byte(double v)=>(byte)Math.Max(0,Math.Min(v+.5,255));
    static Color RGB(int v)=>Color.FromRgb((byte)(v>>16),(byte)(v>>8),(byte)v);
    Color C(int day,int dark)=>RGB(night?dark:day);
    static Color Mix(Color a,Color b,double f){
        f=Clamp(f);
        return Color.FromRgb(Byte(a.R+(b.R-a.R)*f),Byte(a.G+(b.G-a.G)*f),Byte(a.B+(b.B-a.B)*f));
    }
    static Color Alpha(Color a,double opacity){a.A=Byte(opacity*255);return a;}
    static SolidColorBrush Ink(Color color){
        var b=new SolidColorBrush(color);b.Freeze();return b;
    }
    void Rect(Color c,double x,double y,double w,double h)=>d.DrawRectangle(Ink(c),null,new Rect(x,y,w,h));
    void Disk(Color c,double x,double y,double r)=>d.DrawEllipse(Ink(c),null,new Point(x,y),r,r);
    void Glow(Color c,double x,double y,double r,double k){
        var b=new RadialGradientBrush(Alpha(c,k),Alpha(c,0));
        d.DrawEllipse(b,null,new Point(x,y),r,r);
    }
    void Draw(Color color,double stroke,params double[] p){
        bool fill=stroke==0;
        var shape=new StreamGeometry();
        using(var s=shape.Open()){
            s.BeginFigure(new Point(p[0],p[1]),fill,fill);
            for(int i=2;i<p.Length;i+=2)s.LineTo(new Point(p[i],p[i+1]),true,true);
        }
        shape.Freeze();
        d.DrawGeometry(fill?Ink(color):null,fill?null:new Pen(Ink(color),stroke){LineJoin=PenLineJoin.Round},shape);
    }
    void Shape(Color c,params double[] p)=>Draw(c,0,p);
    void Sky(){
        var high=C(0xA6D2F1,0x102647);
        var low=C(0xF9F5E5,0x587C9C);
        d.DrawRectangle(new LinearGradientBrush(high,low,90),null,new Rect(0,0,W,225));
        Rect(C(0x618B73,0x152D41),0,220,W,H-220);
        for(int i=0;i<64;i++){
            double x=R(262,880),y=R(3,148),w=R(14,85),h=R(.3,2.1),opacity=R(.12,.45);
            if(night)Disk(Alpha(RGB(0xF8FCFF),opacity*1.8),x,y,h*.38);
            else Shape(Alpha(RGB(0xFFFDFC),opacity),x,y,x+.6*w,y-h,x+w,y);
        }
        // Low horizontal cloudbanks leave the centre of the vista open.
        foreach(var cloud in new[]{new[]{377,67,78},new[]{583,83,122},new[]{729,58,144},
                                    new[]{398,122,116},new[]{631,95,87},new[]{770,107,139}}){
            double x=cloud[0],y=cloud[1],w=cloud[2];
            Shape(Alpha(C(0xFFFDFA,0xABBFD8),night?.075:.53),x,y,x+.28*w,y-2,x+.39*w,y-1.8,
                x+.57*w,y-4,x+.68*w,y-1.6,x+.87*w,y-.8,x+w,y+1,x+.58*w,y+1.7);
        }
        double sx=481,sy=90;
        Glow(C(0xFFECB4,0xB9E8FF),sx,sy,51,.67);
        Disk(C(0xFFC17C,0xFFF4D5),sx,sy,23.5);
        foreach(var bird in new[]{new[]{555.0,76,.92},new[]{582.0,62,.6},new[]{568.0,84,.42},
                                    new[]{795.0,39,.55},new[]{780.0,47,.36}}){
            double x=bird[0],y=bird[1],k=bird[2];
            Draw(C(0x417085,0xBAD8F0),1.3*k,x-10*k,y-3*k,x-5*k,y-3*k,x,y,x+5*k,y-5*k,x+9*k,y-6*k);
        }
    }
    void Horizon(){
        for(int i=0;i<65;i++){
            double x=300+i*9+R(-3,4),w=R(6,18),t=R(148,171)+Math.Sin(x*.036)*4;
            var face=Mix(C(0xC3DCE3,0x365372),C(0x97BFD5,0x1B3655),R(.05,.7));
            Rect(face,x,t,w,55);
            Rect(Mix(face,C(0xF3E7CE,0x5B7284),.32),x,t,w*.24,55);
            Rect(face,x+w*.4,t-1.5,w*.46,2);
            for(int j=0;j<7;j++){
                if(R(0,1)>.78)Rect(Alpha(C(0xE8F5F8,0xFFD09A),.62),x+w*.44,t+3+j*4,w*.39,.68);
            }
        }
        for(int i=0;i<96;i++)Disk(Mix(C(0x80AFA1,0x203D50),C(0xACCBC1,0x325062),R(0,.7)),R(295,900),R(174,186),R(4,11));
        // Low, muted brick neighbour to the left of the white building.
        Block(357,166,74,5,false);
        Block(427,147,105,6,true);
        Block(810,170,52,3,false);
        Block(856,162,48,4,false);
        Rect(C(0x659472,0x173446),0,193,880,47);
        for(int i=0;i<130;i++){
            double x=R(280,885),r=R(4,13);
            Tree(x,195-r,r,0);
        }
    }
    void Block(double x,double y,int w,int floors,bool brick){
        double height=floors*7+5;
        var wall=brick?C(0xBC7F6A,0x654C4C):C(0xCBDBD8,0x475C70);
        Rect(wall,x,y,w,height);
        Rect(Mix(wall,C(0x425A69,0x0D2440),.25),x+w*.82,y,w*.18,height);
        Rect(C(0xE1DFD3,0x48607A),x-1,y-1,w+2,2);
        Rect(C(0x9DAFB6,0x273D54),x+7,y-4,w*.38,3);
        Rect(C(0x7895A3,0x21374A),x,y+1,w,1);
        for(int i=0;i<floors;i++)
        for(int j=0;j<w/7;j++){
            bool lit=R(0,1)>.78;
            Rect(C(0x627F90,lit?0xF5C078:0x1C344B),x+2+j*7,y+3+i*7,4,3.8);
            if(brick && j%3==1)Rect(C(0xE7CBB1,0x987666),x+1+j*7,y+2+i*7,.7,7);
        }
    }

    // Draw the two academic wings in opposing perspective. The upper bridge and
    // the glazed entrance leave a view through the middle to the distant skyline.
    void Building(){
        Color stone=C(0xFDF9E9,0x8EA8BC),cool=C(0xDCE8E9,0x67869E);
        Color shadow=C(0x899FA7,0x253C58),glass=C(0x4D7789,0x102B45);
        Rect(shadow,646,137,44,10);
        Rect(stone,645,132,46,12);
        for(int n=0;n<10;n++){
            Rect(C(0x6A8995,n%4==1?0xFFCF84:0x234160),647+4.5*n,134,2.1,7.7);
            Rect(cool,647+4.5*n,144,1.7,3);
        }
        Rect(cool,646,146,44,1.4);
        for(int side=0;side<2;side++){
            bool left=side==0;
            d.PushTransform(new TranslateTransform(Mid,0));
            if(!left)d.PushTransform(new ScaleTransform(-1,1));
            Color face=left?cool:stone;
            Color end=left?stone:cool;
            Color trim=Mix(stone,cool,.42);
            Shape(shadow,-132,181,-24,167,-24,184,-132,206);
            Shape(C(0x7D8281,0x2A3642),-94,188,-25,175,-25,186,-94,208);
            for(int i=0;i<10;i++){
                double x=-94+i*7.1;
                double y=195-1.7*i;
                Rect(glass,x,y,3.6,8.5);
            }
            // The recessed stairwell on the outer end is the signature silhouette.
            Shape(end,-135,115,-94,112,-94,197,-135,193);
            var recess=left?C(0x708188,0x2A445D):C(0x698294,0x1A354F);
            Shape(recess,-132,119,-96,116,-96,192,-132,189);
            Shape(Alpha(C(0x394B5A,0x061A31),.45),-132,119,-96,116,-96,122,-129,124,-129,188,-132,189);
            for(int i=0;i<6;i++){
                double y=124+i*11.2;
                var step=left?C(0xFFFBEC,0xB4C7D2):C(0xEDEEE7,0xA4BBCB);
                bool flip=(i&1)==1;
                d.PushTransform(new TranslateTransform(flip?-95:-132,y));
                if(flip)d.PushTransform(new ScaleTransform(-1,1));
                double[] edges={0,3,6,3,12,-1.6,31,-1.6,37,-6};
                d.PushTransform(new TranslateTransform(0,1.9));
                Draw(Alpha(C(0x324353,0x122233),.5),2.6,edges);
                d.Pop();
                Draw(step,2.3,edges);
                Draw(Mix(recess,step,.45),.7,1,.3,5,.3,11.5,-4.3,31,-4.3);
                if(night){
                    Glow(RGB(0xF7AB59),15,1,6,.45);
                    Disk(RGB(0xFFE5A1),15,.2,.65);
                }
                if(flip)d.Pop();
                d.Pop();
            }
            // Inner facade. The bays narrow towards the middle and the spandrels
            // follow the same vanishing direction as both edges.
            Shape(face,-94,112,-19,132,-19,178,-94,197);
            double X(double f)=>-94+75*f;
            double Y(double f,double t)=>112+20*f+(85-39*f)*t;
            double Depth(double f)=>1.73*f/(1+.73*f);
            void Bay(Color c,double a,double b,double h,double j){
                Shape(c,X(a),Y(a,h),X(b),Y(b,h),X(b),Y(b,j),X(a),Y(a,j));
            }
            for(int j=0;j<23;j++){
                double a=Depth(.055+.039*j);
                double b=Depth(.073+.039*j);
                Bay(shadow,a,b,.044,.144);
            }
            for(int row=0;row<5;row++){
                double t=.181+row*.159;
                Bay(Mix(face,shadow,.42),.065,.964,t,t+.124);
                for(int i=0;i<11;i++){
                    double a=Depth(.048+.083*i),b=Depth(.112+.083*i);
                    bool lit=R(0,1)>(row==2?.50:.69);
                    var pane=Mix(glass,C(0x87AEBC,0x436B8F),R(.02,.86));
                    if(night && lit)pane=Mix(RGB(0xCC9060),RGB(0xFFD996),.55+.41*Math.Sin(row*8+i));
                    Bay(pane,a,b,t,t+.096);
                    Bay(Mix(face,shadow,.16),b,Depth(.128+.083*i),t-.005,t+.13);
                    if(i<5)Bay(Mix(pane,face,.53),a+.51*(b-a),a+.56*(b-a),t,t+.096);
                    Bay(Alpha(night && lit?RGB(0xF7AC58):shadow,.4),a,b,t+.092,t+.123);
                }
            }
            Bay(trim,.97,1.0,0,1);
            Draw(Alpha(stone,.88),1.05,-135,115,-94,112,-19,132);
            Draw(end,2.3,-134,115,-134,192);
            Draw(Mix(shadow,recess,.73),1,-135,193,-94,197,-19,178);
            if(!left)d.Pop();
            d.Pop();
        }
        // Both short flights of steps are visible on either side of the atrium.
        Color stepStone=C(0xD8DDD5,0x57667B);
        for(int i=0;i<6;i++){
            Rect(i%2==0?stepStone:shadow,637-2*i,183+2*i,62+4*i,2.1);
        }
        Rect(stone,643,177,50,19);
        for(int i=0;i<11;i++)
            Rect(C(0x40687B,i<2||i==8?0x224461:0xFCD489),645+i*4.16,179,3.28,17);
        Rect(cool,660,188,16,8);
        Rect(C(0x274859,0xFFDB93),661,189,14,7);
        Rect(shadow,667.6,189,1,7);
        Rect(stone,642,176,52,2.2);
        if(night)Glow(RGB(0xF2B970),668,191,23,.26);
    }

    // Reuse the default panorama's rounded, layered silhouettes at three depths.
    void Tree(double x,double y,double r,int z){
        var baseTone=z==0?C(0x48867A,0x17394A):z==1?C(0x226958,0x112D40):C(0x164F55,0x0F2236);
        var light=z==0?C(0xA2BE91,0x386272):z==1?C(0xB1CB6D,0x347065):C(0x74A863,0x2B5758);
        double tone=R(-.11,.16);
        Draw(C(0x476E56,0x112B3A),Math.Max(.6,r*.105),x,y,x,y+r*1.6);
        Disk(Mix(baseTone,light,.3+tone),x,y,r*.75);
        for(int i=0;i<56;i++){
            double a=R(0,Math.PI*2),s=R(.1,.9),dx=Math.Sin(a)*s,dy=Math.Cos(a)*s;
            double amount=.36-.46*(dy+dx*.39)+tone+R(-.19,.15);
            Disk(Mix(baseTone,light,amount),x+dx*r,y+dy*r,r*R(.15,.37));
        }
    }
    void Court(){
        var path=C(0xF1E9D7,0x4A647A);
        var grass=C(0x89B36B,0x1B4749);
        Shape(grass,530,216,634,194,706,194,807,218,810,266,530,266);
        Shape(path,564,247,634,195,702,195,769,247);
        Shape(grass,594,245,654,203,682,203,741,245);
        Shape(C(0x689960,0x1C4246),606,236,654,203,682,203,700,216,677,210,658,210);
        Rect(path,600,228,135,4.3);
        Rect(C(0x9EA8A1,0x334A5A),612,232,92,.9);
        Shape(C(0x657A80,0x162E44),658,233,689,233,721,279,665,279);
        Draw(path,1.3,689,233,721,279);
        for(int i=0;i<40;i++){
            double x=R(386,879);
            if(x<578 || x>753)Tree(x,R(202,219),R(5,12),1);
        }
        foreach(var pos in new[]{new[]{603,202,6},new[]{624,194,4},new[]{628,211,6},new[]{727,204,7},new[]{713,192,4},new[]{739,209,5}}){
            Draw(Alpha(C(0x335F52,0x123045),.42),2.8,pos[0]-1,pos[1]+pos[2]*1.6,pos[0]+pos[2]*2.3,pos[1]+pos[2]*2);
            Tree(pos[0],pos[1],pos[2],1);
        }
        foreach(int x in new[]{636,703}){
            Draw(C(0x657570,0x1E3843),1,x,213,x,200);
            Disk(C(0x5F7982,0x162D40),x,200,1.85);
            if(night){
                Glow(RGB(0xFFCA78),x,201,9,.47);
                Glow(RGB(0xFFBA64),x,213,12,.25);
            }
            Disk(C(0xFFF8E1,0xFFDA88),x,200,1.35);
        }
        // The scene is viewed over treetops rather than along an avenue.
        foreach(var t in new[]{new[]{370,213,26},new[]{406,210,32},new[]{453,205,15},new[]{483,211,17},
                new[]{527,192,19},new[]{545,222,23},new[]{584,225,16},new[]{795,217,19},
                new[]{820,193,21},new[]{851,186,30},new[]{892,150,37}})
            Tree(t[0],t[1],t[2],1);
        for(int i=0;i<36;i++){
            double x=R(320,910);
            double top=196+39*Math.Exp(-Math.Pow((x-665)/95,2))+11*Math.Sin(x/20);
            double r=R(17,33);
            Tree(x,top+r+R(-8,8),r,1);
        }
        for(int i=0;i<45;i++)Tree(255+i*15,275+R(-7,10),R(15,29),2);
        for(int i=0;i<20;i++){
            double x=325+i*30+R(-6,6),r=R(26,48);
            Tree(x,240+r+16*Math.Sin(x/39)+R(-8,13),r,2);
        }
    }
    void Paint(){
        var surface=new DrawingVisual();
        using(d=surface.RenderOpen()){
            Sky();Horizon();Building();Court();
        }
        const int scale=2;
        var bmp=new RenderTargetBitmap(W*scale,H*scale,96*scale,96*scale,PixelFormats.Pbgra32);
        bmp.Render(surface);
        int stride=bmp.PixelWidth*4;
        byte[] pixels=new byte[stride*bmp.PixelHeight];
        bmp.CopyPixels(pixels,stride,0);
        // Atmospheric haze leaves the status labels legible. Day and night use the
        // same geometry and a single, restrained layer of print grain.
        Color paper=C(0xE9F4FB,0x112942);
        int[] tint={paper.B,paper.G,paper.R};
        for(int x=0;x<bmp.PixelWidth;x++){
            double t=Ease((x/(double)scale-275)/254);
            for(int y=0;y<bmp.PixelHeight;y++){
                double grain=R(-3.3,3.3)+R(-1.65,1.65);
                int q=y*stride+x*4;
                for(int i=0;i<3;i++)pixels[q+i]=Byte(pixels[q+i]*t+tint[i]*(1-t)+grain);
                pixels[q+3]=255;
            }
        }
        var image=BitmapSource.Create(bmp.PixelWidth,bmp.PixelHeight,96,96,PixelFormats.Bgr32,null,pixels,stride);
        var jpg=new JpegBitmapEncoder{QualityLevel=96};
        jpg.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create("changjiang-"+(night?"night":"day")+".jpg"))jpg.Save(file);
    }
    [STAThread] public static void Main(){
        new ChangjiangArt(false).Paint();
        new ChangjiangArt(true).Paint();
    }
}
