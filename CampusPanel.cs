using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Hubu {
internal partial class App {
    readonly TranslateTransform networkSlide=new TranslateTransform();
    KnownNetwork editing;
    string pendingRemoval,managerContents;
    IInputElement previousFocus;
    bool NetworkOpen=>Part("NetworkLayer").Visibility==Visibility.Visible && Part("NetworkLayer").IsHitTestVisible;

    void Feedback(string text){
        var note=Text("Feedback");
        if(note.Text==text)return;
        note.Text=text;
        if(Animate && page==1 && !string.IsNullOrEmpty(text)){
            To(note,Alpha,.55,0,Out);To(note,Alpha,1,160,Blend);
        }
    }
    void SetLoginBusy(bool running){
        Username.IsReadOnly=running;
        Pwd.IsEnabled=!running;
        B("Manage").IsEnabled=B("SwitchBack").IsEnabled=!running;
        B("Forget").Content=running?"取消登录":"移除账户";
        Text("LoginLabel").Text=running?"正在登录":"登录并启用";
        Part("LoginArrow").Visibility=running?Visibility.Hidden:Visibility.Visible;
        var arc=Part("LoginArc");
        arc.Visibility=running?Visibility.Visible:Visibility.Hidden;
        var rotation=(RotateTransform)arc.RenderTransform;
        rotation.BeginAnimation(RotateTransform.AngleProperty,null);
        B("Save").ClearValue(UIElement.OpacityProperty);
        if(running){
            Feedback("正在登录校园网，请稍候。");
            B("Save").Opacity=1;
            if(page==1 && Animate && Movement)
                rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,
                    TimeSpan.FromMilliseconds(900)){RepeatBehavior=RepeatBehavior.Forever});
            UpdateAccount();
        }
    }
    void NetworkSummary(){
        var link=FormLink;
        bool trusted=opt.IsTrusted(link);
        var known=opt.Networks.FirstOrDefault(n=>n.Matches(link));
        Text("CurrentNet").Text=trusted?known.Display:link?.Label??"未连接网络";
        Text("CurrentNet").ToolTip=trusted?link.Label:null;
        Text("ConnectionGlyph").Text=link==null?"\uE774":link.Wifi?"\uE701":"\uE839";
        string hint=link==null?"请连接 Wi-Fi 或插上网线。":
            link.Wifi && string.IsNullOrEmpty(link.Ssid)?DetectionPaused+" · 无法读取 Wi-Fi 名称":
            link.Wifi && !link.CampusWifi?DetectionPaused+" · 不支持当前 Wi-Fi":
            !link.CanProbe?"正在连接，稍后会自动检查。":
            trusted?"已记住":Link.Same(link,net)?Text("State").Text:NetworkPending;
        Text("TrustNote").Text=hint+(link?.CanProbe==true?"    ·    "+link.Ip:"");
        Text("Consent").Text=link?.CanProbe==true?
            "登录成功后，这台电脑会记住账号和网络，掉线后自动重连。":
            link?.Wifi==true && string.IsNullOrEmpty(link.Ssid)?WifiNameUnavailable:
            "请连接 HUBU-STUDENT、HUBU-WLAN 或通过网线接入校园网。";
        B("SwitchBack").Visibility=selectedForLogin!=null?Visibility.Visible:Visibility.Collapsed;
        B("Website").IsEnabled=!SigningIn && CanVisit(link);
        B("Website").ToolTip=CanVisit(link)?"在浏览器中打开学校认证页":"确认校园网后，可在这里处理网页验证";
    }
    bool CanVisit(Link link)=>link!=null && link.CanProbe &&
        (Link.Same(webLink,link) || opt.IsTrusted(link) && portal?.Current(link)==true);
    async void Web(){
        var link=FormLink;
        if(!CanVisit(link) || SigningIn)return;
        int epoch=Epoch;
        try{
            await VerifyLink(link,epoch,CancellationToken.None);
            if(epoch==Epoch && !SigningIn && !quitting && CanVisit(link) && Link.Same(link,FormLink))
                LaunchSite(Portal.Root+"/");
        }catch{webLink=null;Reset();UpdateAccount();}
    }

    void BindNetworks(){
        Part("NetworkCard").RenderTransform=networkSlide;
        Click("Manage",ManageNetworks);
        Click("SwitchBack",()=>SelectLoginLink(null));
        Click("NetworkClose",()=>{if(editing==null)CloseNetworks();else ManageNetworks();});
        Click("NetworkAccept",()=>{
            if(editing==null || !opt.Networks.Contains(editing))return;
            string value=Find<TextBox>("Alias").Text.Trim();
            editing.Name=value.Length==0?editing.Kind:value;
            Persist();UpdateAccount();ManageNetworks();
        });
        w.PreviewKeyDown+=(s,e)=>{
            if(e.Key!=Key.Escape)return;
            if(NetworkOpen){CloseNetworks();e.Handled=true;}
            else if(SigningIn){CancelLogin();e.Handled=true;}
        };
    }
    void SelectLoginLink(Link link){
        CloseNetworks();
        if(link!=null && !connections.Any(n=>Link.Same(n,link)))return;
        selectedForLogin=link;
        Pwd.Clear();Feedback("");
        UpdateAccount();
    }
    void OpenNetworks(){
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
        editing=null;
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
    void Rename(KnownNetwork item){
        editing=item;
        Text("NetworkTitle").Text="编辑备注";
        Text("NetworkSubtitle").Text=item.Kind;
        B("NetworkClose").Content="取消";
        B("NetworkAccept").Visibility=Visibility.Visible;
        Part("ManagerBody").Visibility=Visibility.Collapsed;
        Part("NameField").Visibility=Visibility.Visible;
        var field=Find<TextBox>("Alias");
        field.Text=item.Display;field.Focus();field.SelectAll();
    }
    void ManageNetworks(){
        if(SigningIn)return;
        editing=null;
        Part("ManagerBody").Visibility=Visibility.Visible;
        Part("NameField").Visibility=Visibility.Collapsed;
        OpenNetworks();
        Text("NetworkTitle").Text="管理校园网";
        Text("NetworkGlyph").Text="\uE72E";
        B("NetworkClose").Content="完成";
        B("NetworkAccept").Visibility=Visibility.Collapsed;
        pendingRemoval=managerContents=null;
        Find<ScrollViewer>("NetworkScroll").ScrollToTop();
        RefreshManager();
        B("NetworkClose").Focus();
    }
    void RefreshManager(){
        if(editing!=null || !NetworkOpen)return;
        var available=connections.Where(n=>n.CanProbe && !opt.IsTrusted(n)).ToArray();
        var saved=opt.Networks.OrderByDescending(r=>connections.Any(r.Matches)).ToArray();
        var stamp=string.Join(",",connections.Select(n=>n.Key+n.Ip+n.Index))+"|"+string.Join(",",saved.Select(n=>n.Id))+"|"+pendingRemoval;
        if(managerContents==stamp)return;
        managerContents=stamp;
        var rows=Find<StackPanel>("NetworkRows");
        rows.Children.Clear();
        int count=saved.Count(r=>!r.Pending);
        Text("NetworkSubtitle").Text="已记住 "+count+" 个网络"+(count==saved.Length?"":"    ·    "+(saved.Length-count)+" 条旧记录待确认");
        foreach(var n in available){
            var legacy=saved.Any(r=>r.Pending && r.Matches(n));
            AddRow(n.Label,(legacy?"待确认":"尚未记住")+"    ·    "+n.Ip,"选择",()=>SelectLoginLink(n));
        }
        foreach(var item in saved){
            var current=connections.FirstOrDefault(item.Matches);
            string detail=(item.Pending?"旧版待确认":current==null?"未连接":"当前连接")+
                "    ·    "+(item.Display==item.Kind || item.Pending?"":item.Kind+"    ·    ")+item.Id.Substring(0,6);
            if(pendingRemoval==item.Id)AddRow(item.Display,"移除后需再次登录","确认移除",()=>{
                opt.Networks.Remove(item);
                pendingRemoval=null;
                if(item.Matches(webLink))webLink=null;
                Reset();Persist();UpdateAccount();RefreshManager();Run();
                Log("已移除一条校园网记录");
            },()=>{pendingRemoval=null;RefreshManager();});
            else AddRow(item.Display,detail,"移除",()=>{pendingRemoval=item.Id;RefreshManager();},
                item.Pending?(Action)null:()=>Rename(item));
        }
        if(rows.Children.Count==0)AddRow("暂无可用网络","成功登录校园网后，此处将显示已记住的网络。",null,null);
        Text("ManageHint").Text=available.Length>0?"选择连接后，回到账户页点击登录才会提交登录信息。":
            "记录仅保存在本机。移除一个网络，不影响其他网络的自动登录。";
    }
    void AddRow(string name,string detail,string label,Action action,Action secondary=null){
        var row=new DockPanel();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        void ButtonFor(string text,Action handler,bool accent){
            var b=new Button{Content=text,Padding=new Thickness(13,9,13,9),Margin=new Thickness(6,0,0,0)};
            b.SetResourceReference(Control.BackgroundProperty,"Paper");
            b.SetResourceReference(Control.ForegroundProperty,accent?"Accent":"Ink");
            b.Click+=(s,e)=>handler();
            WireButton(b);actions.Children.Add(b);
        }
        if(secondary!=null)ButtonFor(label,action,label=="确认移除");
        if(action!=null)ButtonFor(secondary==null?label:label=="移除"?"备注":"取消",secondary??action,label=="选择");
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
