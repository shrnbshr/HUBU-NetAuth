using System;
using System.Collections.Generic;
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
    volatile CancellationTokenSource cancel,identifying;
    int networkEpoch,queued;
    int Epoch=>Volatile.Read(ref networkEpoch);

    void StartMonitoring(){
        timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(s,e)=>{
            if(connected && w.IsVisible && page==0)Stats();
            if(!busy && DateTime.UtcNow>=due)Run(false);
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
        Interrupt(cancel);Interrupt(identifying);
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
        Interrupt(cancel);Interrupt(identifying);
        if(Interlocked.Exchange(ref queued,1)!=0 || w.Dispatcher.HasShutdownStarted)return;
        w.Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(()=>{
            Interlocked.Exchange(ref queued,0);
            if(quitting)return;
            Reset(true);
            connections.Clear();
            net=null;
            CancelProof();
            UpdateAccount();
        }));
    }
    void DropSession(){portal?.Dispose();portal=null;}
    void Schedule(int seconds,bool parked=false){
        due=DateTime.UtcNow.AddSeconds(seconds);
        if(timer!=null && !quitting)timer.Interval=TimeSpan.FromSeconds(parked?seconds:1);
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
        if(selected==null)Display("等待连接","接入已信任的校园网后，将自动恢复检测");
        else if(selected.Wifi && string.IsNullOrEmpty(selected.Ssid)){
            Display("等待确认","无法读取当前 Wi-Fi 名称，已暂停检测。请检查无线连接");
            interval=15;
        }else if(selected.Wifi && !selected.CampusWifi)
            Display("非校园网","已暂停检测，接入已信任的校园网后自动恢复");
        else if(!selected.CanProbe){
            Display("等待连接","暂时无法确认网卡或网关信息，已暂停检测");
            interval=12;
        }else if(opt.Networks.Any(r=>r.Pending && r.Matches(selected)))
            Display("等待确认","旧版网络需要重新确认，请先识别当前校园网");
        else Display("等待确认",selected.Wifi?"已连接 "+selected.Ssid+"，请先确认校园网身份":
                "这条有线连接尚未识别。在学校时，点下方按钮确认");
        Schedule(interval,true);
        Text("Foot").Text="仅检查本机网络状态    ·    校园网检测已暂停";
    }
    async Task Check(bool manual,CancellationToken ct){
        int epoch=Epoch;
        var links=await Snapshot(ct);
        if(epoch!=Epoch)throw new InvalidOperationException();
        connections=links;
        var selected=Link.Select(links,opt);
        if(!Link.Same(lastObserved,selected)){
            DropSession();wasOnline=false;submitted=default;
        }
        lastObserved=net=selected;
        RefreshManager();
        // No background or refresh traffic on any unconfirmed link, including
        // a matching SSID. Only the explicit identification flow can probe it.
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
        if(state==State.Offline && (wasOnline || manual || opt.Auto)){
            await Task.Delay(2000,ct);
            reply=await portal.Status(ct);state=reply.Classify(selected);
        }
        await VerifyLink(selected,epoch,ct);
        if(state==State.Unknown || !opt.IsTrusted(selected))throw new InvalidOperationException();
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
        if(state==State.Dialing){Display("等待拨号","校园网已认证，正在等待运营商响应");Schedule(4);return;}
        if(state==State.DialError){Display("拨号异常","已通过认证，请在校园网网页检查拨号状态");return;}
        if(wasOnline){opt.Drop=DateTime.Now.ToString("MM-dd HH:mm:ss");Persist();wasOnline=false;}
        if(user=="" || opt.Blocked || (!manual&&!opt.Auto)){
            Display("未连接",user==""?"请先设置校园网账户":opt.Blocked?"请核对账户，或在学校网页完成验证":"自动重连已暂停");return;
        }
        if(!retry.Ready(DateTime.UtcNow)){
            Display("等待重试","下次尝试时间  "+retry.Next.ToLocalTime().ToString("HH:mm:ss"));return;
        }
        // Require a new, IP-matched portal session before accessing the vault.
        DropSession();portal=newPortal();
        await portal.Init(selected,()=>Present(selected,epoch),ct);
        ct.ThrowIfCancellationRequested();
        var status=(await portal.Status(ct)).Classify(selected);
        await VerifyLink(selected,epoch,ct);
        bool Allowed()=>epoch==Epoch && !ct.IsCancellationRequested && Link.Same(net,selected) &&
            opt.IsTrusted(selected) && !opt.Blocked && (manual || opt.Auto);
        if(status==State.Unknown || !Allowed())throw new InvalidOperationException();
        if(status!=State.Offline){Schedule(1);return;}
        var password=getPassword(user);
        if(string.IsNullOrEmpty(password)){Pause("请重新保存本机账户");return;}
        Display("正在认证","已确认本机离线，正在重新连接校园网");
        var attempt=DateTime.UtcNow;
        retry.Attempts.Enqueue(attempt);retry.Delay(attempt);
        var issue=await portal.Login(user,password,Allowed,ct);
        password=null;
        await VerifyLink(selected,epoch,ct);
        if(!Allowed())throw new InvalidOperationException();
        if(issue!=null){Pause(issue);return;}
        submitted=attempt;
        Display("等待拨号","已提交认证，即将核实连接状态");
        Schedule(3);
    }
    void Pause(string reason){
        opt.Blocked=true;opt.Auto=false;submitted=default;Persist();
        Display("认证暂停",reason);Notify(reason);
    }
    async void Run(bool manual){
        if(busy || quitting || identifying!=null || Volatile.Read(ref queued)!=0)return;
        busy=true;
        Pulse();
        cancel=new CancellationTokenSource();
        try{await Check(manual,cancel.Token);}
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
            if(!stopped && Trusted)
                Text("Foot").Text="上次检测   "+DateTime.Now.ToString("HH:mm:ss")+"    ·    "+(opt.Auto&&!opt.Blocked?"自动重连已开启":"仅监测");
        }
    }
}
}
