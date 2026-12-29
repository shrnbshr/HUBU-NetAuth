using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Markup;
using System.Windows.Input;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using State=Hubu.Reply.State;
[assembly:AssemblyTitle("HUBU NetAuth")]
[assembly:AssemblyProduct("HUBU NetAuth")]
[assembly:AssemblyVersion("1.2.0.0")]
[assembly:AssemblyFileVersion("1.2.0.0")]
[assembly:AssemblyInformationalVersion("V1.2.0")]
[assembly:AssemblyCompany("shrnbshr")]
namespace Hubu {
internal partial class App {
    static Stream Resource(string s)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(s);
    internal Window w;
    Options opt;
    List<string> logs;
    Forms.NotifyIcon tray;
    Portal portal;
    Link net;
    DateTimeOffset? started;
    DateTime due,submitted;
    Retry retry=new Retry();
    bool busy,quitting,connected,preview;
    string last="",user="",action="account";
    int page=-1;
    CancellationTokenSource cancel;
    readonly int[] intervals={5,10,15,30,60};
    DispatcherTimer timer;
    T Find<T>(string key)where T:FrameworkElement=>(T)w.FindName(key);
    TextBlock Text(string key)=>Find<TextBlock>(key);
    Button B(string key)=>Find<Button>(key);
    CheckBox Box(string key)=>Find<CheckBox>(key);
    PasswordBox Pwd=>Find<PasswordBox>("Password");
    TextBox Username=>Find<TextBox>("User");
    Brush ColorOf(string key)=>(Brush)w.Resources[key];
    bool Trusted=>net?.Key!=null && opt.Trusted.Contains(net.Key);
    void Click(string id,Action f)=>B(id).Click+=(s,e)=>f();
    const string ProfileUrl="https://github.com/shrnbshr";
    const string RepositoryUrl=ProfileUrl+"/HUBU-NetAuth";
    void About(){
        var app=Assembly.GetExecutingAssembly();
        Text("VersionText").Text=app.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        Text("AuthorText").Text="作者   "+app.GetCustomAttribute<AssemblyCompanyAttribute>().Company;
        Find<Image>("AboutIcon").Source=w.Icon;
        ConfigureLink("Repo",RepositoryUrl);
        ConfigureLink("Profile",ProfileUrl);
    }
    void ConfigureLink(string key,string url){
        var button=B(key);
        button.IsEnabled=Uri.TryCreate(url,UriKind.Absolute,out var link) &&
            link.Scheme=="https" && link.Host=="github.com" && link.UserInfo=="";
        if(!button.IsEnabled){button.Cursor=Cursors.Arrow;return;}
        button.ToolTip=link.AbsoluteUri;
        Click(key,()=>LaunchSite(link.AbsoluteUri));
    }
    void UpdateLogs(){
        Text("Logs").Text=logs.Count==0?"暂无记录":string.Join("\n",logs);
        Text("Summary").Text="最近掉线    "+opt.Drop+"                   最近重连耗时    "+opt.Elapsed;
    }
    void Log(string s){
        if(preview)return;
        logs.Insert(0,DateTime.Now.ToString("MM-dd   HH:mm:ss")+"       "+s);
        if(logs.Count>200)logs.RemoveAt(200);
        if(!Options.WriteLogs(logs))Text("Foot").Text="无法写入本地日志";
        if(page==2)UpdateLogs();
    }
    void Persist(){
        if(!preview && !opt.Save())MessageBox.Show(w,"无法保存偏好设置，请检查本地文件夹权限。","HUBU NetAuth");
    }
    void UpdateAccount(){
        Text("PwdLabel").Text=user==""?"校园网密码":"校园网密码（更新账户时请重新输入）";
        Text("CurrentNet").Text=net==null?"尚未识别校园网":net.Type+"   ·   "+net.Ip;
        Text("CurrentNet").ToolTip=net==null?null:"本机 MAC    "+net.Mac+"\n默认网关    "+net.Gateway;
        Text("TrustNote").Text=(Trusted?"当前网络已信任":net?.Key==null?"等待确认网卡和网关":"当前网络尚未信任")+"    /    已信任 "+opt.Trusted.Count+" 个网络";
        B("Trust").IsEnabled=!Trusted && net?.Key!=null;
        B("Clear").IsEnabled=opt.Trusted.Count>0;
        B("Forget").IsEnabled=user!="";
        if(user=="")SetAction("account","设置账户");
        else if(opt.Blocked)SetAction("account","检查账户");
        else if(net!=null && !Trusted)SetAction("account","确认网络");
        else if(connected)SetAction("account","管理账户");
        else if(net==null)SetAction("web","打开认证页");
        else SetAction("login","检测并登录");
        Box("Auto").IsChecked=opt.Auto;
        trayAuto.IsChecked=opt.Auto;
        Text("AutoNote").Text=user==""?"设置校园网账户后，可在掉线时自动登录":opt.Blocked?"认证已暂停，请检查账户后重新保存":!opt.Auto?"已暂停自动登录，仍会检测连接状态":
            net==null?"等待校园网连接":!Trusted?"请先在账户页信任当前网络":"每 "+opt.Seconds+" 秒检测一次，确认离线后自动登录";
    }
    void SetAction(string id,string label){action=id;B("MainAction").Content=label;}
    void Toggle(bool value){
        if(value&&(user==""||opt.Blocked)){Box("Auto").IsChecked=false;Page(1);Text("Feedback").Text="请先填写并保存有效的校园网账户。";return;}
        opt.Auto=value;Persist();UpdateAccount();Log(value?"已开启自动重连":"已暂停自动重连");Reset();
    }
    bool Ask(string question)=>MessageBox.Show(w,question,"HUBU NetAuth",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    bool Confirm(Link captured){
        if(captured?.Key==null)return false;
        if(!Ask("请确认电脑正连接湖北大学校园网。\n\n"+captured.Type+"    "+captured.Ip+"    网关 "+captured.Gateway+
                 "\n学校接口使用 HTTP，会明文发送账号和密码。网络特征无法完全排除冒充风险。\n\n信任此网络并允许程序提交登录信息？"))return false;
        if(!Link.Same(captured,net)||!Link.Candidates().Any(n=>Link.Same(captured,n))){
            Text("Feedback").Text="网络发生变化，请重新检测后确认。";return false;
        }
        return true;
    }
    void SaveUser(){
        var name=Username.Text.Trim();
        if(name.Length==0||Pwd.SecurePassword.Length==0){Text("Feedback").Text="请填写账号和密码。";return;}
        var captured=net;
        bool add=!Trusted && captured?.Key!=null;
        if(add && !Confirm(captured))return;
        if(!add && !Ask("保存到本机 Windows 凭据管理器并开启自动重连？\n只会在信任的网络中通过 HTTP 明文发送凭据。"))return;
        try{Vault.Save(name,Pwd.Password);}
        catch{Text("Feedback").Text="凭据管理器写入失败，请检查 Windows 设置。";return;}
        Pwd.Clear();user=name;
        if(add && !opt.Trusted.Contains(captured.Key))opt.Trusted.Add(captured.Key);
        opt.Blocked=false;opt.Auto=true;Persist();UpdateAccount();Log("已更新本机账户");Page(0);Reset();
    }
    void Bind(){
        var header=Find<Grid>("Header");
        header.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)w.DragMove();};
        Click("Mini",()=>w.WindowState=WindowState.Minimized);
        Click("Hide",Hide);
        Click("Exit",Quit);
        for(int j=0;j<4;j++){int k=j;Click("Nav"+k,()=>Page(k));}
        for(int j=0;j<3;j++){int k=j;Click("Theme"+k,()=>{Theme(k);Persist();});}
        foreach(var s in intervals)Click("Sec"+s,()=>{opt.Seconds=s;Intervals();Persist();UpdateAccount();due=DateTime.MinValue;});
        Click("Website",Web);
        Click("Refresh",()=>{if(!busy)Run(false);});
        Click("MainAction",()=>{if(action=="account")Page(1);else if(action=="web")Web();else if(!busy)Run(true);});
        Box("Auto").Click+=(s,e)=>Toggle(Box("Auto").IsChecked==true);
        Box("Notify").IsChecked=opt.Notify;
        Box("Notify").Click+=(s,e)=>{opt.Notify=Box("Notify").IsChecked==true;Persist();};
        Box("Startup").IsChecked=!preview && Options.Startup;
        Box("Startup").Click+=(s,e)=>{
            try{Options.Startup=Box("Startup").IsChecked==true;}
            catch{Box("Startup").IsChecked=Options.Startup;MessageBox.Show(w,"无法更新开机启动设置。");}
        };
        Click("Save",SaveUser);
        Pwd.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)SaveUser();};
        Click("Forget",()=>{
            if(!Ask("移除本机保存的账号、密码和网络信任记录？当前上网连接会保留。"))return;
            if(!Vault.Delete()){Text("Feedback").Text="无法删除凭据。";return;}
            Username.Text=user="";Pwd.Clear();opt.Auto=false;opt.Blocked=false;opt.Trusted.Clear();
            Text("Feedback").Text="已移除账户。";Persist();UpdateAccount();Reset();Log("已移除本机账户");
        });
        Click("Trust",()=>{
            var n=net;if(!Confirm(n))return;
            opt.Trusted.Add(n.Key);Persist();UpdateAccount();Reset();Log("已信任当前校园网");
        });
        Click("Clear",()=>{
            if(!Ask("清除所有网络信任记录并暂停自动重连？"))return;
            opt.Trusted.Clear();Toggle(false);Log("已清除网络信任记录");
        });
        Click("ClearLogs",()=>{
            logs.Clear();opt.Drop=opt.Elapsed="暂无";Persist();Options.WriteLogs(logs);UpdateLogs();
        });
    }
    void Web()=>LaunchSite(Portal.Root+"/");
    Action<string> openBrowser=url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    void LaunchSite(string url){
        try{openBrowser(url);}
        catch{MessageBox.Show(w,"请在浏览器中打开 "+url);}
    }
    internal App(bool demo=false,bool diagnose=false){
        preview=demo||diagnose;opt=preview?new Options():Options.Load();logs=preview?new List<string>():Options.Logs();
        using(var stream=Resource("Window.xaml"))w=(Window)XamlReader.Load(stream);
        if(!preview)user=Vault.Read(out _);
        if(user=="")opt.Auto=false;
        double fit=Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-10)/w.Width,(SystemParameters.WorkArea.Height-10)/w.Height));
        w.Width*=fit;w.Height*=fit;
        using(var s=Resource("hubu.ico")){
            var frames=new IconBitmapDecoder(s,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames;
            w.Icon=frames.OrderByDescending(f=>f.PixelWidth).First();Find<Image>("Brand").Source=w.Icon;
        }
        PrepareStrip("Nav");PrepareStrip("Theme");PrepareStrip("Sec");
        SetupTrayPanel();About();WireMotion(w);
        Theme(opt.Theme);Bind();BindUpdates();Page(0);Stats();UpdateAccount();
        foreach(var box in new[]{Box("Auto"),Box("Notify"),Box("Startup"),Box("CheckUpdates"),trayAuto})WireSwitch(box);
        if(demo)return;
        StartTray();
        w.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;Hide();}};
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.UserPreferenceChanged+=Pref;
        NetworkChange.NetworkAddressChanged+=Change;
        timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(s,e)=>{Stats();if(!busy && DateTime.UtcNow>=due)Run(false);};timer.Start();
    }
    void Hide(){Pwd.Clear();EndCover();StopPulse();w.Hide();}
    public void Show(){DismissTray();w.Show();w.WindowState=WindowState.Normal;w.Activate();}
    void Pref(object s,UserPreferenceChangedEventArgs e)=>w.Dispatcher.BeginInvoke(new Action(()=>{if(opt.Theme==0)Theme(0);}));
    void Change(object s,EventArgs e)=>w.Dispatcher.BeginInvoke(new Action(Reset));
    void Power(object s,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)Change(s,e);}
    void Reset(){
        cancel?.Cancel();
        if(!busy){portal?.Dispose();portal=null;}
        due=DateTime.UtcNow.AddSeconds(1);
    }
    void Quit(){
        if(installing)return;
        if(downloading){exitAfterDownload=true;updateCancel?.Cancel();return;}
        updateCancel?.Cancel();
        quitting=true;timer?.Stop();cancel?.Cancel();trayPanel.Close();tray?.Dispose();trayIcon?.Dispose();portal?.Dispose();
        SystemEvents.PowerModeChanged-=Power;SystemEvents.UserPreferenceChanged-=Pref;NetworkChange.NetworkAddressChanged-=Change;
        Application.Current.Shutdown();
    }

    void Notify(string s){
        if(opt.Notify&&tray!=null)tray.ShowBalloonTip(3500,"HUBU NetAuth",s,Forms.ToolTipIcon.Info);
    }
    void Stats(){
        var day=DateTime.Today.ToString("yyyy-MM-dd");
        if(opt.Day!=day){opt.Day=day;opt.Count=0;}
        var span=DateTimeOffset.Now-(started??DateTimeOffset.Now);
        Text("Uptime").Text=started!=null && span.TotalSeconds>=0?((int)span.TotalHours).ToString("00")+span.ToString(@"\:mm\:ss"):"—";
        Text("Count").Text=opt.Count+" 次";
    }
    void Display(string title,string note,bool ok=false){
        if(connected!=ok)StopPulse();
        connected=ok;
        if(!ok)started=null;
        Text("State").Text=title;Text("Detail").Text=note;
        // A session refresh can temporarily clear net. Only publish confirmed results.
        Text("Mode").Text=net?.Type??"—";Text("IP").Text=net?.Ip??"—";
        MenuPart<TextBlock>("TrayState").Text=title;
        MenuPart<TextBlock>("TrayMode").Text=net?.Type??"";
        Dot();Stats();UpdateAccount();
        if(last!=title){
            if(tray!=null)tray.Text="HUBU NetAuth · "+title;
            last=title;Log(title+"   ·   "+note);
        }
    }
    bool wasOnline;
    Func<List<Link>> linksNow=Link.Candidates;
    Func<Portal> newPortal=()=>new Portal();
    Func<string,string> getPassword=name=>Vault.Read(out var pass,true)==name?pass:null;
    bool Allowed(Link link)=>opt.Trusted.Contains(link.Key) && linksNow().Any(n=>Link.Same(link,n));
    async Task Check(bool manual,CancellationToken ct){
        var links=linksNow();
        if(portal==null || !portal.Current(links)){
            portal?.Dispose();portal=null;net=null;
            if(links.Count==0){Display("等待连接","请接入寝室网线或 HUBU-STUDENT");return;}
            portal=newPortal();
            await portal.Init(linksNow,ct);
            net=portal.Network;
        }
        var reply=await portal.Status(ct);
        ct.ThrowIfCancellationRequested();
        var state=reply.Classify(net.Ip);
        if(state==State.Offline && (wasOnline || manual || opt.Auto)){
            await Task.Delay(2000,ct);
            reply=await portal.Status(ct);state=reply.Classify(net.Ip);
        }
        ct.ThrowIfCancellationRequested();
        if(state==State.Unknown)throw new InvalidOperationException();
        if(state==State.Online){
            wasOnline=true;
            started=DateTimeOffset.TryParse(reply.online.AddTime,out var time)?time:(DateTimeOffset?)null;
            if(submitted!=default && (DateTime.UtcNow-submitted).TotalSeconds<100){
                opt.Elapsed=(DateTime.UtcNow-submitted).TotalSeconds.ToString("0.0")+" 秒";
                opt.Count++;Persist();Notify("校园网已重新连接");
            }
            retry.Success();submitted=default;
            Display("已连接",reply.dialCode=="ok:dialup"?"校园网认证通过，运营商拨号成功":"校园网认证通过",true);
            if(!preview && opt.CheckUpdates && DateTime.UtcNow>=nextUpdate)CheckRelease(true);
            return;
        }
        if(state==State.Dialing){Display("等待拨号","校园网已认证，正在等待运营商响应");due=DateTime.UtcNow.AddSeconds(4);return;}
        if(state==State.DialError){Display("拨号异常","已通过认证，请在校园网网页检查拨号状态");return;}
        if(wasOnline){opt.Drop=DateTime.Now.ToString("MM-dd HH:mm:ss");Persist();wasOnline=false;}
        if(user=="" || !Trusted || opt.Blocked || (!manual&&!opt.Auto)){
            Display("未连接",user==""?"请先设置校园网账户":opt.Blocked?"请核对账户，或在学校网页完成验证":!Trusted?"请先在账户页确认当前校园网":"自动重连已暂停");return;
        }
        if(!retry.Ready(DateTime.UtcNow)){
            Display("等待重试","下次尝试时间  "+retry.Next.ToLocalTime().ToString("HH:mm:ss"));return;
        }
        {
            portal.Dispose();portal=newPortal();
            var previous=net;
            await portal.Init(linksNow,ct);
            if(!Link.Same(previous,portal.Network))throw new InvalidOperationException();
            var current=await portal.Status(ct);
            ct.ThrowIfCancellationRequested();
            if(current.Classify(net.Ip)==State.Unknown)throw new InvalidOperationException();
            if(current.Classify(net.Ip)!=State.Offline){due=DateTime.UtcNow;return;}
            var password=getPassword(user);
            if(string.IsNullOrEmpty(password)){Pause("请重新保存本机账户");return;}
            Display("正在登录","已确认本机离线，正在提交认证");
            var attempt=DateTime.UtcNow;
            retry.Attempts.Enqueue(attempt);retry.Delay(attempt);
            var issue=await portal.Login(user,password,()=>Allowed(previous),ct);
            password=null;
            ct.ThrowIfCancellationRequested();
            if(issue!=null){Pause(issue);return;}
            submitted=attempt;
            Display("等待拨号","已提交认证，即将核实连接状态");
            due=DateTime.UtcNow.AddSeconds(3);
        }
    }
    void Pause(string reason){
        opt.Blocked=true;opt.Auto=false;submitted=default;Persist();
        Display("认证暂停",reason);Notify(reason);
    }
    async void Run(bool manual){
        if(busy || quitting)return;
        // The busy guard rejects duplicate clicks without disabling the focused button.
        busy=true;
        Pulse();
        due=DateTime.UtcNow.AddSeconds(opt.Seconds);
        cancel=new CancellationTokenSource();
        try{await Check(manual,cancel.Token);}
        catch(Exception){
            if(!cancel.IsCancellationRequested){
                net=null;
                Display("状态未知","未能确认校园网状态，稍后将重新检测");
                due=DateTime.UtcNow.AddSeconds(Math.Max(10,opt.Seconds));
            }
            portal?.Dispose();portal=null;
        }
        finally{
            if(cancel.IsCancellationRequested){portal?.Dispose();portal=null;net=null;due=DateTime.UtcNow.AddSeconds(1);}
            cancel.Dispose();cancel=null;busy=false;
            Text("Foot").Text="上次检测   "+DateTime.Now.ToString("HH:mm:ss")+"    ·    "+(opt.Auto&&!opt.Blocked?"自动重连已开启":"仅监测");
        }
    }
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [STAThread] public static void Main(string[] args){
        if(args.Length>0 && args[0]=="--apply"){Environment.ExitCode=Install.Apply(args);return;}
        if(args.Contains("--diagnose")){
            // Read-only package smoke test. No stored credentials, settings or log writes.
            Environment.ExitCode=10;
            try{
                var testApp=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                var probe=new App(false,true);
                testApp.Dispatcher.BeginInvoke(new Action(async ()=>{
                    try{
                        probe.timer.Stop();probe.w.Opacity=0;probe.w.ShowInTaskbar=false;probe.w.ShowActivated=false;
                        probe.w.Show();probe.Page(1);probe.Page(3);probe.Page(0);probe.Hide();
                        if(probe.w.IsVisible || !probe.tray.Visible)return;
                        probe.w.Show();probe.w.UpdateLayout();
                        Environment.ExitCode=11;
                        await probe.Check(false,CancellationToken.None);
                        Environment.ExitCode=probe.connected&&probe.net?.Key!=null?0:12;
                    }catch{Environment.ExitCode=13;}
                    finally{probe.Quit();}
                }));
                testApp.Run();
            }catch{Environment.ExitCode=14;}
            return;
        }
        using(var single=new Mutex(true,@"Local\Hubu-NetAuth-App",out bool first))
        using(var open=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Hubu-NetAuth-Restore")){
            if(!first){open.Set();return;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            try{
                var ui=new App();
                ui.w.SourceInitialized+=(s,e)=>{
                    int round=2;
                    DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(ui.w).Handle,33,ref round,4);
                };
                if(!args.Contains("--tray"))ui.Show();
                var wait=ThreadPool.RegisterWaitForSingleObject(open,(s,t)=>ui.w.Dispatcher.BeginInvoke(new Action(ui.Show)),null,-1,false);
                ui.w.Dispatcher.BeginInvoke(new Action(()=>ui.Run(false)));
                app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    if(Install.Acknowledge(args) && args[0]=="--restored")
                        MessageBox.Show("更新未完成，已恢复原版本。","HUBU NetAuth");
                }));
                app.Run();wait.Unregister(null);
            }catch(Exception ex){
                if(args.Contains("--updated")){Environment.ExitCode=8;return;}
                MessageBox.Show("程序启动或运行失败。"+ex.GetBaseException().GetType().Name,"HUBU NetAuth");
            }
        }
    }
}
}
