using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using State=Hubu.Reply.State;

namespace Hubu {
internal partial class App {
    readonly TranslateTransform networkSlide=new TranslateTransform();
    readonly Stopwatch proofAge=new Stopwatch();
    Link targetLink;
    int proofEpoch;
    string pendingRemoval,managerContents;
    bool manager,proofOnline,canOpenSchool;
    IInputElement previousFocus;
    bool NetworkOpen=>Part("NetworkLayer").Visibility==Visibility.Visible && Part("NetworkLayer").IsHitTestVisible;

    void NetworkSummary(){
        int count=opt.Networks.Count(n=>!n.Pending);
        var known=opt.Networks.FirstOrDefault(n=>n.Matches(net));
        string title=Trusted?known.Display:net?.Label??"等待连接";
        Text("CurrentNet").Text=title+(net?.CanProbe==true?"   ·   "+net.Ip:"");
        Text("CurrentNet").ToolTip=Trusted?net.Label+"    /    "+net.Ip:null;
        Text("TrustNote").Text=(Trusted?"已信任此网络":known!=null?"旧版记录待确认":
            net?.CanProbe==true?"请先识别此网络":"已暂停校园网检测")+"    /    已信任 "+count+" 个网络";
        B("Trust").IsEnabled=net?.CanProbe==true && !Trusted;
        B("Trust").Content=Trusted?"已信任":"识别校园网";
        B("Website").IsEnabled=Trusted && portal?.Current(net)==true;
        B("Website").ToolTip=Trusted?"在浏览器中打开学校认证页":"请先在账户页识别当前校园网";
    }
    void BindNetworks(){
        Part("NetworkCard").RenderTransform=networkSlide;
        Click("Trust",()=>Identify(net));
        Click("Manage",ManageNetworks);
        Click("NetworkClose",CloseNetworks);
        B("NetworkAccept").PreviewMouseLeftButtonDown+=(s,e)=>{
            if(proofOnline && e.ClickCount>1)e.Handled=true;
        };
        Click("NetworkAccept",()=>{
            if(proofOnline)RememberVerified();
            else Identify(targetLink);
        });
        Click("OpenSchool",()=>OpenPage(targetLink,true));
        w.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && NetworkOpen){CloseNetworks();e.Handled=true;}
        };
    }
    void Web()=>OpenPage(net,false);
    async void OpenPage(Link selected,bool fromProbe){
        if(selected==null || preview && !fromProbe)return;
        int epoch=Epoch;
        try{
            await VerifyLink(selected,epoch,CancellationToken.None);
            if(quitting || epoch!=Epoch)return;
            if(fromProbe){
                if(!NetworkOpen || !canOpenSchool || selected!=targetLink || proofEpoch!=epoch)return;
            }else if(!Trusted || !Link.Same(selected,net) || portal?.Current(selected)!=true)return;
            LaunchSite(Portal.Root+"/");
        }catch{if(fromProbe)CancelProof();else Reset();}
    }
    void OpenNetworks(bool showList){
        manager=showList;
        Part("ManagerBody").Visibility=manager?Visibility.Visible:Visibility.Collapsed;
        Part("IdentifyBody").Visibility=manager?Visibility.Collapsed:Visibility.Visible;
        if(NetworkOpen)return;
        previousFocus=Keyboard.FocusedElement;
        var layer=Part("NetworkLayer");
        layer.Visibility=Visibility.Visible;layer.IsHitTestVisible=true;
        bool move=Animate && Movement;
        To(networkSlide,TranslateTransform.YProperty,move?10:0,0,Out);
        To(networkSlide,TranslateTransform.YProperty,0,move?220:0,Out);
        To(layer,Alpha,1,move?180:0,Blend);
        B("NetworkClose").Focus();
    }
    void CloseNetworks(){
        if(!NetworkOpen)return;
        Interrupt(identifying);identifying=null;
        targetLink=null;proofOnline=canOpenSchool=manager=false;
        Find<TextBox>("Alias").Clear();
        var layer=Part("NetworkLayer");
        layer.IsHitTestVisible=false;
        bool move=Animate && Movement;
        To(networkSlide,TranslateTransform.YProperty,6,move?140:0,Out);
        To(layer,Alpha,0,move?130:0,Blend,()=>{
            if(!layer.IsHitTestVisible)layer.Visibility=Visibility.Collapsed;
        });
        if(previousFocus!=null)Keyboard.Focus(previousFocus);
        previousFocus=null;
    }
    void CancelProof(){
        Interrupt(identifying);identifying=null;
        if(!NetworkOpen)return;
        if(manager){RefreshManager();return;}
        Proof("网络状态已变化","已停止本次识别。请确认仍在使用刚才的连接，再重新验证。",
            "如果已切换到其他网络，请关闭后重新选择。","重新验证");
    }
    void Proof(string title,string note,string hint,string action,bool online=false,bool open=false){
        proofOnline=online;canOpenSchool=open;
        Text("ProofTitle").Text=title;Text("ProofNote").Text=note;Text("ProofHint").Text=hint;
        Text("NetworkGlyph").Text=online?"\uE73E":targetLink.Wifi?"\uE701":"\uE839";
        Part("NameField").Visibility=online?Visibility.Visible:Visibility.Collapsed;
        B("OpenSchool").Visibility=open?Visibility.Visible:Visibility.Collapsed;
        B("NetworkClose").Content=action==null?"取消":"暂不添加";
        B("NetworkAccept").Visibility=action==null?Visibility.Collapsed:Visibility.Visible;
        B("NetworkAccept").Content=action;
        B("NetworkAccept").IsEnabled=true;
        var message=Part("ProofMessage");
        To(message,Alpha,Animate && Movement ? .45 : 1,0,Out);
        To(message,Alpha,1,Animate && Movement?160:0,Blend);
    }
    async void Identify(Link link){
        if(link==null || !link.CanProbe || opt.IsTrusted(link) || identifying!=null || quitting)return;
        if(busy)Interrupt(cancel);
        targetLink=link;
        OpenNetworks(false);
        Text("NetworkTitle").Text="识别校园网";
        Text("NetworkSubtitle").Text=link.Label+"    ·    "+link.Ip;
        Proof("正在核对网络","正在核对学校认证页和这张网卡的地址。","本次识别不会读取或提交账号密码。",null);
        B("NetworkClose").Focus();
        int epoch=Epoch;
        using(var op=identifying=new CancellationTokenSource(TimeSpan.FromSeconds(22))){
            try{
                await VerifyLink(link,epoch,op.Token);
                using(var probe=newPortal()){
                    await probe.Init(link,()=>Present(link,epoch),op.Token);
                    var status=(await probe.Status(op.Token)).Classify(link);
                    await VerifyLink(link,epoch,op.Token);
                    op.Token.ThrowIfCancellationRequested();
                    if(identifying!=op || Epoch!=epoch)return;
                    proofEpoch=epoch;
                    if(status==State.Online){
                        proofAge.Restart();
                        string label=link.Label;
                        for(int i=2;opt.Networks.Any(n=>n.Display==label);i++)label=link.Label+" "+i;
                        Find<TextBox>("Alias").Text=label;
                        Proof("本机已在线","学校返回的在线地址与这张网卡一致。信任后，下次接入会自动恢复检测。",
                            "学校使用 HTTP 明文认证。请确认这是学校的网络，再允许程序在这里提交账号和密码。","信任此网络",true);
                    }else if(status==State.Offline){
                        Proof("请先登录校园网","已核对本机地址。请在学校认证页完成登录，再回来验证这台设备是否在线。",
                            "请确认浏览器使用同一条连接，认证地址为 "+Portal.Root+"/","我已登录，重新验证",false,true);
                    }else if(status==State.Dialing || status==State.DialError){
                        Proof("等待拨号成功","学校尚未确认拨号成功，请稍后重新验证。",
                            "只有学校确认本机在线后，才可以信任此网络。","重新验证",false,true);
                    }else throw new InvalidOperationException();
                }
            }catch{
                if(identifying!=op || quitting)return;
                Proof("暂时无法确认","未能核实学校认证页、网卡地址或本机在线状态。请确认当前连接和代理分流设置。",
                      "没有提交账户信息，也没有添加信任记录。","重新验证");
            }finally{if(identifying==op)identifying=null;}
        }
    }
    async void RememberVerified(){
        var link=targetLink;
        if(!proofOnline || link==null || !NetworkOpen || identifying!=null)return;
        B("NetworkAccept").IsEnabled=false;
        try{
            int epoch=proofEpoch;
            await VerifyLink(link,epoch,CancellationToken.None);
            if(!NetworkOpen || !proofOnline || targetLink!=link || quitting)return;
            if(Epoch!=epoch || proofAge.Elapsed>TimeSpan.FromMinutes(2)){CancelProof();return;}
            opt.Remember(link,Find<TextBox>("Alias").Text);
            CloseNetworks();
            Reset();Persist();UpdateAccount();
            Log("已添加可信校园网");
            if(page==1)Text("Feedback").Text="已信任此网络。";
            Run(false);
        }catch{CancelProof();}
    }

    void ManageNetworks(){
        OpenNetworks(true);
        Text("NetworkTitle").Text="管理校园网";
        Text("NetworkGlyph").Text="\uE72E";
        B("NetworkClose").Content="完成";
        B("NetworkAccept").Visibility=Visibility.Collapsed;
        pendingRemoval=managerContents=null;
        Find<ScrollViewer>("NetworkScroll").ScrollToTop();
        RefreshManager();
    }
    void RefreshManager(){
        if(!manager || !NetworkOpen)return;
        var available=connections.Where(n=>n.CanProbe && !opt.IsTrusted(n)).ToArray();
        var saved=opt.Networks.OrderByDescending(r=>connections.Any(r.Matches)).ToArray();
        var stamp=string.Join(",",connections.Select(n=>n.Key+n.Ip))+"|"+string.Join(",",saved.Select(n=>n.Id))+"|"+pendingRemoval;
        if(managerContents==stamp)return;
        managerContents=stamp;
        var rows=Find<StackPanel>("NetworkRows");
        rows.Children.Clear();
        int count=saved.Count(r=>!r.Pending);
        Text("NetworkSubtitle").Text="已信任 "+count+" 个网络"+(count==saved.Length?"":"    ·    "+(saved.Length-count)+" 条旧记录待确认");
        foreach(var n in available){
            var legacy=saved.Any(r=>r.Pending && r.Matches(n));
            AddRow(n.Label,(legacy?"旧版待确认":"尚未识别")+"    ·    "+n.Ip,"识别校园网",()=>Identify(n));
        }
        foreach(var item in saved){
            var current=connections.FirstOrDefault(item.Matches);
            string detail=(item.Pending?"旧版待确认":current==null?"未连接":"当前连接")+
                "    ·    "+(item.Display==item.Kind?"":item.Pending?"":item.Kind+"    ·    ")+item.Id.Substring(0,6);
            if(pendingRemoval==item.Id)AddRow(item.Display,"移除后需重新识别","确认移除",()=>{
                opt.Networks.Remove(item);
                pendingRemoval=null;
                Reset();Persist();UpdateAccount();RefreshManager();Run(false);
                Log("已移除一条校园网记录");
            },()=>{pendingRemoval=null;RefreshManager();});
            else AddRow(item.Display,detail,"移除",()=>{pendingRemoval=item.Id;RefreshManager();});
        }
        if(rows.Children.Count==0)AddRow("暂无可用网络","接入校园网后，可在这里识别并添加。",null,null);
        Text("ManageHint").Text=saved.Any(r=>r.Pending)?"旧版记录暂不用于自动认证。接入对应网络并验证本机在线后，才会恢复信任。":
            "记录仅保存在本机。移除信任后，该网络将停止自动认证，账户和其他网络不受影响。";
    }
    void AddRow(string name,string detail,string label,Action action,Action undo=null){
        var row=new DockPanel();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        void ButtonFor(string text,Action handler,bool accent){
            var b=new Button{Content=text,Padding=new Thickness(13,9,13,9),Margin=new Thickness(6,0,0,0)};
            b.SetResourceReference(Control.BackgroundProperty,"Paper");
            b.SetResourceReference(Control.ForegroundProperty,accent?"Accent":"Ink");
            b.Click+=(s,e)=>handler();
            WireButton(b);actions.Children.Add(b);
        }
        if(undo!=null)ButtonFor(label,action,true);
        if(action!=null)ButtonFor(undo==null?label:"取消",undo??action,label=="识别校园网");
        DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
        var info=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        info.Children.Add(new TextBlock{Text=name,FontWeight=FontWeights.DemiBold,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=name});
        info.Children.Add(new TextBlock{Text=detail,Style=(Style)w.Resources["Note"],Margin=new Thickness(0,5,0,0),TextTrimming=TextTrimming.CharacterEllipsis});
        row.Children.Add(info);
        var panel=new Border{Child=row,CornerRadius=new CornerRadius(12),Padding=new Thickness(16,13,13,13),Margin=new Thickness(0,3,4,5)};
        panel.SetResourceReference(Border.BackgroundProperty,"Soft");
        Find<StackPanel>("NetworkRows").Children.Add(panel);
    }
}
}
