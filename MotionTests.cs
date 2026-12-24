using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;

namespace Hubu {
internal partial class App {
    static int SlowMotion=1;
    static bool? TestMotion;

    static void Assert(bool ok,string explanation) {
        if(!ok)throw new Exception(explanation);
    }

    static void SaveView(FrameworkElement view,string name,int width=880,int height=636){
        var bounds=new Rect(0,0,width,height);
        view.Measure(bounds.Size);
        view.Arrange(bounds);
        view.UpdateLayout();
        var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bmp.Render(view);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create("obj/"+name+".png"))png.Save(f);
    }
    internal void RenderTray(int choice){
        Assert(trayAuto.IsChecked==opt.Auto,"tray toggle");
        Assert(trayPanel.Resources["Paper"]==w.Resources["Paper"],"palette mismatch");
        SaveView((FrameworkElement)trayPanel.Content,"tray"+choice,(int)trayPanel.Width,(int)trayPanel.Height);
        foreach(var a in new[]{new Drawing.Rectangle(0,0,1920,1040),new Drawing.Rectangle(-1440,40,1440,860)})
        foreach(var pt in new[]{new Drawing.Point(a.Right-13,a.Bottom+22),new Drawing.Point(a.Left,a.Top-9),
                                 new Drawing.Point(a.Left+15,a.Bottom-8),new Drawing.Point(a.Right+5,a.Top+10)})
        foreach(int scale in new[]{100,125,150,200}){
            var size=new Drawing.Size(244*scale/100,256*scale/100);
            var pos=MenuLocation(a,pt,size.Width,size.Height);
            Assert(a.Contains(new Drawing.Rectangle(pos,size)),"menu extends past working area");
        }
        var browser=openBrowser;
        try{
            string target=null;
            openBrowser=url=>target=url;
            TestClick(B("Profile"));
            Assert(B("Profile").IsEnabled && target=="https://github.com/shrnbshr" && (string)B("Profile").ToolTip==target,"wrong author link");
            TestClick(B("Repo"));
            Assert(B("Repo").IsEnabled && target=="https://github.com/shrnbshr/HUBU-NetAuth" && (string)B("Repo").ToolTip==target,"wrong repository link");
            Console.WriteLine("Passed: GitHub author and repository buttons, theme "+choice);
        }finally{openBrowser=browser;}
        Assert(Text("AuthorText").Text.Contains("shrnbshr") && Text("VersionText").Text=="V1.0.0","author or version mismatch");
    }
    static void TestClick(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
    static void PrepareTestWindow(Window window){
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-14000;window.Top=-14000;window.Opacity=0;window.ShowInTaskbar=false;window.ShowActivated=false;
    }
    static void Trace(string line){Console.WriteLine(line);}
    internal static void ExerciseMotion(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var ui=new App(true);
        PrepareTestWindow(ui.w);PrepareTestWindow(ui.trayPanel);
        ui.w.Width=880;ui.w.Height=636;
        ui.Theme(1);ui.w.Show();
        app.Dispatcher.BeginInvoke(new Action(async ()=>{
            try{
                await ui.CheckMotion();
                Trace("Passed: transitions, interruption, inactive page input, reduced motion, footer and tray");
            }catch(Exception e){
                Console.WriteLine(e.ToString());
                Environment.ExitCode=1;
            }finally{
                ui.trayPanel.Close();ui.w.Close();
                app.Shutdown();
            }
        }));
        app.Run();
    }
    async Task CheckMotion(){
        var root=(FrameworkElement)w.Content;
        var cover=Find<Image>("ThemeCover");
        var pill=(TranslateTransform)Find<Border>("NavPill").RenderTransform;
        var hero=Find<FrameworkElement>("Page0");
        var prefs=Find<FrameworkElement>("Page3");
        var profile=Find<FrameworkElement>("Page1");
        var log=Find<FrameworkElement>("Page2");
        var autoSwitch=Box("Auto");
        var bottom=B("Website");
        var label=Text("WebsiteLabel");
        user="demo";opt.Auto=true;
        Display("已连接","校园网认证通过，运营商拨号成功",true);
        Text("Foot").Text="上次检测   10:20:18    ·    自动重连已开启";
        await Task.Delay(200);
        Trace("Movement OS = "+SystemParameters.ClientAreaAnimation+"   tier = "+(RenderCapability.Tier>>16));
        TestMotion=true;SlowMotion=4;
        TestClick(B("Nav3"));await Task.Delay(235);
        Trace("Navigation at ~60 ms: x="+pill.X+", opacity="+prefs.Opacity+", outgoing="+hero.Opacity);
        Assert(pill.X>0 && pill.X<282 && prefs.Opacity>0 && prefs.Opacity<1,"no progress mid transition");
        Assert(!hero.IsHitTestVisible && prefs.IsHitTestVisible,"inactive input during transition");
        SaveView(root,"tabs-mid");
        await Task.Delay(125);
        double oldX=pill.X;
        TestClick(B("Nav1"));
        Trace("Immediate re-target: "+oldX+" -> "+pill.X);
        Assert(Math.Abs(pill.X-oldX)<.01,"rapid reversal jumped");
        await Task.Delay(85);
        TestClick(B("Nav2"));
        await Task.Delay(95);
        TestClick(B("Nav3"));
        await Task.Delay(1100);
        Trace("Final pill x="+pill.X+" at page "+page);
        foreach(var p in new[]{hero,profile,log,prefs})
            Trace(p.Name+" visible="+p.Visibility+" opacity="+p.Opacity+" base="+p.GetAnimationBaseValue(Alpha)+" x="+((TranslateTransform)p.RenderTransform).X);
        Assert(Math.Abs(pill.X-282)<.01 && prefs.Opacity==1 && !hero.IsVisible && !profile.IsVisible && !log.IsVisible,"rapid nav settled incorrectly");
        Trace("Rapid navigation landed on settings");
        var relative=label.TranslatePoint(new Point(0,0),bottom);
        Assert(relative.X>=14 && relative.Y>=8,"website insets");
        Hover(bottom,true);
        await Task.Delay(550);
        SaveView(root,"hover");
        var over=(Border)bottom.Template.FindName("Over",bottom);
        Assert(over.Opacity>.05 && over.ActualWidth==bottom.ActualWidth,"small hover");
        Hover(bottom,false);
        await Task.Delay(520);
        var time=System.Diagnostics.Stopwatch.StartNew();
        TestClick(B("Theme2"));
        Trace("Theme setup took "+time.ElapsedMilliseconds+" ms");
        await Task.Delay(240);
        Trace("Mid theme cover = "+cover.Visibility+"  mask = "+cover.OpacityMask?.GetType().Name+" radius="+(cover.OpacityMask?.Transform as ScaleTransform)?.ScaleX+" at t="+time.ElapsedMilliseconds);
        Assert(cover.Visibility==Visibility.Visible&&cover.OpacityMask is RadialGradientBrush,"missing reveal");
        SaveView(root,"theme-start");
        await Task.Delay(150);
        SaveView(root,"theme-mid");
        await Task.Delay(220);
        SaveView(root,"theme-late");
        TestClick(B("Theme1"));
        await Task.Delay(110);
        TestClick(B("Theme2"));
        await Task.Delay(1260);
        Assert(cover.Source==null && cover.OpacityMask==null && cover.Visibility!=Visibility.Visible && isDark==true,"active snapshot retained");
        Assert(Find<Image>("Scene").Source==night,"wrong landscape");
        SaveView(root,"theme-done");
        SlowMotion=1;
        TestClick(B("Nav2")); await Task.Delay(55);
        TestClick(B("Nav3")); await Task.Delay(320);
        Assert(pill.X==282 && prefs.IsVisible && !log.IsVisible,"normal speed tab reversal");
        TestClick(B("Theme1")); await Task.Delay(60);
        TestClick(B("Theme2")); await Task.Delay(50);
        TestClick(B("Nav0")); await Task.Delay(330);
        Assert(cover.Source==null && hero.IsVisible && !prefs.IsVisible,"navigating over theme mask");
        TestMotion=false;
        TestClick(B("Nav3"));await Task.Delay(55);
        Assert(pill.X==282 && ((TranslateTransform)prefs.RenderTransform).X==0 && prefs.Opacity<1,"reduce motion must remove translation");
        await Task.Delay(190);
        TestClick(B("Theme1")); await Task.Delay(50);
        Trace("Reduced motion: cover = "+cover.Visibility+" source = "+(cover.Source!=null)+"  opacity="+cover.Opacity+" isDark="+isDark+" animate="+Animate);
        Assert(cover.Source!=null && cover.OpacityMask==null && cover.Opacity<1,"reduced theme transition");
        await Task.Delay(175);
        keyboardAction=true;TestClick(B("Nav1"));
        Assert(profile.Opacity==1 && !prefs.IsVisible && cover.Source==null,"keyboard navigation");
        keyboardAction=false;TestMotion=true;
        OpenTray();
        await Task.Delay(240);
        Assert(trayPanel.IsVisible && trayAuto.IsChecked==true,"tray did not open in correct state");
        var trayHandle=new System.Windows.Interop.WindowInteropHelper(trayPanel).Handle;
        Assert(GetWindowRect(trayHandle,out var actual),"tray window handle");
        var working=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var bounds=Drawing.Rectangle.FromLTRB(actual.Left,actual.Top,actual.Right,actual.Bottom);
        Trace("Native tray window size: "+bounds.Size+" inside work area: "+working.Contains(bounds));
        Assert(working.Contains(bounds) && bounds.Width>0 && bounds.Height>0,"native menu off screen");
        Assert(MenuPart<Grid>("TrayCard").Opacity==1,"tray animation did not finish");
        trayAuto.IsChecked=false;
        trayAuto.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,trayAuto));
        Assert(!opt.Auto && autoSwitch.IsChecked==false,"tray switch did not pause monitor");
        autoSwitch.IsChecked=true;
        autoSwitch.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,autoSwitch));
        Assert(opt.Auto && trayAuto.IsChecked==true,"window switch did not update tray");
        await Task.Delay(250);
        var thumb=(FrameworkElement)trayAuto.Template.FindName("Thumb",trayAuto);
        Assert(((TranslateTransform)thumb.RenderTransform).X==15,"tray thumb position");
        DismissTray();
        Assert(!trayPanel.IsVisible,"tray did not hide");
        OpenTray();
        await Task.Delay(220);
        Assert(trayPanel.IsVisible && MenuPart<Grid>("TrayCard").Opacity==1,"reopening tray");
        DismissTray();
    }
}
}
