using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using State=Hubu.Reply.State;
using static Hubu.Tests;

namespace Hubu {
internal partial class App {
    // All links, replies, settings and account accesses in these tests are synthetic.
    internal async Task CheckNetworks(){
        var ct=CancellationToken.None;
        var wire=Sample();
        var student=Sample(true,"HUBU-STUDENT",index:2);
        var wlan=Sample(true,"HUBU-WLAN",index:2);
        var home=Sample(true,"Home-Example",index:2);
        var hotspot=Sample(true,"Example-Hotspot","192.168.1.2",2,gateway:"192.168.1.1");
        var otherWire=Sample(router:3);
        var tun=Sample(false,index:3,physical:false);
        var links=new List<Link>();
        var sim=new Mock();
        int created=0,reads=0,browser=0;
        user="test";opt.Auto=true;delay=(ms,token)=>Task.CompletedTask;
        linksNow=()=>links.ToList();
        newPortal=()=>{created++;return new Portal(sim);};
        getPassword=name=>{reads++;return "test#&";};
        openBrowser=url=>{Assert(url==Portal.Root+"/","unexpected browser target");browser++;};
        void Connect(params Link[] next){links.Clear();links.AddRange(next);}
        async Task Until(Func<bool> done){
            for(int i=0;i<500 && !done();i++)await Task.Delay(10);
            Assert(done(),"asynchronous test timed out");
        }
        async Task Settle(){
            await Until(()=>!SigningIn && !busy);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        async Task Capture(string name){
            foreach(var theme in new[]{1,2}){
                Theme(theme);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var root=(FrameworkElement)w.Content;
                root.InvalidateMeasure();
                SaveView(root,"network-"+name+theme);
            }
        }
        // Even a valid old fingerprint cannot supply the missing proof of a campus login.
        var legacy=wire.Adapter.ToString("B")+"|"+wire.Gateway+"|"+wire.GatewayMac;
        opt=Options.Parse(new JavaScriptSerializer().Serialize(new {
            Auto=true,Seconds=15,Theme=2,Notify=false,CheckUpdates=false,Count=4,
            Trusted=new[]{legacy,legacy,"malformed",null}
        }));
        Assert(opt.Auto && !opt.Notify && opt.Seconds==15 && opt.Theme==2 && !opt.CheckUpdates && opt.Count==4 &&
               opt.Networks.Count==1 && opt.Networks[0].Pending && opt.Networks[0].Matches(wire) && !opt.IsTrusted(wire),
               "legacy migration");
        string migrated=new JavaScriptSerializer().Serialize(opt);
        Assert(!migrated.Contains(wire.Gateway) && !migrated.Contains(wire.GatewayMac) &&
               !migrated.Contains(wire.Adapter.ToString("B")) && Options.Parse(migrated).Networks[0].Pending,"legacy privacy");
        opt.Remember(student,"教学楼");
        foreach(var blocked in new[]{home,hotspot,Sample(true,"Example-Home","192.168.1.3",2,gateway:"192.168.1.1"),
            Sample(true,"hubu-student",index:2),Sample(true,"HUBU-WLAN "),Sample(true,"HUBU-STUDENT\u0000"),
            Sample(true,"HUBU-STUDENT-Guest"),Sample(true,null),Sample(true,""),Sample(router:0),tun,
            Sample(true,"HUBU-WLAN",physical:false),Sample(ip:"169.254.1.1"),Sample(gateway:null)}){
            Connect(blocked,tun);
            Assert(!blocked.CanProbe && !opt.IsTrusted(blocked),"blocked identity");
            await Check(ct);await Check(ct);Run();
            SignIn(blocked,user,false,false);Web();
            Assert(!NetworkOpen && portal==null && !connected,"local guard");
            if(blocked.Physical && blocked.Wifi && !blocked.CampusWifi){
                AssertStatus("检测已暂停",string.IsNullOrEmpty(blocked.Ssid)?"无法读取 Wi-Fi 名称":"当前 Wi-Fi 不在支持列表中。");
                Assert(action!="login" && Text("Foot").Text.Contains("自动恢复检测") &&
                       Text("TrustNote").Text.StartsWith("检测已暂停"),"blocked Wi-Fi controls");
            }
            if(blocked.Physical && !blocked.Wifi)AssertStatus("正在连接","网络还没准备好");
            if(blocked==home)await Capture("home");
        }
        Connect();await Check(ct);
        Assert(net==null,"unplug");
        AssertStatus("未连接网络","插上网线");
        var enumerate=linksNow;
        try{
            linksNow=()=>throw new InvalidOperationException();
            await Poll();
            AssertStatus("检测已暂停","暂时无法获取网络信息");
        }finally{linksNow=enumerate;}
        Connect(wire,home,tun);
        await Check(ct);await Check(ct);
        Assert(net==wire && action=="login","new wire");
        AssertStatus("网络待确认","如已接入有线校园网，请点击「登录校园网」。");
        Assert(Text("TrustNote").Text.StartsWith("网络待确认"),"pending wired status on account page");
        Assert(reads==0 && created==0 && sim.requests==0 && browser==0,"home or unknown traffic");
        await Capture("legacy");
        // Reject a challenge without passing any credentials to the school.
        sim.statusBody=@"{""code"":2,""msg"":""需要验证码""}";
        TestClick(B("MainAction"));await Settle();
        Assert(!NetworkOpen && CanVisit(wire) && sim.polls==1 && sim.requests==3 &&
               reads==0 && sim.posts==0 && browser==0,"one anonymous preflight");
        await Capture("offline");TestClick(B("Website"));
        await Check(ct);
        Assert(browser==1 && sim.polls==1 && !opt.IsTrusted(wire),"web recovery is opt-in");
        sim.statusBody=null;sim.online=true;
        sim.sent=path=>{if(path.EndsWith("/status"))Connect(otherWire);};
        TestClick(B("MainAction"));await Settle();
        Assert(!opt.IsTrusted(wire) && !opt.IsTrusted(otherWire) && !CanVisit(wire),"stale proof");
        sim.sent=null;Connect(wire);await Check(ct);
        foreach(string url in new[]{"https://example.org/","http://example.org/tpl/default/login.html?ip=10.1.1.1&nasId=1",
            "/tpl/default/login_backup.html?ip=10.1.1.1&nasId=1","/tpl/default/login.html?ip=10.1.1.2&nasId=1",
            "/tpl/default/login.html?ip=10.1.1.1&nasId=a","/tpl/default/login.html?ip=10.1.1.1&ip=10.1.1.2&nasId=1"}){
            sim.redirect=url;LoginFromHome();await Settle();
            Assert(!CanVisit(wire) && !opt.IsTrusted(wire),"bad redirect");
            CloseNetworks();
        }
        sim.redirect=null;
        foreach(string body in new[]{"{}","<html>",@"{""code"":0,""online"":{""UserIpv4"":""10.1.1.1""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":false,""online"":{""UserIpv4"":""10.1.1.2""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":false,""online"":{""UserIpv4"":""10.1.1.1"",""UserMac"":""invalid""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":true,""online"":{""UserIpv4"":""10.1.1.1""}}"}){
            sim.statusBody=body;LoginFromHome();await Settle();
            Assert(!opt.IsTrusted(wire),"invalid proof or dial pending");
            CloseNetworks();
        }
        sim.statusBody=null;LoginFromHome();await Settle();await Capture("verified");
        Page(1);ManageNetworks();Rename(opt.Networks.First(r=>r.Matches(wire)));
        Find<TextBox>("Alias").Text="宿舍有线";TestClick(B("NetworkAccept"));CloseNetworks();Page(0);
        await Check(ct);
        Assert(!NetworkOpen && connected && Trusted && opt.Networks.Count==2 && opt.Networks.All(r=>!r.Pending) &&
               opt.Networks.Any(r=>r.Display=="宿舍有线") && sim.posts==0 && reads==0,"remember without credentials");
        var oldSession=portal;
        int before=sim.requests;
        Connect(otherWire,home,tun);
        for(int i=0;i<10;i++)await Check(ct);
        Assert(sim.requests==before && !connected && portal==null && reads==0,"same subnet home wire");
        Assert(action=="login" && (string)B("MainAction").Content=="登录校园网","manual entry for unfamiliar wired network");
        var dhcp=Sample(ip:"10.1.1.9");
        sim.ip=dhcp.Ip;Connect(home,tun,dhcp);
        await Check(ct);
        Assert(connected && net==dhcp && Trusted && portal!=oldSession && !Link.Same(dhcp,wire),"DHCP and new session");
        // Windows can reassign ifIndex independently of the adapter's GUID.
        // A different student's PC must build its own trust even at the same outlet.
        sim.ip=wire.Ip;
        var reassigned=Sample(index:37,device:wire.Index);
        var differentPc=Sample(index:37,device:91);
        var previous=portal;
        Connect(reassigned,home,tun);await Check(ct);
        Assert(Trusted && connected && portal!=previous && portal.Network.Index==37 &&
               reassigned.Key==wire.Key && !Link.Same(wire,reassigned),"index reallocation");
        before=sim.requests;
        Connect(differentPc,home);await Check(ct);
        Assert(!Trusted && portal==null && sim.requests==before,"another device cannot inherit trust");
        var firstPc=opt;
        opt=new Options();LoginFromHome();await Settle();await Check(ct);
        Assert(opt.IsTrusted(differentPc) && !opt.IsTrusted(wire) && !firstPc.IsTrusted(differentPc) &&
               portal.Network.Index==37 && sim.posts==0 && reads==0,"independent enrollment on another PC");
        opt=firstPc;
        Console.WriteLine("Passed: distinct users, reused adapter index, changed index for the same hardware and new session selection");
        Connect(tun,student,wire);await Check(ct);
        Assert(connected && net==wire,"wired priority");
        Connect(otherWire,tun,student);await Check(ct);
        Assert(connected && net==student,"campus Wi-Fi fallback");
        var roam=Sample(true,"HUBU-STUDENT",index:2);
        foreach(var wrong in new[]{Sample(true,"HUBU-STUDENT",index:2,router:4),
            Sample(true,"HUBU-STUDENT",index:2,security:"open")}){
            int originalRequests=sim.requests;Connect(wrong);await Check(ct);
            Assert(!Trusted && sim.requests==originalRequests,"matching SSID alone is not sufficient");
            AssertStatus("网络待确认","确认已连接校园 Wi-Fi");
        }
        Assert(opt.IsTrusted(roam) && !opt.IsTrusted(wlan) &&
               !opt.IsTrusted(Sample(true,"HUBU-STUDENT",index:2,security:"different")),"roam and wireless identity");
        Connect(wlan);await Check(ct);
        AssertStatus("网络待确认","确认已连接校园 Wi-Fi 后，请点击「登录校园网」。");
        LoginFromHome();await Settle();
        Assert(connected && net==wlan && opt.Networks.Count==3 && sim.posts==0 && reads==0,"second campus SSID");
        Assert(!opt.IsTrusted(Sample(index:8)) && !opt.IsTrusted(Sample(gateway:"10.1.1.253")),"different adapter or gateway");
        opt=Options.Parse(new JavaScriptSerializer().Serialize(opt));
        Assert(opt.Networks.Count==3 && opt.IsTrusted(dhcp) && opt.IsTrusted(roam) && !opt.IsTrusted(home),"round trip");
        Connect(otherWire,wlan,tun);await Check(ct);Page(1);ManageNetworks();
        await Capture("manage");
        Button RowButton(int i,int j){
            var row=(DockPanel)((Border)Find<StackPanel>("NetworkRows").Children[i]).Child;
            return (Button)((StackPanel)row.Children[0]).Children[j];
        }
        TestClick(RowButton(1,0));await Capture("remove");TestClick(RowButton(1,1));
        Assert(opt.IsTrusted(wlan),"cancel removal");
        TestClick(RowButton(1,0));TestClick(RowButton(1,0));await Settle();
        Assert(opt.Networks.Count==2 && !opt.IsTrusted(wlan) && opt.IsTrusted(wire) && opt.IsTrusted(student) &&
               !connected && portal==null,"revoke only one");
        CloseNetworks();Page(0);
        // Suspend in-flight work; neither a late response nor resume reuses the old session.
        Connect(wire);var gate=new TaskCompletionSource<bool>();sim.statusGate=gate.Task;
        int previousPolls=sim.polls;
        Run();
        await Until(()=>sim.polls>previousPolls);
        Assert(busy && !sim.lastToken.IsCancellationRequested,"status in flight");
        Connect(home);Power(this,new PowerModeChangedEventArgs(PowerModes.Suspend));
        Assert(sim.lastToken.IsCancellationRequested,"immediate cancellation");
        gate.SetResult(true);await Settle();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Power(this,new PowerModeChangedEventArgs(PowerModes.Resume));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        before=sim.requests;Run();
        Assert(!busy && !connected && portal==null && sim.requests==before && reads==0,"resume away");
        Connect(wire);Change(this,EventArgs.Empty);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Run();await Settle();Assert(connected && portal!=null,"return to campus");
        Connect(otherWire);await Check(ct);
        gate=new TaskCompletionSource<bool>();sim.statusGate=gate.Task;previousPolls=sim.polls;Page(0);LoginFromHome();
        await Until(()=>sim.polls>previousPolls);
        Assert(SigningIn,"proof in flight");
        Connect(home);NetworkChanged(null);
        Assert(sim.lastToken.IsCancellationRequested,"cancel identification");
        gate.SetResult(true);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!SigningIn && !CanVisit(otherWire) && !opt.IsTrusted(otherWire),"discard late proof");
        CloseNetworks();
        // Switch to a home network between check and login without a Windows event.
        sim=new Mock();Connect(wire);
        sim.sent=path=>{if(path.EndsWith("/check"))Connect(home);};
        try{await Check(ct);throw new Exception("missed interface change");}
        catch(InvalidOperationException){}
        Assert(sim.posts==1 && reads==1,"no second POST across networks");
        await Check(ct);Assert(portal==null && !connected,"drop remaining session");
        sim=new Mock{statusBody=@"{""code"":1,""msg"":""未登录，令牌错误""}"};
        Connect(wire);
        try{await Check(ct);throw new Exception("ambiguous offline result");}
        catch(InvalidOperationException){}
        Assert(sim.posts==0 && reads==1,"uncertain status must not access credentials");
        DropSession();
        Console.WriteLine("Passed: blocked Wi-Fi, unknown/LAN, explicit verification, invalid replies, old trust migration, multi-NIC, DHCP, dual SSID, revoke, switch, sleep and reconnect");
        CheckTransport();
        // Exercise both direct operation and a process-local proxy stand-in.
        var originalProxy=WebRequest.DefaultWebProxy;
        var spy=new ProxyCounter();
        try{
            WebRequest.DefaultWebProxy=null;await LoopbackPortal();await LoopbackPortal(true);
            WebRequest.DefaultWebProxy=spy;await LoopbackPortal();await LoopbackPortal(true);
            Assert(spy.lookups==0,"portal used the framework proxy");
        }finally{WebRequest.DefaultWebProxy=originalProxy;}
        Console.WriteLine("Passed: direct requests and a simulated system proxy, no proxy lookups");
    }
    sealed class ProxyCounter:IWebProxy {
        internal int lookups;
        public ICredentials Credentials {get;set;}
        public Uri GetProxy(Uri destination){lookups++;throw new InvalidOperationException();}
        public bool IsBypassed(Uri destination){lookups++;throw new InvalidOperationException();}
    }

    static async Task LoopbackPortal(bool firstLogin=false){
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
        using(stop.Token.Register(server.Stop)){
            try{
                var link=Sample();
                var transport=new CampusHttp(link,()=>true){LoopbackPort=((IPEndPoint)server.LocalEndpoint).Port};
                var waiting=new TaskCompletionSource<bool>();
                var serve=Task.Run(()=>{
                    int i=0;
                    foreach(var route in new[]{"r/default","csrf-token","account/status","account/check","account/login","account/status"}){
                        using(var socket=server.AcceptTcpClient())
                        using(var stream=socket.GetStream())
                        using(var reader=new StreamReader(stream,Encoding.ASCII)){
                            socket.ReceiveTimeout=5000;
                            string line=reader.ReadLine();
                            bool post=i==3 || i==4;
                            Assert(line==(post?"POST":"GET")+" /api/"+route+" HTTP/1.1","unexpected route");
                            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                            while((line=reader.ReadLine())!=""){
                                int split=line.IndexOf(':');
                                headers.Add(line.Substring(0,split),line.Substring(split+1).Trim());
                            }
                            Assert(headers["Host"]==new Uri(Portal.Root).Host && !headers.ContainsKey("Proxy-Authorization"),"direct request");
                            if(i>0)Assert(headers["Cookie"]=="demo=one","missing session");
                            if(i>=2)Assert(headers["X-Csrf-Token"]=="example","missing CSRF");
                            if(post){
                                var body=new char[int.Parse(headers["Content-Length"])];
                                Assert(reader.ReadBlock(body,0,body.Length)==body.Length && new string(body).Contains("password=test%23%26"),"form encoding");
                            }else Assert(!headers.ContainsKey("Content-Length"),"unexpected request body");
                            if(i==5 && !firstLogin){
                                waiting.SetResult(true);
                                try{Assert(stream.ReadByte()==-1,"active socket after cancellation");}
                                catch(IOException ex){Assert((ex.InnerException as SocketException)?.SocketErrorCode==SocketError.ConnectionReset,"socket did not close");}
                                break;
                            }
                            var text=i==1?@"{""csrf_token"":""example""}":i==2?@"{""code"":1,""msg"":""未登录""}":
                                i==3?@"{""code"":0,""isChangePwd"":""0""}":
                                i==5?@"{""code"":0,""authCode"":""ok:radius"",""enableDial"":true,""dialCode"":""ok:dialup"",""online"":{""UserIpv4"":""10.1.1.1"",""Username"":""test""}}":
                                @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":true,""online"":{""UserIpv4"":""10.1.1.1"",""Username"":""test""}}";
                            string reply=i==0?"HTTP/1.1 302 Found\r\nSet-Cookie: demo=one; Path=/; HttpOnly\r\nLocation: /tpl/default/login_account.html?ip="+link.Ip+"&nasId=1\r\nContent-Length: 0\r\n\r\n":
                                "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+Encoding.UTF8.GetByteCount(text)+"\r\n\r\n"+text;
                            var bytes=Encoding.UTF8.GetBytes(reply);
                            stream.Write(bytes,0,bytes.Length);
                            i++;
                        }
                    }
                });
                if(firstLogin){
                    var app=new App(true);
                    int writes=0,visits=0;
                    app.linksNow=()=>new List<Link>{link};
                    app.newPortal=()=>new Portal(transport);
                    app.getPassword=n=>throw new InvalidOperationException();
                    app.saveCredential=(n,p)=>{Assert(n=="test" && p=="test#&","roundtrip credential");writes++;};
                    app.openBrowser=url=>visits++;
                    app.delay=(ms,token)=>Task.CompletedTask;
                    await app.Check(stop.Token);
                    app.Page(1);
                    app.Username.Text="test";app.Pwd.Password="test#&";
                    TestClick(app.B("Save"));
                    while(app.SigningIn)await Task.Delay(10,stop.Token);
                    Assert(writes==1 && visits==0 && app.connected && app.opt.Auto &&
                        app.Trusted && app.page==0,"local HTTP + sign-in flow");
                    await serve;
                    Console.WriteLine("Passed: form to loopback, login, dial confirmation, single credential write and trust");
                    return;
                }
                using(var client=new Portal(transport)){
                    await client.Init(link,()=>true,stop.Token);
                    Assert((await client.Status(stop.Token)).Classify(link)==State.Offline,"loopback status");
                    Assert(await client.Login("test","test#&",()=>true,stop.Token)==null,"loopback login");
                    var pending=client.Status(stop.Token);
                    if(await Task.WhenAny(waiting.Task,pending,serve)!=waiting.Task)throw new Exception("missing slow status");
                    stop.Cancel();
                    try{await pending;throw new Exception("interrupted response accepted");}
                    catch(Exception ex)when(ex is OperationCanceledException || ex is IOException || ex is ObjectDisposedException){}
                    await serve;
                }
            }finally{server.Stop();}
        }
        Console.WriteLine("Passed: local HTTP redirect, cookies, CSRF, UTF-8, form submission and live socket cancellation");
    }
    static void CheckTransport(){
        var jar=new CookieContainer();
        const string head="HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n";
        string Parse(string wire){
            using(var stream=new MemoryStream(Encoding.ASCII.GetBytes(head+wire)))
            using(var resp=CampusHttp.Read(stream,jar,CancellationToken.None))
                return resp.Content.ReadAsStringAsync().Result;
        }
        Assert(Parse("Content-Length: 2\r\nSet-Cookie: demo=one; Path=/\r\n\r\n{}")=="{}" &&
               jar.Count==1 && Parse("Transfer-Encoding: chunked\r\n\r\n2\r\n{}\r\n0\r\n\r\n")=="{}" &&
               Parse("\r\n{}")=="{}","bounded transport");
        foreach(string invalid in new[]{"Content-Length: 3\r\n\r\n{}","Content-Length: 65537\r\n\r\n",
            "Content-Length: 1\r\nTransfer-Encoding: chunked\r\n\r\n",
            "Transfer-Encoding: chunked\r\n\r\nffff\r\nx","Content-Length: 1\r\nContent-Length: 2\r\n\r\n{}"}){
            try{Parse(invalid);throw new Exception("invalid HTTP accepted");}catch(InvalidDataException){}
        }
        var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        try{
            using(var client=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
                CampusHttp.Bind(client,NetworkInterface.LoopbackInterfaceIndex,IPAddress.Loopback);
                var pinned=(int)client.GetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31);
                Assert(pinned==NetworkInterface.LoopbackInterfaceIndex,"wrong interface option");
                client.Connect(server.LocalEndpoint);
                using(var peer=server.AcceptSocket())
                    Assert(client.LocalEndPoint.Equals(peer.RemoteEndPoint),"outgoing interface");
            }
        }finally{server.Stop();}
        Console.WriteLine("Passed: isolated cookies, HTTP framing, oversized or truncated data and Windows loopback socket binding");
    }
}
}
