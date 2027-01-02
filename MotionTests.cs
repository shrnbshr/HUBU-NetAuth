using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
    static bool SameImage(BitmapSource actual,BitmapSource expected){
        if(actual==null || actual.PixelWidth!=expected.PixelWidth || actual.PixelHeight!=expected.PixelHeight ||
           actual.Format!=expected.Format)return false;
        int stride=(actual.PixelWidth*actual.Format.BitsPerPixel+7)/8;
        var row=new byte[stride];
        var reference=new byte[stride];
        for(int y=0;y<actual.PixelHeight;y+=73){
            var area=new Int32Rect(0,y,actual.PixelWidth,1);
            actual.CopyPixels(area,row,stride,0);
            expected.CopyPixels(area,reference,stride,0);
            if(!row.SequenceEqual(reference))return false;
        }
        return true;
    }

    static double Contrast(Color a,Color b){
        double Linear(double x)=>x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);
        double Light(Color x)=>.2126*Linear(x.R/255d)+.7152*Linear(x.G/255d)+.0722*Linear(x.B/255d)+.05;
        return Math.Max(Light(a),Light(b))/Math.Min(Light(a),Light(b));
    }

    internal void RenderCampuses(){
        Color Swatch(string name)=>((SolidColorBrush)ColorOf(name)).Color;
        var legacy=Options.Parse("{\"Theme\":2,\"Seconds\":30,\"Auto\":true}");
        Assert(legacy.Campus==0 && legacy.Theme==2 && legacy.Seconds==30 && legacy.Auto,"legacy appearance");
        foreach(int bad in new[]{-1,3,100})
            Assert(Options.Parse("{\"Campus\":"+bad+",\"Theme\":1}").Campus==0,"invalid campus");
        var filenames=new[,]{{"day.png","night.png"},{"wuchang-day.jpg","wuchang-night.jpg"},
                            {"changjiang-day.jpg","changjiang-night.jpg"}};
        var root=(FrameworkElement)w.Content;
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var link=net;
        var status=Text("State").Text;
        string before=json.Serialize(opt.Networks);
        var colors=new System.Collections.Generic.HashSet<Color>();
        for(int campus=0;campus<3;campus++){
            Page(3);
            CampusButton(campus).IsChecked=true;
            foreach(int mode in new[]{1,2}){
                string id="campus-"+campus+"-"+mode;
                TestClick(B("Theme"+mode));
                SaveView(root,id+"-settings");
                var prefs=Options.Parse(json.Serialize(opt));
                Assert(prefs.Campus==campus && prefs.Theme==mode && prefs.Auto==opt.Auto &&
                       before==json.Serialize(prefs.Networks) && link==net && status==Text("State").Text,"theme changed session");
                Assert(tokens.All(t=>w.Resources[t]==trayPanel.Resources[t]) &&
                       colors.Add(((SolidColorBrush)ColorOf("Accent")).Color),"tray or campus accent");
                Assert(Find<Border>("NightShade").Visibility==(mode==2?Visibility.Visible:Visibility.Collapsed),
                       "night shade in wrong mode");
                if(mode==2){
                    foreach(string name in new[]{"Paper","Ink","Muted","Soft","Line","Off","Ghost","TrayHover","Scrim"}){
                        var c=Swatch(name);
                        Assert(c.R==c.G && c.G==c.B,"tinted dark surface or text: "+name);
                    }
                    Assert((Color)w.Resources["Shadow"]==Colors.Black && (Color)trayPanel.Resources["Shadow"]==Colors.Black,
                           "tinted shadow");
                    Assert(Contrast(Swatch("Soft"),Swatch("Solid"))>=3 && Contrast(Swatch("Soft"),Swatch("Off"))>=3,
                           "switch track contrast");
                    Assert(Contrast(Swatch("Muted"),Swatch("Soft"))>=4.5 && Contrast(Swatch("Accent"),Swatch("Active"))>=4.5,
                           "secondary or selected text contrast");
                }
                Assert(Contrast(Colors.White,Swatch("Solid"))>=4.5,"primary button contrast");
                for(int i=0;i<3;i++){
                    var button=CampusButton(i);
                    var preview=button.Background as ImageBrush;
                    Assert(button.IsChecked==(i==campus) && preview==thumbnails[i,mode-1] &&
                           ((BitmapSource)preview.ImageSource).PixelWidth==512,"thumbnail selection");
                }
                var pages=Find<Grid>("Pages");
                var about=Find<Border>("About");
                Assert(about.TranslatePoint(new Point(0,about.ActualHeight),pages).Y<=pages.ActualHeight-3,"settings cropped");
                Page(0);
                SaveView(root,id);
                Assert(SameImage(Find<Image>("Scene").Source as BitmapSource,LoadImage(filenames[campus,mode-1])),
                       "wrong scene "+id);
                SaveView((FrameworkElement)trayPanel.Content,id+"-tray",(int)trayPanel.Width,(int)trayPanel.Height);
                Page(3);
            }
            TestClick(B("Theme0"));
            Assert(opt.Campus==campus && opt.Theme==0 && isDark==SystemDark(),"system color mode");
        }
        Trace("Passed: legacy settings, independent modes, six landscapes, radio selection, panel bounds and tray colors");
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
        Assert(Text("AuthorText").Text.Contains("shrnbshr") && Text("VersionText").Text=="V2.1.0","author or version mismatch");
    }
    static void TestClick(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
    static void PrepareTestWindow(Window window){
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-14000;window.Top=-14000;window.Opacity=0;window.ShowInTaskbar=false;window.ShowActivated=false;
    }
    static void Trace(string line){Console.WriteLine(line);}
    internal static void ExerciseMotion(bool logsOnly=false){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var ui=new App(true);
        PrepareTestWindow(ui.w);PrepareTestWindow(ui.trayPanel);
        ui.w.Width=880;ui.w.Height=636;
        ui.Theme(1);ui.w.Show();
        app.Dispatcher.BeginInvoke(new Action(async ()=>{
            try{
                if(!logsOnly)await ui.CheckMotion();
                await ui.CheckLogMotion();
                if(!logsOnly)Trace("Passed: transitions, interruption, inactive page input, reduced motion, footer and tray");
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
    async Task CheckPolling(FrameworkElement root){
        var link=Tests.Sample();
        opt.Remember(link,"有线网络");
        linksNow=()=>new System.Collections.Generic.List<Link>{link};
        var sim=new Tests.Mock{online=true};
        newPortal=()=>new Portal(sim);
        await Check(System.Threading.CancellationToken.None);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var wave=Find<FrameworkElement>("CheckPulse");
        var refresh=MenuPart<Button>("TrayRefresh");
        var trayState=MenuPart<TextBlock>("TrayState");
        var dot=Find<FrameworkElement>("Dot");
        TestMotion=true;SlowMotion=2;
        foreach(int theme in new[]{2,1}){
            keyboardAction=true;Theme(theme);keyboardAction=false;
            var gate=new TaskCompletionSource<bool>();
            sim.statusGate=gate.Task;
            string foot=Text("Foot").Text;
            int polls=sim.polls;
            SaveView(root,"poll-before"+theme);
            Run();
            TestClick(B("Refresh"));TestClick(refresh);
            await Task.Delay(450);
            Assert(busy && sim.polls==polls+1,"duplicate poll during check");
            Assert(refresh.IsEnabled && B("Refresh").IsEnabled && trayState.Text=="已连接" && Text("Foot").Text==foot,
                   "timer changed controls or text while waiting");
            Assert(wave.Opacity>.05 && ((ScaleTransform)wave.RenderTransform).ScaleX>1 && dot.Opacity==1,"missing wave or blinking dot");
            SaveView(root,"poll-mid"+theme);
            gate.SetResult(true);
            await Task.Delay(100);
            Assert(!busy && connected && wave.Opacity>0,"fast reply cut the wave short");
            await Task.Delay(1100);
            Assert(wave.Opacity==0 && Text("Foot").Text.StartsWith("上次检测"),"wave or footer did not settle");
            SaveView(root,"poll-after"+theme);
        }
        SlowMotion=1;TestMotion=false;
        Run();
        await Task.Delay(150);
        Assert(wave.Opacity==0 && !busy,"reduced motion should keep a still dot");
        TestMotion=true;
        Run();await Task.Delay(120);
        Assert(wave.Opacity>0,"instant reply lost the wave");
        Display("未连接","测试");
        Assert(wave.Opacity==0,"disconnected state retained a green wave");
        Run();
        await Task.Delay(100);
        Assert(connected && !busy,"online state did not return");
        Pulse();await Task.Delay(120);
        keyboardAction=true;Page(1);
        Assert(wave.Opacity==0,"pulse continued after leaving overview");
        Run();await Task.Delay(120);
        Assert(wave.Opacity==0 && !busy,"pulse started off page");
        Page(0);keyboardAction=false;
        Trace("Passed: steady controls, single poll, pulse in both themes, reduced motion and status changes");
    }
    async Task CheckTrayHighlight(){
        Point Center(ButtonBase item)=>item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),trayPanel);
        void Expect(ButtonBase selected){
            foreach(var item in trayItems){
                var layer=(Border)item.Template.FindName("Highlight",item);
                Assert(layer.Opacity==(item==selected?1:0),"wrong tray highlight: "+item.Name);
            }
        }
        var refresh=MenuPart<Button>("TrayRefresh");
        PointAtTray(Center(refresh));
        await Task.Delay(650);
        Expect(refresh);
        TestClick(refresh);
        PointAtTray(Center(trayAuto));
        await Task.Delay(200);
        Expect(trayAuto);
        PointAtTray(new Point(1,1));
        Expect(null);
        foreach(var item in trayItems){
            keyboardAction=true;HighlightTray(item);
            Expect(item);
            PointAtTray(Center(item));
            trayPanel.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent});
            Expect(null);
        }
        PointAtTray(Center(refresh));
        DismissTray();
        OpenTray();
        await Task.Delay(240);
        Expect(null);
        Trace("Passed: tray hold, refresh, moving across rows, keyboard to mouse, pointer exit and reopening");
    }
    async Task CheckNetworkPanel(FrameworkElement root){
        var original=opt.Networks.ToList();
        for(int i=4;i<=10;i++)opt.Remember(Tests.Sample(index:i),"示例网络 "+i);
        foreach(int theme in new[]{1,2}){
            keyboardAction=true;Theme(theme);Page(1);keyboardAction=false;
            TestClick(B("Manage"));await Task.Delay(330);
            var card=Part("NetworkCard");
            var close=B("NetworkClose");
            var pt=close.TranslatePoint(new Point(0,close.ActualHeight),card);
            Assert(NetworkOpen && networkSlide.Y==0 && Part("NetworkLayer").Opacity==1 &&
                   close.IsVisible && pt.Y<card.ActualHeight && card.ActualHeight<620,"manager layout");
            SaveView(root,"manager-long"+theme);
            var scroll=Find<ScrollViewer>("NetworkScroll");
            scroll.ScrollToEnd();await Task.Delay(120);
            Assert(scroll.ScrollableHeight>0 && scroll.VerticalOffset==scroll.ScrollableHeight,"list did not scroll");
            TestClick(close);await Task.Delay(200);
            Assert(!Part("NetworkLayer").IsVisible,"manager dismissal");
        }
        opt.Networks=original;
        var secondary=Tests.Sample(index:2);
        var sim=new Tests.Mock();
        connections=new System.Collections.Generic.List<Link>{secondary};
        linksNow=()=>connections.ToList();
        newPortal=()=>new Portal(sim);
        await Check(System.Threading.CancellationToken.None);
        var loginGate=new TaskCompletionSource<bool>();
        sim.statusGate=loginGate.Task;sim.online=true;
        TestMotion=true;keyboardAction=false;
        TestClick(B("Save"));await Task.Delay(200);
        var arc=Part("LoginArc");
        Assert(SigningIn && !NetworkOpen && arc.IsVisible && !B("Save").IsEnabled &&
            Text("LoginLabel").Text=="正在登录" && !Trusted,"sign-in feedback");
        var spinner=(RotateTransform)arc.RenderTransform;
        Assert(spinner.HasAnimatedProperties,"spinner was not started");
        SaveView(root,"login-busy");
        loginGate.SetResult(true);await Task.Delay(400);
        Assert(!SigningIn && connected && Trusted && page==0 && !spinner.HasAnimatedProperties,"sign-in completion");
        SaveView(root,"network-confirmed");
        keyboardAction=true;Page(1);keyboardAction=false;
        TestMotion=false;
        loginGate=new TaskCompletionSource<bool>();
        sim.statusGate=loginGate.Task;
        TestClick(B("Save"));await Task.Delay(100);
        Assert(SigningIn && arc.IsVisible && !spinner.HasAnimatedProperties && !B("Save").IsEnabled,
            "reduced motion should keep a still login indicator");
        TestClick(B("Forget"));loginGate.SetResult(true);await Task.Delay(180);
        Assert(!SigningIn && page==1 && B("Save").IsEnabled && !arc.IsVisible &&
            Text("Feedback").Text.Contains("取消"),"cancel must restore the login button");
        TestClick(B("Manage"));
        Assert(networkSlide.Y==0 && Part("NetworkLayer").Opacity==1,"reduced network motion");
        TestClick(B("NetworkClose"));TestMotion=true;
        Trace("Passed: network panel, scrolling, both themes, login animation, reduced motion and cancellation");
    }
    async Task CheckUpdatePanel(FrameworkElement root){
        keyboardAction=true;Page(3);
        ShowOffer(new UpdateInfo{version="2.0.1",size=2700000,notes="•  优化托盘菜单在不同缩放比例下的显示。\n•  改善休眠唤醒后的网络检测。\n•  修复部分设备上的主题切换问题。"});
        Assert(Part("UpdateBadge").IsVisible && B("UpdateButton").IsEnabled,"update badge");
        foreach(int theme in new[]{1,2}){
            keyboardAction=true;Theme(theme);keyboardAction=false;
            SaveView(root,"offer"+theme);
            TestClick(B("UpdateButton"));
            await Task.Delay(280);
            var panel=Part("UpdateLayer");
            Assert(panel.IsVisible && panel.Opacity==1 && cardSlide.Y==0,"update dialog entrance");
            SaveView(root,"dialog"+theme);
            Part("DownloadMeter").Visibility=Visibility.Visible;
            Text("UpdateMessage").Text="";
            B("UpdateLater").Content="取消下载";B("UpdateConfirm").Content="下载中…";
            B("UpdateConfirm").IsEnabled=false;
            Meter(1620000,1.4);await Task.Delay(200);
            Assert(Math.Abs(barScale.ScaleX-.6)<.01,"update progress");
            SaveView(root,"downloading"+theme);
            TestClick(B("UpdateLater"));await Task.Delay(220);
            Assert(!panel.IsVisible,"update dialog did not close");
        }
        Trace("Passed: version badge, update modal, progress and dismissal in both themes");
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
        user="test";opt.Auto=true;
        Display("已连接","已登录校园网，掉线后会自动重连。",true);
        Text("Foot").Text="上次检测   10:20:18    ·    自动重连已开启";
        await Task.Delay(200);
        Trace("Movement OS = "+SystemParameters.ClientAreaAnimation+"   tier = "+(RenderCapability.Tier>>16));
        await CheckPolling(root);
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
        var campus1=CampusButton(1);
        TestMotion=true;SlowMotion=2;
        campus1.IsChecked=true;
        Assert(cover.Source==null && ColorOf("Accent").HasAnimatedProperties && opt.Theme==1,"campus accent transition");
        await Task.Delay(65);
        CampusButton(2).IsChecked=true;
        await Task.Delay(65);
        TestClick(B("Theme2"));
        await Task.Delay(80);
        TestClick(B("Nav0"));
        await Task.Delay(540);
        Assert(cover.Source==null && opt.Campus==2 && opt.Theme==2 && hero.IsVisible &&
               SameImage(Find<Image>("Scene").Source as BitmapSource,LoadImage("changjiang-night.jpg")),
               "interrupted campus and color mode switches");
        keyboardAction=true;
        TestClick(B("Nav3"));
        TestClick(B("Theme1"));
        CampusButton(0).IsChecked=true;
        Assert(cover.Source==null && opt.Campus==0 && opt.Theme==1,"keyboard campus switches");
        keyboardAction=false;SlowMotion=4;
        Trace("Passed: quick campus and color changes, navigation interruption, keyboard");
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
        Assert(SameImage(Find<Image>("Scene").Source as BitmapSource,LoadImage("night.png")),"wrong landscape");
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
        TestClick(B("Theme1"));
        // Animations start on the next composition tick. A fixed early sample
        // can still see the initial opacity on a busy or cold desktop.
        for(int i=0;i<80 && cover.Source!=null && cover.Opacity==1;i++)await Task.Delay(10);
        Trace("Reduced motion: cover = "+cover.Visibility+" source = "+(cover.Source!=null)+"  opacity="+cover.Opacity+" isDark="+isDark+" animate="+Animate);
        Assert(cover.Source!=null && cover.OpacityMask==null && cover.Opacity>0 && cover.Opacity<1,"reduced theme transition");
        for(int i=0;i<80 && cover.Source!=null;i++)await Task.Delay(10);
        Assert(cover.Source==null && !cover.IsVisible && isDark==false,"reduced theme did not settle");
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
        await CheckTrayHighlight();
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
        await CheckNetworkPanel(root);
        await CheckUpdatePanel(root);
    }
}
}
