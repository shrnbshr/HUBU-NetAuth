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
    void LocalStatus(Link selected){
        int interval=45;
        if(selected==null)Display("等待连接","请连接校园 Wi-Fi 或插入网线");
        else if(selected.Wifi && string.IsNullOrEmpty(selected.Ssid)){
            Display("等待确认","无法读取当前 Wi-Fi 名称，已暂停检测。请检查无线连接");
            interval=15;
        }else if(selected.Wifi && !selected.CampusWifi)
            Display("非校园网","已暂停检测，接入已信任的校园网后自动恢复");
        else if(!selected.CanProbe){
            Display("等待连接","暂时无法确认网卡或网关信息，已暂停检测");
            interval=12;
        }else Display("等待登录",user=="" || opt.Blocked?"在学校时，使用校园网账号登录即可":
            "仅在校内登录。学校使用 HTTP 明文认证");
        Schedule(interval,true);
        Text("Foot").Text="仅检查本机网络状态    ·    校园网检测已暂停";
    }
    bool AutoAllowed(Link link)=>link!=null && user!="" && opt.Auto && !opt.Blocked && opt.IsTrusted(link) &&
        heldNetwork!=link.Key && !(page==1 && (changedPassword || Username.Text.Trim()!=user));
    void OnlineStatus(Reply reply,string note){
        wasOnline=true;
        started=DateTimeOffset.TryParse(reply.online.AddTime,out var time)?time:(DateTimeOffset?)null;
        Display("已连接",note,true);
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
        if(challenge!=null){if(!opt.Blocked)Pause(challenge.Message);else Display("认证暂停",challenge.Message);return;}
        if(state==State.Unknown)throw new InvalidOperationException();
        if(state==State.Online){
            if(user!="" && !reply.ForAccount(user)){
                heldNetwork=selected.Key;submitted=default;
                OnlineStatus(reply,"在线账号与保存的账号不匹配，自动登录已暂停");
                return;
            }
            heldNetwork=null;
            if(submitted!=default && (DateTime.UtcNow-submitted).TotalSeconds<100){
                opt.Elapsed=(DateTime.UtcNow-submitted).TotalSeconds.ToString("0.0")+" 秒";
                opt.Count++;Persist();Notify("校园网已重新连接");
            }
            retry.Success();submitted=default;
            OnlineStatus(reply,reply.dialCode=="ok:dialup"?"校园网认证通过，运营商拨号成功":"校园网认证通过");
            if(!preview && opt.CheckUpdates && DateTime.UtcNow>=nextUpdate)CheckRelease(true);
            return;
        }
        if(state==State.Dialing){Display("等待拨号","校园网已认证，正在等待运营商响应");Schedule(4);return;}
        if(state==State.DialError){Display("拨号异常","已通过认证，请在校园网网页检查拨号状态");return;}
        if(wasOnline){opt.Drop=DateTime.Now.ToString("MM-dd HH:mm:ss");Persist();wasOnline=false;}
        if(!AutoAllowed(selected)){
            Display("未登录",user==""?"请使用校园网账号登录":opt.Blocked?"请在账户页核对账号或完成网页验证":
                heldNetwork==selected.Key?"请确认账号后手动登录":"自动重连已暂停");return;
        }
        if(!retry.Ready(DateTime.UtcNow)){
            Display("等待重试","下次尝试时间  "+retry.Next.ToLocalTime().ToString("HH:mm:ss"));return;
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
        if(string.IsNullOrEmpty(password)){Pause("请在账户页重新输入密码并登录");return;}
        Display("正在重新认证","已确认本机离线，正在重新连接校园网");
        var attempt=DateTime.UtcNow;
        retry.Attempts.Enqueue(attempt);retry.Delay(attempt);
        LoginIssue issue;
        try{issue=await portal.Login(user,password,Allowed,ct);}
        finally{password=null;}
        await VerifyLink(selected,epoch,ct);
        if(!Allowed())throw new InvalidOperationException();
        if(issue!=null){Pause(issue.Message);return;}
        submitted=attempt;
        Display("等待拨号","已提交认证，即将核实连接状态");
        Schedule(3);
    }
    void LastCheck(){
        Text("Foot").Text="上次检测   "+DateTime.Now.ToString("HH:mm:ss")+"    ·    "+(AutoAllowed(net)?"自动重连已开启":"仅监测");
    }
    void Pause(string reason){
        opt.Blocked=true;opt.Auto=false;submitted=default;Persist();
        Display("认证暂停",reason);Notify(reason);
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
                Display("状态未知","无法确认当前网络，已暂停认证，稍后重试");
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
