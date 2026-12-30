using System;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Hubu {
internal partial class App {
    // Reuse the two native bitmap resources across switches. Never write a window capture to disk.
    readonly BitmapSource day = LoadImage("day.png"), night = LoadImage("night.png");
    bool? isDark;
    bool keyboardAction;
    int coverGeneration;

    static readonly string[] tokens={"Paper","Ink","Muted","Soft","Line","Accent","Solid","Off","Ghost","Active","Warn","TrayHover"};
    static readonly string[] darkPalette="11232B E7F5F1 AFC6CE 1C333D 304B55 77E0C7 08796D 647983 274853 204943 FFBB73 223E47".Split(' ');
    static readonly string[] lightPalette="FFFFFF 123E42 506972 F2F7F8 DAE7E8 006A60 05796F 91A6AD FAFFFF DDF4EE C47726 E5F3F0".Split(' ');
    static BitmapSource LoadImage(string id){
        using(var stream=Resource(id)){
            var bitmap=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            bitmap.Freeze();
            return bitmap;
        }
    }
    static bool SystemDark(){
        const string path=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        try{return Convert.ToInt32(Registry.GetValue(path,"AppsUseLightTheme",1)??1)==0;}
        catch{return false;}
    }

    // Start on the NEXT composition tick. Seeking to the previous tick includes time the
    // window spent idle and can skip the first frames after a pause.
    sealed class Curve : IEasingFunction {
        readonly KeySpline spline;
        internal Curve(double x1,double y1,double x2,double y2){
            spline=new KeySpline(x1,y1,x2,y2);
            spline.Freeze();
        }
        public double Ease(double time)=>spline.GetSplineProgress(time);
    }
    static readonly Curve Out=new Curve(.23,1,.32,1);
    static readonly Curve Glide=new Curve(.77,0,.175,1);
    static readonly Curve Blend=new Curve(.25,.1,.25,1);
    static readonly DependencyProperty Alpha=UIElement.OpacityProperty, X=TranslateTransform.XProperty;
    static void To(DependencyObject target,DependencyProperty property,double end,
                            int ms,IEasingFunction ease,Action done=null){
#if TEST
        ms*=SlowMotion;
#endif
        var animate=(IAnimatable)target;
        double start=(double)target.GetValue(property);
        if(ms<=0 || Math.Abs(start-end)<.0001){
            animate.BeginAnimation(property,null);
            target.SetValue(property,end);
            done?.Invoke();
            return;
        }
        var motion=new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){EasingFunction=ease};
        motion.Completed+=(s,e)=>{
            if(Math.Abs((double)target.GetValue(property)-end)>.0001)return;
            target.SetValue(property,end);
            animate.BeginAnimation(property,null);
            done?.Invoke();
        };
        animate.BeginAnimation(property,null);
        target.SetValue(property,start);
        animate.BeginAnimation(property,motion,HandoffBehavior.SnapshotAndReplace);
    }
    bool Animate=>!keyboardAction && w.IsVisible && w.WindowState!=WindowState.Minimized && !SystemParameters.HighContrast;
#if TEST
    static bool Movement=>TestMotion ?? SystemParameters.ClientAreaAnimation;
#else
    static bool Movement=>SystemParameters.ClientAreaAnimation;
#endif

    // The accent labels are clipped by the same transform that slides the selection.
    // Text outside the moving highlight stays in the resting style, even on a reversal.
    static StackPanel SegmentLabel(Button button,int size){
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,
                               VerticalAlignment=VerticalAlignment.Center};
        if(button.Tag is string glyph){
            row.Children.Add(new TextBlock{FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize=size,Text=glyph,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center});
        }
        row.Children.Add(new TextBlock{Text=AutomationProperties.GetName(button),VerticalAlignment=VerticalAlignment.Center});
        return row;
    }
    sealed class AccentLayer : UniformGrid {
        // Each real button already exposes its name. This second pass is visual only.
        sealed class PaintPeer : FrameworkElementAutomationPeer {
            public PaintPeer(FrameworkElement element) : base(element){}
            protected override bool IsControlElementCore()=>false;
            protected override bool IsContentElementCore()=>false;
            protected override System.Collections.Generic.List<AutomationPeer> GetChildrenCore()=>null;
        }
        protected override AutomationPeer OnCreateAutomationPeer()=>new PaintPeer(this);
    }
    void PrepareStrip(string id){
        var strip=Find<Grid>(id+"Strip");
        var pill=Find<Border>(id+"Pill");
        var slide=new TranslateTransform();
        pill.RenderTransform=slide;
        double inset=id=="Nav"?0:1;
        var rect=new Rect(2+inset,inset,pill.Width-2*inset,strip.Height-2*inset);
        var overlay=new AccentLayer{Rows=1,IsHitTestVisible=false,
            Clip=new RectangleGeometry(rect,9-inset,9-inset){Transform=slide}};
        overlay.SetResourceReference(Panel.BackgroundProperty,id=="Nav"?"Active":"Paper");
        overlay.SetResourceReference(TextElement.ForegroundProperty,"Accent");
        TextElement.SetFontWeight(overlay,FontWeights.DemiBold);
        foreach(Button button in ((UniformGrid)strip.Children[1]).Children){
            button.Content=SegmentLabel(button,id=="Nav"?16:14);
            overlay.Children.Add(SegmentLabel(button,id=="Nav"?16:14));
        }
        strip.Children.Add(overlay);
    }
    void SelectStrip(string id,int selected,int count,bool move){
        Grid strip=Find<Grid>(id+"Strip");
        var pill=Find<Border>(id+"Pill");
        double dest=strip.Width/count*selected;
        var slide=(TranslateTransform)pill.RenderTransform;
        To(slide,X,dest,move && Movement ? (id=="Nav"?235:200) : 0,Glide);
        for(int i=0;i<count;i++){
            var button=B(id+(id=="Sec"?intervals[i]:i));
            AutomationProperties.SetItemStatus(button,i==selected?"已选择":"");
        }
    }
    void Intervals()=>SelectStrip("Sec",Array.IndexOf(intervals,opt.Seconds),intervals.Length,Animate && page==3);
    void Dot()=>Find<System.Windows.Shapes.Ellipse>("Dot").Fill=ColorOf(connected?"Accent":"Warn");

    void StopPulse(){
        var wave=Find<FrameworkElement>("CheckPulse");
        wave.BeginAnimation(Alpha,null);
        wave.RenderTransform=Transform.Identity;
    }
    void Pulse(){
        if(!connected || page!=0 || !w.IsVisible || w.WindowState==WindowState.Minimized ||
           !Movement || SystemParameters.HighContrast)return;
        var wave=Find<FrameworkElement>("CheckPulse");
        if(wave.Opacity>0)return;
        // A single wave outlives a fast request. The dot and its resting halo never change.
        int duration=720;
#if TEST
        duration*=SlowMotion;
#endif
        var scale=new ScaleTransform();
        wave.RenderTransform=scale;
        var expand=new DoubleAnimation(1,1.9,TimeSpan.FromMilliseconds(duration)){
            EasingFunction=Blend,FillBehavior=FillBehavior.Stop
        };
        var fade=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(.34,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration/6)),Out));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(duration))));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,expand);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,expand);
        wave.BeginAnimation(Alpha,fade);
    }

    void EndCover(){
        coverGeneration++;
        var layer=Find<Image>("ThemeCover");
        layer.Visibility=Visibility.Collapsed;
        layer.BeginAnimation(Alpha,null);
        layer.Opacity=1;
        layer.OpacityMask=null;
        layer.Source=null;
    }

    BitmapSource CaptureSurface(Grid root){
        // Render only the app client area, at its monitor DPI. A second click captures the
        // in-progress blend rather than jumping back to a completed theme.
        var dpi=VisualTreeHelper.GetDpi(root);
        double scale=Math.Min(2.5,Math.Max(1,dpi.DpiScaleX));
        int x=(int)Math.Round(root.ActualWidth*scale), y=(int)Math.Round(root.ActualHeight*scale);
        if(x<1||y<1)return null;
        var frame=new RenderTargetBitmap(x,y,96*scale,96*scale,PixelFormats.Pbgra32);
        frame.Render(root);
        frame.Freeze();
        return frame;
    }
    void Reveal(BitmapSource old,Point center,Size bounds){
        var layer=Find<Image>("ThemeCover");
        int generation=++coverGeneration;
        Action finish=()=>{if(coverGeneration==generation)EndCover();};
        layer.Source=old;
        layer.Visibility=Visibility.Visible;
        if(!Movement){
            To(layer,Alpha,0,150,Blend,finish);
            return;
        }
        // A soft moving edge preserves text contrast in both palettes.
        double rx=Math.Max(center.X,bounds.Width-center.X),ry=Math.Max(center.Y,bounds.Height-center.Y);
        const double softEdge=.92;
        double end=(Math.Sqrt(rx*rx+ry*ry)+2)/softEdge;
        var zoom=new ScaleTransform(1,1,center.X,center.Y);
        var mask=new RadialGradientBrush{
            MappingMode=BrushMappingMode.Absolute,Center=center,GradientOrigin=center,
            RadiusX=1,RadiusY=1,Transform=zoom,SpreadMethod=GradientSpreadMethod.Pad
        };
        mask.GradientStops.Add(new GradientStop(Colors.Transparent,softEdge));
        mask.GradientStops.Add(new GradientStop(Colors.Black,1));
        layer.OpacityMask=mask;
        To(zoom,ScaleTransform.ScaleXProperty,end,285,Blend);
        To(zoom,ScaleTransform.ScaleYProperty,end,285,Blend,finish);
    }
    internal void Theme(int choice){
        bool dark=choice==2 || (choice==0 && SystemDark());
        bool change=isDark!=dark;
        bool animate=Animate && isDark.HasValue;
        var surface=Find<Grid>("Surface");
        var origin=new Point(surface.ActualWidth*.84,0);
        BitmapSource old=null;
        if(animate && change){
            if(!surface.IsArrangeValid)surface.UpdateLayout();
            var control=B("Theme"+choice);
            if(page==3)origin=control.TranslatePoint(new Point(control.ActualWidth/2,control.ActualHeight/2),surface);
            try{old=CaptureSurface(surface);}
            catch(InvalidOperationException){old=null;}
            catch(OutOfMemoryException){old=null;}
        }
        opt.Theme=choice;
        if(change){
            EndCover();
            isDark=dark;
            var palette=dark?darkPalette:lightPalette;
            for(int i=0;i<tokens.Length;i++){
                var color=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+palette[i]));
                color.Freeze();
                w.Resources[tokens[i]]=color;
                trayPanel.Resources[tokens[i]]=color;
            }
            Find<Image>("Scene").Source=dark?night:day;
            Intervals();
            if(page>=0)SelectStrip("Nav",page,4,false);
            Dot();
        }
        SelectStrip("Theme",choice,3,animate && page==3);
        if(old!=null)Reveal(old,origin,surface.RenderSize);
    }

    void Hover(Button button,bool active,bool pressed=false){
        var over=button.Template?.FindName("Over",button) as Border;
        if(over==null)return;
        To(over,Alpha,pressed ? .13 : active ? .066 : 0,keyboardAction?0:pressed?100:120,Out);
    }
    void WireButton(Button b){
        b.MouseEnter+=(s,e)=>{if(e.StylusDevice==null)Hover(b,true,b.IsPressed);};
        b.MouseLeave+=(s,e)=>Hover(b,false);
        b.PreviewMouseLeftButtonDown+=(s,e)=>Hover(b,true,true);
        b.PreviewMouseLeftButtonUp+=(s,e)=>Hover(b,b.IsMouseOver && e.StylusDevice==null);
        b.LostMouseCapture+=(s,e)=>Hover(b,b.IsMouseOver);
    }
    void WireControls(DependencyObject root){
        foreach(var child in LogicalTreeHelper.GetChildren(root)){
            if(child is Button b)WireButton(b);
            if(child is DependencyObject node)WireControls(node);
        }
    }
    static void SlideSwitch(CheckBox box,bool animate){
        box.ApplyTemplate();
        var thumb=box.Template?.FindName("Thumb",box) as FrameworkElement;
        var track=box.Template?.FindName("Track",box) as FrameworkElement;
        if(thumb==null || track==null)return;
        if(!(thumb.RenderTransform is TranslateTransform) || thumb.RenderTransform.IsFrozen)
            thumb.RenderTransform=new TranslateTransform();
        bool on=box.IsChecked==true;
        double distance=box.Name=="TrayAuto"?15:20;
        To(thumb.RenderTransform,X,on?distance:0,animate && Movement?160:0,Out);
        To(track,Alpha,on?1:0,animate?125:0,Blend);
    }
    void WireSwitch(CheckBox box){
        RoutedEventHandler change=(s,e)=>SlideSwitch(box,box.IsVisible && !keyboardAction);
        box.Checked+=change;box.Unchecked+=change;
        box.Loaded+=(s,e)=>SlideSwitch(box,false);
        SlideSwitch(box,false);
    }
    void WireMotion(Window host){
        host.PreviewKeyDown+=(s,e)=>keyboardAction=true;
        host.PreviewMouseDown+=(s,e)=>keyboardAction=false;
        host.PreviewTouchDown+=(s,e)=>keyboardAction=false;
        WireControls(host);
    }

    internal void Page(int target){
        if(target==page)return;
        if(SigningIn)CancelLogin();
        if(target!=1)selectedForLogin=null;
        bool animate=page>=0 && Animate;
        int sign=target>page?1:-1;
        int previous=page;
        page=target;
        if(previous==0)StopPulse();
        if(previous>=0)EndCover();
        Pwd.Clear();Username.Text=user;
        Text("Feedback").Text="";
        if(target==2)UpdateLogs();
        if(target==1 || previous==1)UpdateAccount();
        SelectStrip("Nav",target,4,animate);

        for(int i=0;i<4;i++){
            var item=Find<FrameworkElement>("Page"+i);
            bool enter=i==target;
            item.IsHitTestVisible=enter;
            KeyboardNavigation.SetTabNavigation(item,enter?KeyboardNavigationMode.Continue:KeyboardNavigationMode.None);
            if(!(item.RenderTransform is TranslateTransform move)){
                move=new TranslateTransform();
                item.RenderTransform=move;
            }
            bool hidden=item.Visibility!=Visibility.Visible;
            if(!animate || (!enter && hidden)){
                To(item,Alpha,enter?1:0,0,Out);To(move,X,0,0,Out);
                item.Visibility=enter?Visibility.Visible:Visibility.Hidden;
                continue;
            }
            double offset=Movement ? Find<Grid>("Pages").ActualWidth*.018*sign : 0;
            if(enter){
                if(hidden){
                    To(move,X,offset,0,Out);
                    To(item,Alpha,0,0,Out);
                    item.Visibility=Visibility.Visible;
                }
                To(move,X,0,220,Out);
                To(item,Alpha,1,180,Blend);
            }else{
                if(item.IsKeyboardFocusWithin)B("Nav"+target).Focus();
                To(move,X,-offset*.6,125,Out);
                To(item,Alpha,0,120,Out,()=>{
                    if(!item.IsHitTestVisible && item.Opacity<.001)item.Visibility=Visibility.Hidden;
                });
            }
        }
    }
}
}
