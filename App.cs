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
[assembly:AssemblyTitle("HUBU NetAuth")]
[assembly:AssemblyProduct("HUBU NetAuth")]
[assembly:AssemblyVersion("2.0.0.0")]
[assembly:AssemblyFileVersion("2.0.0.0")]
[assembly:AssemblyInformationalVersion("V2.0.0")]
[assembly:AssemblyCompany("shrnbshr")]
namespace Hubu {
internal partial class App {
    static Stream Resource(string s)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(s);
    internal Window w;
    Options opt;
    List<string> logs;
    Forms.NotifyIcon tray;
    Link net;
    DateTimeOffset? started;
    DateTime submitted;
    Retry retry=new Retry();
    bool busy,quitting,connected,preview;
    string last="",user="",action="account";
    int page=-1;
    readonly int[] intervals={5,10,15,30,60};
    DispatcherTimer timer;
    T Find<T>(string key)where T:FrameworkElement=>(T)w.FindName(key);
    TextBlock Text(string key)=>Find<TextBlock>(key);
    Button B(string key)=>Find<Button>(key);
    CheckBox Box(string key)=>Find<CheckBox>(key);
    PasswordBox Pwd=>Find<PasswordBox>("Password");
    TextBox Username=>Find<TextBox>("User");
    Brush ColorOf(string key)=>(Brush)w.Resources[key];
    bool Trusted=>opt.IsTrusted(net);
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
    const string LoginSafety="登录前请确认已接入校园网。账号和密码将以明文传输。";
    void UpdateAccount(){
        Text("PwdLabel").Text=user==""?"校园网密码":"校园网密码 · 留空使用已保存的密码";
        NetworkSummary();
        B("Forget").Visibility=user!="" || SigningIn?Visibility.Visible:Visibility.Collapsed;
        B("Save").IsEnabled=!SigningIn && FormLink?.CanProbe==true;
        B("Refresh").IsEnabled=!SigningIn;
        if(SigningIn)SetAction("cancel","取消登录");
        else if(net?.CanProbe!=true)SetAction("account","查看账户");
        else if(!Trusted || !connected)SetAction("login","登录校园网");
        else SetAction("account",user==""?"设置账户":"管理账户");
        Box("Auto").IsChecked=opt.Auto;
        trayAuto.IsChecked=opt.Auto;
        Text("AutoNote").Text=user==""?"登录成功后，掉线时会自动重连。":
            opt.Blocked?"登录暂停，请在「账户」重新登录。":
            !Trusted && net?.CanProbe==true?LoginSafety+(opt.Auto?
                "登录成功后将记住此网络。":"登录后自动重连仍保持关闭。"):
            !opt.Auto?"已关闭自动重连，仍可手动登录。":
            !Trusted?"连接已记住的校园网后，自动重连将恢复。":
            heldNetwork==net.Key?"请确认账号后手动登录。":"每 "+opt.Seconds+" 秒检查一次，掉线后自动登录。";
    }
    void SetAction(string id,string label){action=id;B("MainAction").Content=label;}
    void Toggle(bool value){
        if(value&&(user==""||opt.Blocked)){
            Box("Auto").IsChecked=false;Page(1);Feedback("请先登录校园网，登录后会开启自动重连。");return;
        }
        if(SigningIn)CancelLogin();
        opt.Auto=value;
        if(value)heldNetwork=null;
        Persist();UpdateAccount();Log(value?"已开启自动重连":"已暂停自动重连");Reset();
    }
    bool Ask(string question)=>MessageBox.Show(w,question,"HUBU NetAuth",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Bind(){
        var header=Find<Grid>("Header");
        header.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)w.DragMove();};
        Click("Mini",()=>w.WindowState=WindowState.Minimized);
        Click("Hide",Hide);
        Click("Exit",Quit);
        for(int j=0;j<4;j++){int k=j;Click("Nav"+k,()=>Page(k));}
        for(int j=0;j<3;j++){
            int k=j;
            Click("Theme"+k,()=>{Theme(k);Persist();});
            CampusButton(k).Checked+=(s,e)=>{
                if(opt.Campus==k)return;
                ApplyTheme(opt.Theme,k);
                Persist();
            };
        }
        foreach(var s in intervals)Click("Sec"+s,()=>{opt.Seconds=s;Intervals();Persist();UpdateAccount();Schedule(1);});
        Click("Website",Web);
        Click("Refresh",()=>{if(!busy)Run();});
        B("MainAction").PreviewMouseLeftButtonDown+=(s,e)=>{if(SigningIn && e.ClickCount>1)e.Handled=true;};
        Click("MainAction",()=>{if(SigningIn)CancelLogin();else if(action=="login")LoginFromHome();else Page(1);});
        Box("Auto").Click+=(s,e)=>Toggle(Box("Auto").IsChecked==true);
        Box("Notify").IsChecked=opt.Notify;
        Box("Notify").Click+=(s,e)=>{opt.Notify=Box("Notify").IsChecked==true;Persist();};
        Box("Startup").IsChecked=!preview && Options.Startup;
        Box("Startup").Click+=(s,e)=>{
            try{Options.Startup=Box("Startup").IsChecked==true;}
            catch{Box("Startup").IsChecked=Options.Startup;MessageBox.Show(w,"无法更新开机启动设置。");}
        };
        Click("Save",LoginFromForm);
        Pwd.PasswordChanged+=(s,e)=>{
            using(var secret=Pwd.SecurePassword)changedPassword=secret.Length!=0;
            if(!SigningIn && changedPassword)Feedback("");
        };
        Username.TextChanged+=(s,e)=>{if(!SigningIn)Feedback("");};
        Username.KeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;if(user!="" && Username.Text.Trim()==user)LoginFromForm();else Pwd.Focus();}
        };
        Pwd.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;LoginFromForm();}};
        Click("Forget",()=>{
            if(SigningIn){CancelLogin();return;}
            if(!Ask("移除本机保存的账号、密码和网络信任记录？当前上网连接会保留。"))return;
            if(!Vault.Delete()){Text("Feedback").Text="无法删除凭据。";return;}
            Username.Text=user="";Pwd.Clear();heldNetwork=null;selectedForLogin=webLink=null;opt.Auto=false;opt.Blocked=false;opt.Networks.Clear();
            Text("Feedback").Text="已移除账户。";Persist();UpdateAccount();Reset();Log("已移除本机账户");
        });
        BindNetworks();
        Click("ClearLogs",()=>{
            logs.Clear();opt.Drop=opt.Elapsed="暂无";Persist();Options.WriteLogs(logs);UpdateLogs();
        });
    }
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
        Theme(opt.Theme);Bind();BindUpdates();Page(!preview && user==""?1:0);Stats();UpdateAccount();
        foreach(var box in new[]{Box("Auto"),Box("Notify"),Box("Startup"),Box("CheckUpdates"),trayAuto})WireSwitch(box);
        if(demo)return;
        StartTray();
        if(diagnose)return; // Local inspection only. No monitoring, timers or network subscriptions.
        w.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;Hide();}};
        SystemEvents.UserPreferenceChanged+=Pref;
        StartMonitoring();
    }
    void Hide(){CancelLogin();CloseNetworks();Pwd.Clear();EndCover();StopPulse();w.Hide();}
    public void Show(){
        DismissTray();w.Show();w.WindowState=WindowState.Normal;w.Activate();
        if(page==1 && Username.Text=="" && !NetworkOpen && !SigningIn)Username.Focus();
    }
    void Pref(object s,UserPreferenceChangedEventArgs e)=>w.Dispatcher.BeginInvoke(new Action(()=>{if(opt.Theme==0)Theme(0);}));
    void Quit(){
        if(installing)return;
        if(downloading){exitAfterDownload=true;updateCancel?.Cancel();return;}
        updateCancel?.Cancel();
        quitting=true;StopMonitoring();trayPanel.Close();tray?.Dispose();trayIcon?.Dispose();
        if(timer!=null)SystemEvents.UserPreferenceChanged-=Pref;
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
        if(last!=title && SigningIn && page==0 && Animate){
            To(Text("State"),Alpha,.55,0,Out);To(Text("State"),Alpha,1,160,Blend);
        }
        Text("State").Text=title;Text("Detail").Text=note;
        Text("Mode").Text=net?.Type??"—";Text("IP").Text=net?.CanProbe==true?net.Ip:"—";
        MenuPart<TextBlock>("TrayState").Text=title;
        MenuPart<TextBlock>("TrayMode").Text=net?.Type??"";
        Dot();Stats();UpdateAccount();
        if(last!=title){
            if(tray!=null)tray.Text="HUBU NetAuth · "+title;
            last=title;if(Trusted)Log(title+"   ·   "+note);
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
                        probe.w.Opacity=0;probe.w.ShowInTaskbar=false;probe.w.ShowActivated=false;
                        probe.w.Show();probe.Page(1);probe.Page(3);probe.Page(0);probe.Hide();
                        if(probe.w.IsVisible || !probe.tray.Visible)return;
                        probe.w.Show();probe.w.UpdateLayout();
                        Environment.ExitCode=11;
                        var local=await Task.Run(Link.Candidates);
                        Environment.ExitCode=local.Count>0?0:12;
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
                ui.w.Dispatcher.BeginInvoke(new Action(()=>ui.Run()));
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
