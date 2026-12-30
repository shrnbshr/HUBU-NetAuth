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
        user="test";opt.Auto=true;
        linksNow=()=>links.ToList();
        newPortal=()=>{created++;return new Portal(sim);};
        getPassword=name=>{reads++;return "test#&";};
        openBrowser=url=>{Assert(url==Portal.Root+"/","unexpected browser target");browser++;};
        void Connect(params Link[] next){links.Clear();links.AddRange(next);}
        async Task Until(Func<bool> done){
            for(int i=0;i<500 && !done();i++)await Task.Delay(10);
            Assert(done(),"asynchronous test timed out");
        }
        Task Settle()=>Until(()=>identifying==null && !busy);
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
            await Check(false,ct);await Check(true,ct);Run(false);
            Identify(blocked);Web();
            Assert(!NetworkOpen && portal==null && !connected,"local guard");
            if(blocked==home){Assert(Text("State").Text=="非校园网","home state");await Capture("home");}
            if(blocked.Wifi && blocked.Ssid==null)Assert(Text("Detail").Text.Contains("无法读取"),"missing SSID");
        }
        Connect();await Check(false,ct);
        Assert(net==null && Text("State").Text=="等待连接","unplug");
        Connect(wire,home,tun);
        await Check(false,ct);await Check(true,ct);
        Assert(net==wire && Text("State").Text=="等待确认" && action=="identify","new wire");
        Assert(reads==0 && created==0 && sim.requests==0 && browser==0,"home or unknown traffic");
        await Capture("legacy");
        // All responses here pass through the normal identification button and UI.
        TestClick(B("MainAction"));
        await Settle();
        Assert(NetworkOpen && !proofOnline && canOpenSchool && sim.polls==1 && sim.requests==3 &&
               reads==0 && sim.posts==0 && browser==0,"one anonymous identification");
        await Capture("offline");TestClick(B("OpenSchool"));
        await Check(false,ct);
        Assert(browser==1 && sim.polls==1 && !opt.IsTrusted(wire),"no background identification");
        sim.online=true;TestClick(B("NetworkAccept"));await Settle();
        Assert(proofOnline && !opt.IsTrusted(wire) && reads==0 && sim.posts==0,"online proof required");
        await Capture("verified");
        Connect(otherWire);TestClick(B("NetworkAccept"));
        Assert(!opt.IsTrusted(wire) && !opt.IsTrusted(otherWire) && !proofOnline,"stale proof");
        CloseNetworks();
        Connect(wire);await Check(false,ct);
        foreach(string url in new[]{"https://example.org/","http://example.org/tpl/default/login.html?ip=10.1.1.1&nasId=1",
            "/tpl/default/login_backup.html?ip=10.1.1.1&nasId=1","/tpl/default/login.html?ip=10.1.1.2&nasId=1",
            "/tpl/default/login.html?ip=10.1.1.1&nasId=a","/tpl/default/login.html?ip=10.1.1.1&ip=10.1.1.2&nasId=1"}){
            sim.redirect=url;Identify(wire);await Settle();
            Assert(!canOpenSchool && !proofOnline && !opt.IsTrusted(wire),"bad redirect");
            CloseNetworks();
        }
        sim.redirect=null;
        foreach(string body in new[]{"{}","<html>",@"{""code"":0,""online"":{""UserIpv4"":""10.1.1.1""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":false,""online"":{""UserIpv4"":""10.1.1.2""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":false,""online"":{""UserIpv4"":""10.1.1.1"",""UserMac"":""invalid""}}",
            @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":true,""online"":{""UserIpv4"":""10.1.1.1""}}"}){
            sim.statusBody=body;Identify(wire);await Settle();
            Assert(!proofOnline && !opt.IsTrusted(wire),"invalid proof or dial pending");
            CloseNetworks();
        }
        sim.statusBody=null;Identify(wire);await Settle();Find<TextBox>("Alias").Text="宿舍有线";RememberVerified();await Settle();
        Assert(!NetworkOpen && connected && Trusted && opt.Networks.Count==2 && opt.Networks.All(r=>!r.Pending) &&
               opt.Networks.Any(r=>r.Display=="宿舍有线") && sim.posts==0 && reads==0,"remember without credentials");
        var oldSession=portal;
        int before=sim.requests;
        Connect(otherWire,home,tun);
        for(int i=0;i<10;i++)await Check(i%2==0,ct);
        Assert(sim.requests==before && !connected && portal==null && action=="identify","same subnet home wire");
        var dhcp=Sample(ip:"10.1.1.9");
        sim.ip=dhcp.Ip;Connect(home,tun,dhcp);
        await Check(false,ct);
        Assert(connected && net==dhcp && Trusted && portal!=oldSession && !Link.Same(dhcp,wire),"DHCP and new session");
        // Windows can reassign ifIndex independently of the adapter's GUID.
        // A different student's PC must build its own trust even at the same outlet.
        sim.ip=wire.Ip;
        var reassigned=Sample(index:37,device:wire.Index);
        var differentPc=Sample(index:37,device:91);
        var previous=portal;
        Connect(reassigned,home,tun);await Check(false,ct);
        Assert(Trusted && connected && portal!=previous && portal.Network.Index==37 &&
               reassigned.Key==wire.Key && !Link.Same(wire,reassigned),"index reallocation");
        before=sim.requests;
        Connect(differentPc,home);await Check(false,ct);
        Assert(!Trusted && portal==null && sim.requests==before,"another device cannot inherit trust");
        var firstPc=opt;
        opt=new Options();Identify(differentPc);await Settle();RememberVerified();await Settle();
        Assert(opt.IsTrusted(differentPc) && !opt.IsTrusted(wire) && !firstPc.IsTrusted(differentPc) &&
               portal.Network.Index==37 && sim.posts==0 && reads==0,"independent enrollment on another PC");
        opt=firstPc;
        Console.WriteLine("Passed: distinct users, reused adapter index, changed index for the same hardware and new session selection");
        Connect(tun,student,wire);await Check(false,ct);
        Assert(connected && net==wire,"wired priority");
        Connect(otherWire,tun,student);await Check(false,ct);
        Assert(connected && net==student,"campus Wi-Fi fallback");
        var roam=Sample(true,"HUBU-STUDENT",index:2);
        foreach(var wrong in new[]{Sample(true,"HUBU-STUDENT",index:2,router:4),
            Sample(true,"HUBU-STUDENT",index:2,security:"open")}){
            int originalRequests=sim.requests;Connect(wrong);await Check(false,ct);
            Assert(!Trusted && sim.requests==originalRequests,"matching SSID alone is not sufficient");
        }
        Assert(opt.IsTrusted(roam) && !opt.IsTrusted(wlan) &&
               !opt.IsTrusted(Sample(true,"HUBU-STUDENT",index:2,security:"different")),"roam and wireless identity");
        Connect(wlan);await Check(false,ct);Identify(wlan);await Settle();RememberVerified();await Settle();
        Assert(connected && net==wlan && opt.Networks.Count==3 && sim.posts==0 && reads==0,"second campus SSID");
        Assert(!opt.IsTrusted(Sample(index:8)) && !opt.IsTrusted(Sample(gateway:"10.1.1.253")),"different adapter or gateway");
        opt=Options.Parse(new JavaScriptSerializer().Serialize(opt));
        Assert(opt.Networks.Count==3 && opt.IsTrusted(dhcp) && opt.IsTrusted(roam) && !opt.IsTrusted(home),"round trip");
        Connect(otherWire,wlan,tun);await Check(false,ct);Page(1);ManageNetworks();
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
        Run(false);
        await Until(()=>sim.polls>previousPolls);
        Assert(busy && !sim.lastToken.IsCancellationRequested,"status in flight");
        Connect(home);Power(this,new PowerModeChangedEventArgs(PowerModes.Suspend));
        Assert(sim.lastToken.IsCancellationRequested,"immediate cancellation");
        gate.SetResult(true);await Settle();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Power(this,new PowerModeChangedEventArgs(PowerModes.Resume));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        before=sim.requests;Run(false);
        Assert(!busy && !connected && portal==null && sim.requests==before && reads==0,"resume away");
        Connect(wire);Change(this,EventArgs.Empty);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Run(false);await Settle();Assert(connected && portal!=null,"return to campus");
        Connect(otherWire);await Check(false,ct);
        gate=new TaskCompletionSource<bool>();sim.statusGate=gate.Task;previousPolls=sim.polls;Identify(otherWire);
        await Until(()=>sim.polls>previousPolls);
        Assert(identifying!=null,"proof in flight");
        Connect(home);NetworkChanged(null);
        Assert(sim.lastToken.IsCancellationRequested,"cancel identification");
        gate.SetResult(true);await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert(!proofOnline && !canOpenSchool && !opt.IsTrusted(otherWire),"discard late proof");
        CloseNetworks();
        // Switch to a home network between check and login without a Windows event.
        sim=new Mock();Connect(wire);
        sim.sent=path=>{if(path.EndsWith("/check"))Connect(home);};
        try{await Check(false,ct);throw new Exception("missed interface change");}
        catch(InvalidOperationException){}
        Assert(sim.posts==1 && reads==1,"no second POST across networks");
        await Check(false,ct);Assert(portal==null && !connected,"drop remaining session");
        sim=new Mock{statusBody=@"{""code"":1,""msg"":""未登录，令牌错误""}"};
        Connect(wire);
        try{await Check(true,ct);throw new Exception("ambiguous offline result");}
        catch(InvalidOperationException){}
        Assert(sim.posts==0 && reads==1,"uncertain status must not access credentials");
        DropSession();
        Console.WriteLine("Passed: blocked Wi-Fi, unknown/LAN, explicit verification, invalid replies, old trust migration, multi-NIC, DHCP, dual SSID, revoke, switch, sleep and reconnect");
        CheckTransport();
        // Exercise both direct operation and a process-local proxy stand-in.
        var originalProxy=WebRequest.DefaultWebProxy;
        var spy=new ProxyCounter();
        try{
            WebRequest.DefaultWebProxy=null;await LoopbackPortal();
            WebRequest.DefaultWebProxy=spy;await LoopbackPortal();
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

    static async Task LoopbackPortal(){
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
                            if(i==5){
                                waiting.SetResult(true);
                                try{Assert(stream.ReadByte()==-1,"active socket after cancellation");}
                                catch(IOException ex){Assert((ex.InnerException as SocketException)?.SocketErrorCode==SocketError.ConnectionReset,"socket did not close");}
                                break;
                            }
                            var text=i==1?@"{""csrf_token"":""example""}":i==2?@"{""code"":1,""msg"":""未登录""}":
                                i==3?@"{""code"":0,""isChangePwd"":""0""}":
                                @"{""code"":0,""authCode"":""ok:radius"",""enableDial"":true,""online"":{""UserIpv4"":""10.1.1.1""}}";
                            string reply=i==0?"HTTP/1.1 302 Found\r\nSet-Cookie: demo=one; Path=/; HttpOnly\r\nLocation: /tpl/default/login_account.html?ip="+link.Ip+"&nasId=1\r\nContent-Length: 0\r\n\r\n":
                                "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+Encoding.UTF8.GetByteCount(text)+"\r\n\r\n"+text;
                            var bytes=Encoding.UTF8.GetBytes(reply);
                            stream.Write(bytes,0,bytes.Length);
                            i++;
                        }
                    }
                });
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
