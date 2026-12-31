using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using static Hubu.Tests;

namespace Hubu {
internal partial class App {
    void AssertStatus(string title,string detail){
        Assert(Text("State").Text==title && MenuPart<TextBlock>("TrayState").Text==title &&
               Text("Detail").Text.Contains(detail),"unexpected overview or tray status: "+title);
    }
    // Run only with --home. The app uses in-memory settings. Count and block
    // every portal, credential and browser operation, even on a mistaken match.
    internal async Task ObserveLocalOnly(){
        Assert(preview,"requires an isolated test");
        var ticks=new List<long>();
        var watch=new Stopwatch();
        int clients=0,reads=0,writes=0,browsers=0;
        user="test";opt=new Options{Auto=true,Seconds=5,CheckUpdates=false,Notify=false};
        opt.Remember(Sample(),"sample");
        linksNow=()=>{
            ticks.Add(watch.ElapsedMilliseconds);
            return Task.Run(Link.Candidates).GetAwaiter().GetResult();
        };
        getPassword=n=>{reads++;throw new InvalidOperationException();};
        saveCredential=(n,p)=>{writes++;throw new InvalidOperationException();};
        newPortal=()=>{clients++;throw new InvalidOperationException();};
        openBrowser=url=>browsers++;
        void Verify()=>Assert(clients==0 && reads==0 && writes==0 && browsers==0 && logs.Count==0 &&
            !Trusted && !connected && portal==null,"unexpected external work");
        StartMonitoring();
        try{
            await Check(CancellationToken.None);
            TestClick(B("Refresh"));TestClick(MenuPart<Button>("TrayRefresh"));
            Verify();
            Console.WriteLine("Local mode: "+Text("State").Text+"; scheduled seconds: "+timer.Interval.TotalSeconds);
            ticks.Clear();watch.Start();
            int startEpoch=Epoch;
            await Task.Delay(96000);
            Verify();
            Console.WriteLine("Real local snapshots (ms): "+string.Join(", ",ticks)+
                "; portal clients, secret reads, writes and browsers all zero");
            if(startEpoch==Epoch && timer.Interval.TotalSeconds==45)
                Assert(ticks.Count==2 && Math.Abs(ticks[0]-45000)<3000 &&
                    Math.Abs(ticks[1]-ticks[0]-45000)<3000,"fallback was not on time");
            else Assert(ticks.Count>0,"local fallback did not run");
            foreach(var change in new Action[]{
                ()=>Change(null,EventArgs.Empty),
                ()=>Power(null,new PowerModeChangedEventArgs(PowerModes.Resume)),
                ()=>NetworkChanged(null)}){
                ticks.Clear();watch.Restart();change();
                for(int i=0;i<100 && ticks.Count==0;i++)await Task.Delay(50);
                Verify();Assert(ticks.Count>0,"event did not refresh");
                Console.WriteLine("Simulated change callback: "+ticks[0]+" ms");
            }
        }finally{StopMonitoring();}
    }

    internal async Task SignInScenarios(){
        Assert(preview,"sign-in test needs a temporary window");
        var wire=Sample();
        var wifi=Sample(true,"HUBU-STUDENT",index:2);
        var second=Sample(true,"HUBU-WLAN",index:3);
        var home=Sample(true,"Example-Guest",index:2);
        var ct=CancellationToken.None;
        var links=new List<Link>();
        var sim=new Mock();
        int reads=0,saves=0,browsers=0;
        string saved="";
        linksNow=()=>links.ToList();
        newPortal=()=>new Portal(sim);
        getPassword=n=>{reads++;Assert(n==saved,"wrong vault user");return "test#&";};
        saveCredential=(n,secret)=>{
            Assert(secret=="test#&" && sim.posts>=2 && sim.polls>=2,"unverified password");
            saves++;saved=n;
        };
        openBrowser=url=>{Assert(url==Portal.Root+"/","unexpected page");browsers++;};
        delay=(ms,token)=>Task.CompletedTask;
        async Task ResetCase(string previous,params Link[] candidates){
            Assert(!SigningIn && !busy,"unfinished sign-in");
            CloseNetworks();Page(0);DropSession();
            sim=new Mock();retry=new Retry();
            reads=saves=browsers=0;
            saved=user=previous;
            heldNetwork=null;net=webLink=selectedForLogin=lastObserved=null;
            opt=new Options{Auto=previous!="",Notify=false,CheckUpdates=false};
            links=candidates.ToList();
            await Check(ct);
            Assert(!SigningIn && Volatile.Read(ref queued)==0 &&
                sim.requests==0 && reads==0 && !connected,"background on new network");
        }
        void Fill(){
            Page(1);
            Username.Text="test";Pwd.Password="test#&";
        }
        void Submit()=>TestClick(B("Save"));
        void HomeLogin()=>TestClick(B("MainAction"));
        async Task AwaitStep(Func<bool> ready){
            for(int i=0;i<300 && !ready();i++)await Task.Delay(10);
        }
        async Task Finish(){
            for(int i=0;i<500 && (SigningIn || busy);i++)await Task.Delay(10);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(!SigningIn && !busy,"sign-in did not finish");
        }
        void Unchanged(string expected){
            Assert(saves==0 && saved==expected && user==expected && opt.Networks.Count==0 &&
                   !Trusted && browsers==0,"unverified state became permanent");
        }
        void Capture(string id){
            foreach(int mode in new[]{1,2}){
                Theme(mode);
                SaveView((FrameworkElement)w.Content,"signin-"+id+mode);
            }
        }
        const string offline=@"{""code"":1,""msg"":""未登录""}";
        string Online(string name="test",string dial="ok:dialup",string ip="10.1.1.1")=>
            new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {
                code=0,authCode="ok:radius",enableDial=true,dialCode=dial,online=new {Username=name,UserIpv4=ip}
            });

        await ResetCase("",wire,home,Sample(index:3,physical:false));
        Page(1);Capture("start");
        Fill();
        Assert(B("Save").IsEnabled && Text("Consent").Text.Contains("记住"),"missing first authorization");
        sim.replies.Enqueue(offline);sim.replies.Enqueue(Online(dial:""));sim.replies.Enqueue(Online());
        Submit();await Finish();
        Assert(page==0 && connected && opt.Auto && user=="test" && saved=="test" && Trusted && net==wire &&
               saves==1 && reads==0 && browsers==0 && sim.posts==2 && sim.polls==3 && !changedPassword &&
               opt.Count==0 && !NetworkOpen,"one-click first login");
        var keep=Options.Parse(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(opt));
        AssertStatus("已连接","掉线后会自动重连");
        Assert(Text("AutoNote").Text=="每 "+opt.Seconds+" 秒检查一次，掉线后自动登录。","check interval");
        Assert(keep.IsTrusted(wire) && keep.Auto,"remembered after reload");
        Capture("connected");
        Page(1);Capture("saved");
        foreach(var target in new[]{wire,wifi,second}){
            await ResetCase("test",target);
            AssertStatus("网络待确认",target.Wifi?"确认已连接校园 Wi-Fi":"如已接入有线校园网");
            Assert(action=="login" && Text("AutoNote").Text.Contains("明文传输"),"unverified network login guidance");
            sim.statuses.Enqueue(false);sim.online=true;
            HomeLogin();await Finish();
            Assert(connected && Trusted && opt.Auto && reads==1 && saves==0 && sim.posts==2 &&
                opt.Networks.Single().Kind==target.Label && browsers==0,"one click with saved account");
        }
        await ResetCase("test",wire);opt.Auto=false;
        UpdateAccount();
        Assert(Text("AutoNote").Text.Contains("保持关闭"),"missing manual preference");
        sim.statuses.Enqueue(false);sim.online=true;HomeLogin();await Finish();
        Assert(Trusted && connected && !opt.Auto && reads==1,"manual sign-in must respect disabled switch");
        AssertStatus("已连接","自动重连已关闭");
        Assert(Text("Foot").Text.EndsWith("只检查，不自动登录"),"manual footer");
        await ResetCase("test",wifi);
        sim.online=true;HomeLogin();await Finish();
        Assert(connected && Trusted && reads==0 && saves==0 && sim.posts==0,"already online with saved account");
        await ResetCase("",wire);
        sim.online=true;Fill();Submit();await Finish();
        Assert(connected && !opt.Auto && sim.posts==0 && Text("Feedback").Text.Contains("没法验证新密码"),"unverified new user");
        Assert(Text("Foot").Text.Contains("未提交密码"),"unverified password must be visible");
        Unchanged("");
        await ResetCase("test",wire);
        sim.online=true;Fill();Submit();await Finish();
        Assert(connected && sim.posts==0 && reads==0,"already online with unverified replacement");
        Unchanged("test");
        await ResetCase("other",wire);
        sim.online=true;HomeLogin();await Finish();
        Assert(connected && sim.posts==0 && reads==0,"online account mismatch");
        AssertStatus("已连接","正在使用另一个账号");
        Unchanged("other");
        await ResetCase("other",wire);
        sim.online=true;Fill();Submit();await Finish();
        Assert(sim.posts==0 && reads==0,"cannot bind another saved account to this session");
        Unchanged("other");
        await ResetCase("other",wire);
        sim.statuses.Enqueue(false);sim.online=true;Fill();Submit();await Finish();
        Assert(saved=="test" && user=="test" && Trusted && saves==1 && reads==0,"verified replacement");
        await ResetCase("other",wire);
        var writer=saveCredential;
        saveCredential=(n,p)=>throw new InvalidOperationException();
        sim.statuses.Enqueue(false);sim.online=true;Fill();Submit();await Finish();
        Assert(connected && Text("Feedback").Text.Contains("没能保存账号和密码"),"credential manager write error");
        Unchanged("other");saveCredential=writer;
        Console.WriteLine("Passed: first login, ISP confirmation, both SSIDs, remembered credentials, manual login, online account checks and replacement");

        foreach(string unexpected in new[]{
            @"{""code"":true,""msg"":""未登录""}",@"{""code"":""1"",""msg"":""未登录""}",
            @"{""code"":1,""msg"":""未登录"",""authMsg"":""密码错误""}",
            @"{""code"":1,""msg"":""未登录"",""online"":{""UserIpv4"":""10.1.1.2""}}",
            @"{""code"":1,""msg"":""未登录"",""online"":{""Username"":""other""}}",
            @"{""code"":1,""msg"":""未登录，需要身份验证""}",@"{""code"":1,""msg"":""并未离线""}",
            @"{""code"":1,""msg"":""已在线，请先下线""}",@"{""code"":0,""msg"":""未登录""}"}){
            await ResetCase("test",wire);
            sim.statusBody=unexpected;HomeLogin();await Finish();
            Assert(sim.polls==1 && reads==0 && sim.posts==0 && !connected,"ambiguous status read a password");
            Unchanged("test");
        }
        foreach(var failure in new[]{"bad password","captcha","change","challenge","unknown","truncated",
                    "wrong login","wrong status","wrong IP","no user","ISP failure","timeout","ISP downgrade",
                    "bad check","bad type","late captcha","late change","wrong challenge IP"}){
            await ResetCase("other",wire);
            sim.replies.Enqueue(offline);
            switch(failure){
                case "bad password":sim.checkBody=@"{""code"":1,""msg"":""密码错误""}";break;
                case "captcha":sim.login="2";break;
                case "change":sim.check="1";break;
                case "challenge":sim.loginBody=@"{""code"":1,""msg"":""需要额外验证""}";break;
                case "unknown":sim.checkBody="{}";break;
                case "bad check":sim.checkBody=@"{""code"":0,""isChangePwd"":""0"",""msg"":""密码错误""}";break;
                case "bad type":sim.replies.Enqueue(Online().Replace(":true",":1"));break;
                case "late captcha":sim.replies.Enqueue(@"{""code"":2,""msg"":""需要验证码""}");break;
                case "late change":sim.replies.Enqueue(@"{""code"":1,""isChangePwd"":""1""}");break;
                case "wrong challenge IP":sim.replies.Enqueue(@"{""code"":2,""online"":{""UserIpv4"":""10.1.1.2""}}");break;
                case "truncated":sim.loginBody="{";break;
                case "wrong login":sim.loginBody=Online("other");break;
                case "wrong status":sim.replies.Enqueue(Online("other"));break;
                case "wrong IP":sim.replies.Enqueue(Online(ip:"10.1.1.2"));break;
                case "no user":sim.replies.Enqueue(Online(""));break;
                case "ISP failure":sim.replies.Enqueue(Online(dial:"error"));break;
                case "ISP downgrade":sim.replies.Enqueue(Online().Replace("\"enableDial\":true","\"enableDial\":false").Replace("ok:dialup",""));break;
            }
            Fill();Submit();await Finish();
            Assert(sim.posts<=2 && !changedPassword && !connected && !opt.Blocked &&
                   Text("Feedback").Text.Length>0,"bad result: "+failure);
            Unchanged("other");
            if(failure=="ISP failure")AssertStatus("联网失败","账号已登录");
            if(failure=="bad password"){
                AssertStatus("登录失败","账号或密码有误，请检查后重试。");
                Assert(Text("TrustNote").Text.StartsWith("登录失败"),"account status should reflect the login attempt");
                Assert(sim.posts==1 && Text("Feedback").Text.Contains("密码") && !CanVisit(wire),"password feedback");
                Capture("rejected");
                sim.checkBody=null;sim.statuses.Enqueue(false);sim.online=true;
                Fill();Submit();await Finish();
                Assert(Trusted && saved=="test" && saves==1,"correction after rejected password");
                continue;
            }
            if(failure=="bad check")Assert(sim.posts==1,"ambiguous check allowed another POST");
            if(failure=="wrong challenge IP")Assert(!CanVisit(wire),"unverified status opened the web");
            if(new[]{"captcha","change","challenge","late captcha","late change"}.Contains(failure)){
                Assert(CanVisit(wire),"missing manual recovery: "+failure);
                TestClick(B("Website"));Assert(browsers==1,"manual recovery");
                links.Clear();Web();Assert(browsers==1,"stale manual recovery");
            }
        }
        await ResetCase("test",wire);
        sim.checkBody=@"{""code"":1,""msg"":""密码错误""}";
        HomeLogin();await Finish();await Check(ct);
        Assert(sim.posts==1 && reads==1 && opt.Blocked && !opt.Auto,"rejected saved password");
        Unchanged("test");
        sim.checkBody=null;sim.statuses.Enqueue(false);sim.online=true;
        Fill();Submit();await Finish();
        Assert(Trusted && saved=="test" && saves==1 && !opt.Blocked && opt.Auto,"replace rejected saved password");

        await ResetCase("test",wire);
        sim.checkBody=@"{""code"":1,""msg"":""密码错误""}";
        Fill();
        for(int i=0;i<5;i++){Pwd.Password="test#&";Submit();await Finish();}
        Assert(sim.posts==3 && reads==0 && !opt.Blocked,"manual attempt cap");
        Unchanged("test");
        Console.WriteLine("Passed: rejected credentials, recovery, challenges, stale page, bad data, wrong online user, ISP failure, timeout and retry cap");

        foreach(var path in new[]{"/status","/check","/login","after login"}){
            await ResetCase("test",wire);
            sim.statuses.Enqueue(false);sim.online=true;
            sim.sent=p=>{
                if(path=="after login"?p.EndsWith("/status") && sim.posts==2:p.EndsWith(path))
                    links=new List<Link>{home};
            };
            HomeLogin();await Finish();
            Assert(sim.posts==(path=="/status"?0:path=="/check"?1:2),"post after switch: "+path);
            Unchanged("test");
        }
        await ResetCase("test",wire);
        var gate=new TaskCompletionSource<bool>();
        sim.statusGate=gate.Task;
        HomeLogin();
        await AwaitStep(()=>sim.polls>0 || !SigningIn);
        Assert(SigningIn && sim.polls==1,"expected active login "+SigningIn+" "+sim.polls+" "+Text("State").Text+" "+action);
        AssertStatus("正在登录","正在登录校园网");
        LoginFromForm();Run();TestClick(MenuPart<Button>("TrayRefresh"));
        Assert(sim.polls==1,"concurrent manual and timer requests");
        var aborted=sim.lastToken;
        links=new List<Link>{home};NetworkChanged(null);
        Assert(aborted.IsCancellationRequested,"network event did not cancel immediately");
        gate.SetResult(true);await Finish();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(reads==0 && sim.posts==0 && !SigningIn && !CanVisit(wire),"late preflight");
        AssertStatus("登录已停止","网络已切换");
        Unchanged("test");

        await ResetCase("",wire);
        gate=new TaskCompletionSource<bool>();delay=(ms,token)=>gate.Task;
        Fill();Submit();
        await AwaitStep(()=>sim.posts==2 || !SigningIn);
        Assert(SigningIn && sim.posts==2 && !Trusted && saves==0,"early trust while dialing");
        AssertStatus("正在连接","登录成功");
        TestClick(B("Forget"));gate.SetResult(true);await Finish();
        Assert(!changedPassword && sim.polls==1 && !SigningIn,"cancel during dial");
        AssertStatus("已取消","需要上网时");
        Unchanged("");delay=(ms,token)=>Task.CompletedTask;
        await ResetCase("test",wire);
        links=new List<Link>{Sample(router:4)};HomeLogin();await Finish();
        Assert(sim.requests==0 && reads==0 && FormLink==null,"stale connection retained");
        Unchanged("test");
        await ResetCase("test",wifi,wire);
        Page(1);ManageNetworks();
        var first=(DockPanel)((Border)Find<StackPanel>("NetworkRows").Children[1]).Child;
        TestClick((Button)((StackPanel)first.Children[0]).Children[0]);
        Assert(!NetworkOpen && FormLink==wire && sim.requests==0,"link selection granted trust");
        Assert(Text("TrustNote").Text.StartsWith("网络待确认"),"unverified alternate wired connection");
        sim.statuses.Enqueue(false);sim.online=true;
        Submit();await Finish();
        Assert(Trusted && opt.IsTrusted(wire) && !opt.IsTrusted(wifi),"wrong physical target");
        Console.WriteLine("Passed: explicit interface choice, cancellation before and between requests, late replies and concurrent UI clicks");

        await ResetCase("test",wire);
        opt.Remember(wire,"sample");
        sim.online=true;
        gate=new TaskCompletionSource<bool>();sim.statusGate=gate.Task;
        Run();await AwaitStep(()=>sim.polls>0 || !busy);Assert(busy,"background should be waiting");
        var earlier=sim.lastToken;
        Page(1);Submit();
        Assert(earlier.IsCancellationRequested,"old background session not cancelled");
        gate.SetResult(true);await Finish();
        Assert(Trusted && connected && reads==0 && sim.posts==0,"manual during poll");
        await ResetCase("test",wire);
        opt.Remember(wire,"sample");
        sim.replies.Enqueue(offline);sim.replies.Enqueue(offline);
        sim.replies.Enqueue(@"{""code"":1,""msg"":""未登录"",""isChangePwd"":""1""}");
        await Check(ct);
        Assert(opt.Blocked && reads==0 && sim.posts==0 && !opt.Auto,"late automatic challenge sent credentials");
        AssertStatus("登录暂停","先修改密码");
        await ResetCase("test",wire);
        opt.Remember(wire,"sample");opt.Auto=false;
        await Check(ct);
        AssertStatus("未登录","自动重连已关闭");
        sim.statusBody="{}";await Poll();
        AssertStatus("检测失败","稍后会自动重试");
        sim.statusBody=Online(dial:"error");await Check(ct);
        AssertStatus("联网失败","校园网认证页");
        sim.statusBody=@"{""code"":2}";await Check(ct);
        AssertStatus("登录暂停","需要验证码");
        Assert(CanVisit(wire) && reads==0 && sim.posts==0,"status prompts must not submit credentials");
        await ResetCase("test",wire);
        opt.Remember(wire,"sample");sim.account="unexpected";sim.online=true;
        await Check(ct);sim.online=false;await Check(ct);
        Assert(reads==0 && sim.posts==0 && heldNetwork==wire.Key,"account mismatch must not sign in over existing session");
        await ResetCase("test",home);
        Page(1);
        Fill();Submit();Run();Web();await Finish();
        Assert(!B("Save").IsEnabled && sim.requests==0 && reads==0,"non-campus manual form");
        Unchanged("test");
        await ResetCase("test",wire);
        timer=new DispatcherTimer();
        Schedule(45,true);
        foreach(double ms in new[]{-2,0,0.5,1,15}){
            Assert(PollDue(TimeSpan.FromMilliseconds(ms)) && timer.Interval.TotalSeconds==45,"early tick");
        }
        Assert(!PollDue(TimeSpan.FromMilliseconds(120)) && timer.Interval.TotalMilliseconds==120 &&
            PollDue(TimeSpan.Zero) && timer.Interval.TotalSeconds==45,"re-arm just the remaining interval");
        Schedule(12,true);
        Assert(!PollDue(TimeSpan.FromMilliseconds(21)) && timer.Interval.TotalMilliseconds==50 &&
            PollDue(TimeSpan.Zero) && timer.Interval.TotalSeconds==12,"idle interval and minimum retry");
        Schedule(10);
        Assert(timer.Interval.TotalSeconds==1 && !PollDue(TimeSpan.FromSeconds(9)) &&
            timer.Interval.TotalSeconds==1,"active interval");
        timer=null;
        Console.WriteLine("Passed: login preemption, foreign session hold, blocked home form, timer jitter and low-frequency re-arm");
    }
}
}
