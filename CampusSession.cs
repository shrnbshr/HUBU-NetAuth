using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using State=Hubu.Reply.State;

namespace Hubu {
internal partial class App {
    Portal portal;
    Link lastObserved;
    bool wasOnline;
    Func<List<Link>> linksNow=Link.Candidates;
    Func<Portal> newPortal=()=>new Portal();
    Func<string,string> getPassword=name=>Vault.Read(out var pass,true)==name?pass:null;
    List<Link> connections=new List<Link>();
    volatile CancellationTokenSource cancel,loginOp;
    Task polling=Task.CompletedTask;
    readonly Stopwatch clock=Stopwatch.StartNew();
    TimeSpan due;
    TimeSpan cadence=TimeSpan.FromSeconds(1);
    string heldNetwork;
    int networkEpoch,queued;
    int Epoch=>Volatile.Read(ref networkEpoch);

    void StartMonitoring(){
        timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(s,e)=>{
            if(connected && w.IsVisible && page==0)Stats();
            if(page==2 && w.IsVisible && history.Day!=DateTime.Today)UpdateLogs();
            if(!busy && loginOp==null && PollDue(due-clock.Elapsed))Run();
        };
        SystemEvents.PowerModeChanged+=Power;
        NetworkChange.NetworkAddressChanged+=Change;
        NetworkChange.NetworkAvailabilityChanged+=Change;
        WindowsLinks.Watch(NetworkChanged,true);
        timer.Start();
    }
    void StopMonitoring(){
        if(timer==null)return;
        timer.Stop();
        SystemEvents.PowerModeChanged-=Power;
        NetworkChange.NetworkAddressChanged-=Change;
        NetworkChange.NetworkAvailabilityChanged-=Change;
        WindowsLinks.Watch(NetworkChanged,false);
        Interlocked.Increment(ref networkEpoch);
        Interrupt(cancel);Interrupt(loginOp);
        DropSession();
    }
    void Change(object sender,EventArgs args)=>NetworkChanged(sender);
    void Power(object sender,PowerModeChangedEventArgs args){
        if(args.Mode==PowerModes.Resume || args.Mode==PowerModes.Suspend)NetworkChanged(sender);
    }
    static void Interrupt(CancellationTokenSource op){
        try{op?.Cancel();}catch(ObjectDisposedException){}
    }
    void NetworkChanged(object sender){
        // Invalidate in the callback, even if the dispatcher is still busy.
        Interlocked.Increment(ref networkEpoch);
        Interrupt(cancel);Interrupt(loginOp);
        if(Interlocked.Exchange(ref queued,1)!=0 || w.Dispatcher.HasShutdownStarted)return;
        w.Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(()=>{
            Interlocked.Exchange(ref queued,0);
            if(quitting)return;
            Reset(true);
            connections.Clear();
            net=null;
            selectedForLogin=webLink=null;
            Pwd.Clear();
            if(NetworkOpen)RefreshManager();
            UpdateAccount();
        }));
    }
    void DropSession(){portal?.Dispose();portal=null;}
    void Schedule(int seconds,bool parked=false){
        due=clock.Elapsed+TimeSpan.FromSeconds(seconds);
        cadence=TimeSpan.FromSeconds(parked?seconds:1);
        if(timer!=null && !quitting)timer.Interval=cadence;
    }
    // The dispatcher and the monotonic deadline can differ by one Windows tick.
    // Never wait another full idle interval if the timer fires a little early.
    bool PollDue(TimeSpan remaining){
        if(remaining.TotalMilliseconds<=20){
            if(timer!=null && timer.Interval!=cadence)timer.Interval=cadence;
            return true;
        }
        if(timer!=null && remaining<timer.Interval)
            timer.Interval=TimeSpan.FromMilliseconds(Math.Max(50,Math.Ceiling(remaining.TotalMilliseconds)));
        return false;
    }
    void Reset(bool preserveStats=false){
        Interrupt(cancel);
        DropSession();
        if(!preserveStats){submitted=default;wasOnline=false;}
        Schedule(1);
    }
    async Task<List<Link>> Snapshot(CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        var links=preview?linksNow():await Task.Run(linksNow,ct);
        ct.ThrowIfCancellationRequested();
        return links;
    }
    bool Present(Link selected,int epoch)=>Epoch==epoch && linksNow().Any(n=>Link.Same(n,selected)) && Epoch==epoch;
    async Task VerifyLink(Link selected,int epoch,CancellationToken ct){
        if(Epoch!=epoch || !(await Snapshot(ct)).Any(n=>Link.Same(n,selected)) || Epoch!=epoch)
            throw new InvalidOperationException();
    }
    const string NetworkPending="网络待确认";
    const string DetectionPaused="检测已暂停";
    const string WifiNameUnavailable="无法读取 Wi-Fi 名称，请重新连接后重试。";
    void LocalNotice(string title,string note){
        Display(title,note);
        Text("Foot").Text=title==DetectionPaused?"连接已记住的校园网后将自动恢复检测":"校园网检测已暂停";
    }
    void LocalStatus(Link selected){
        int interval=45;
        if(selected==null)LocalNotice("未连接网络","请连接 Wi-Fi 或插上网线。");
        else if(selected.Wifi && string.IsNullOrEmpty(selected.Ssid)){
            LocalNotice(DetectionPaused,WifiNameUnavailable);
            interval=15;
        }else if(selected.Wifi && !selected.CampusWifi)
            LocalNotice(DetectionPaused,"当前 Wi-Fi 不在支持列表中。");
        else if(!selected.CanProbe){
            LocalNotice("正在连接","网络还没准备好，稍后会自动检查。");
            interval=12;
        }else LocalNotice(NetworkPending,selected.CampusWifi?
            "确认已连接校园 Wi-Fi 后，请点击「登录校园网」。":"如已接入有线校园网，请点击「登录校园网」。");
        Schedule(interval,true);
    }
    bool AutoAllowed(Link link)=>link!=null && user!="" && opt.Auto && !opt.Blocked && opt.IsTrusted(link) &&
        heldNetwork!=link.Key && !(page==1 && (changedPassword || Username.Text.Trim()!=user));
    const string OtherAccount="正在使用另一个账号，已暂停自动登录。";
    const string Connecting="登录成功，正在连接网络。";
    void OnlineStatus(Reply reply,string note=null){
        wasOnline=true;
        started=DateTimeOffset.TryParse(reply.online.AddTime,out var time)?time:(DateTimeOffset?)null;
        Display("已连接",note??(opt.Auto?"已登录校园网，掉线后会自动重连。":"已登录校园网，自动重连已关闭。"),true);
    }
    async Task Check(CancellationToken ct){
        int epoch=Epoch;
        var links=await Snapshot(ct);
        if(epoch!=Epoch)throw new InvalidOperationException();
        connections=links;
        var selected=Link.Select(links,opt);
        if(!Link.Same(lastObserved,selected)){
            DropSession();wasOnline=false;submitted=default;
            if(lastObserved?.Key!=selected?.Key)heldNetwork=null;
            webLink=null;
        }
        lastObserved=net=selected;
        if(selectedForLogin!=null && !links.Any(n=>Link.Same(n,selectedForLogin))){
            selectedForLogin=null;Pwd.Clear();
        }
        RefreshManager();
        // No background or refresh traffic on any unconfirmed link, including
        // a matching SSID. Only a deliberate sign-in can probe a new link.
        if(!Trusted){DropSession();LocalStatus(selected);return;}
        Schedule(opt.Seconds);
        if(portal==null || !portal.Current(selected)){
            DropSession();
            portal=newPortal();
            await portal.Init(selected,()=>Present(selected,epoch),ct);
        }
        ct.ThrowIfCancellationRequested();
        var reply=await portal.Status(ct);
        var state=reply.Classify(selected);
        if(state==State.Offline && (wasOnline || AutoAllowed(selected))){
            await Task.Delay(2000,ct);
            reply=await portal.Status(ct);state=reply.Classify(selected);
        }
        await VerifyLink(selected,epoch,ct);
        if(!opt.IsTrusted(selected))throw new InvalidOperationException();
        if(!reply.MatchesDevice(selected))throw new InvalidOperationException();
        var challenge=LoginIssue.Challenge(reply);
        if(challenge!=null){if(!opt.Blocked)Pause(challenge.Message);else Display("登录暂停",challenge.Message);return;}
        if(state==State.Unknown)throw new InvalidOperationException();
        if(state==State.Online){
            if(user!="" && !reply.ForAccount(user)){
                heldNetwork=selected.Key;submitted=default;
                OnlineStatus(reply,OtherAccount);
                return;
            }
            heldNetwork=null;
            if(submitted!=default && (DateTime.UtcNow-submitted).TotalSeconds<100){
                opt.Elapsed=(DateTime.UtcNow-submitted).TotalSeconds.ToString("0.0")+" 秒";
                opt.Count++;Persist();Notify("校园网已重新连接");
            }
            retry.Success();submitted=default;
            OnlineStatus(reply);
            if(!preview && opt.CheckUpdates && DateTime.UtcNow>=nextUpdate)CheckRelease(true);
            return;
        }
        if(state==State.Dialing){Display("正在连接",Connecting);Schedule(4);return;}
        if(state==State.DialError){Display("联网失败",LoginIssue.DialFailure.Message);return;}
        if(wasOnline){opt.Drop=DateTime.Now.ToString("MM-dd HH:mm:ss");Persist();wasOnline=false;}
        if(!AutoAllowed(selected)){
            Display("未登录",user==""?"请点「登录校园网」，输入账号和密码。":opt.Blocked?"请在「账户」检查账号和密码，再登录。":
                !opt.Auto?"自动重连已关闭。需要上网时，点「登录校园网」。":"请确认账号后，点「登录校园网」。");return;
        }
        if(!retry.Ready(DateTime.UtcNow)){
            Display("等待重试","将在 "+retry.Next.ToLocalTime().ToString("HH:mm:ss")+" 自动重试。");return;
        }
        // Require a new, IP-matched portal session before accessing the vault.
        DropSession();portal=newPortal();
        await portal.Init(selected,()=>Present(selected,epoch),ct);
        ct.ThrowIfCancellationRequested();
        var fresh=await portal.Status(ct);
        await VerifyLink(selected,epoch,ct);
        bool Allowed()=>epoch==Epoch && !ct.IsCancellationRequested && Link.Same(net,selected) &&
            AutoAllowed(selected);
        if(!Allowed() || !fresh.MatchesDevice(selected))throw new InvalidOperationException();
        challenge=LoginIssue.Challenge(fresh);
        if(challenge!=null){Pause(challenge.Message);return;}
        var status=fresh.Classify(selected);
        if(status==State.Unknown)throw new InvalidOperationException();
        if(status!=State.Offline){Schedule(1);return;}
        var password=getPassword(user);
        if(string.IsNullOrEmpty(password)){Pause("请在「账户」重新输入密码并登录。");return;}
        Display("正在重连","校园网掉线了，正在自动登录。");
        var attempt=DateTime.UtcNow;
        retry.Attempts.Enqueue(attempt);retry.Delay(attempt);
        LoginIssue issue;
        try{issue=await portal.Login(user,password,Allowed,ct);}
        finally{password=null;}
        await VerifyLink(selected,epoch,ct);
        if(!Allowed())throw new InvalidOperationException();
        if(issue!=null){Pause(issue.Message,issue==LoginIssue.DialFailure?"联网失败":"登录暂停");return;}
        submitted=attempt;
        Display("正在连接",Connecting);
        Schedule(3);
    }
    void LastCheck(){
        Text("Foot").Text="上次检测   "+DateTime.Now.ToString("HH:mm:ss")+"    ·    "+(AutoAllowed(net)?"自动重连已开启":"只检查，不自动登录");
    }
    void Pause(string reason,string title="登录暂停"){
        opt.Blocked=true;opt.Auto=false;submitted=default;Persist();
        Display(title,reason);Notify(reason);
    }
    void Run(){
        if(busy || quitting || loginOp!=null || Volatile.Read(ref queued)!=0)return;
        polling=Poll();
    }
    async Task Poll(){
        busy=true;
        Pulse();
        cancel=new CancellationTokenSource();
        try{await Check(cancel.Token);}
        catch(Exception){
            DropSession();
            if(!cancel.IsCancellationRequested){
                if(Trusted)Display("检测失败","暂时查不到登录状态，稍后会自动重试。");
                else LocalNotice(DetectionPaused,"暂时无法获取网络信息，稍后将自动重试。");
                Schedule(Math.Max(10,opt.Seconds),!Trusted);
            }
        }
        finally{
            bool stopped=cancel.IsCancellationRequested;
            if(stopped){DropSession();Schedule(1);}
            cancel.Dispose();cancel=null;busy=false;
            if(!stopped && Trusted)LastCheck();
        }
    }
}
}
