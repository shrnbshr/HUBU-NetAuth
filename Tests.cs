using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Hubu {
internal partial class App {
    internal async Task SimulateEviction(Tests.Mock sim,Link link){
        var ct=CancellationToken.None;
        int reads=0;
        user="test";
        opt.Auto=true;
        opt.Trusted.Add(link.Key);
        linksNow=()=>new List<Link>{link};
        newPortal=()=>new Portal(sim);
        getPassword=name=>{reads++;return "test#&";};
        try{
            sim.online=true;
            await Check(false,ct);
            if(!connected || reads!=0 || sim.posts!=0)throw new Exception("Already connected");

            // One offline result, then recovery during the two-second confirmation.
            sim.statuses.Enqueue(false);
            await Check(false,ct);
            if(!connected || opt.Drop!="暂无" || reads!=0 || sim.posts!=0)throw new Exception("Transient disconnect");

            // Both polls say offline but the new portal session already sees a connection.
            sim.statuses.Enqueue(false);
            sim.statuses.Enqueue(false);
            await Check(false,ct);
            await Check(false,ct);
            if(!connected || opt.Count!=0 || reads!=0 || sim.posts!=0)throw new Exception("Session recovered before login");

            sim.online=false;
            int before=sim.polls;
            await Check(false,ct);
            if(connected || sim.polls-before!=3 || reads!=1 || sim.posts!=2 || opt.Count!=0)
                throw new Exception("Expected exactly one login after confirmed eviction");
            sim.online=true;
            await Check(false,ct);
            await Check(false,ct);
            if(!connected || reads!=1 || sim.posts!=2 || opt.Count!=1)throw new Exception("Repeated reconnect after eviction");
            Console.WriteLine("Passed: transient loss, recovery before login, confirmed eviction and one successful reconnect");
        }finally{portal?.Dispose();}
    }
    internal async Task Simulate(Func<Portal> create,Link link,Action setOnline,Func<int> posts){
        var ct=CancellationToken.None;
        user="test";
        opt.Auto=true;
        linksNow=()=>new List<Link>{link};
        newPortal=create;
        getPassword=name=>"test#&";
        await Check(false,ct);
        if(posts()!=0 || connected)throw new Exception("Untrusted network");
        opt.Trusted.Add(link.Key);
        await Check(false,ct);
        if(posts()!=2 || connected)throw new Exception("Missing login");
        await Check(false,ct);
        if(posts()!=2)throw new Exception("Repeated login");
        setOnline();
        await Check(false,ct);await Check(false,ct);
        if(!connected || posts()!=2 || opt.Count!=1)throw new Exception("Not reconnected");
        Text("Foot").Text="上次检测   10:20:18    ·    自动重连已开启";
        Console.WriteLine("Passed: untrusted network, offline recheck, login, cooldown, online, count");
    }
}
class Tests {
    static void Require(bool ok){if(!ok)throw new Exception("Test failed");}
    static Link sample=new Link{Ip="10.1.1.1",Key="lab"};
    internal class Mock:HttpMessageHandler {
        public string check="0",login="0";public int posts,polls;public bool online;
        public Task statusGate=Task.CompletedTask;
        public readonly Queue<bool> statuses=new Queue<bool>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var path=req.RequestUri.AbsolutePath;
            if(path=="/api/r/default"){
                var redir=new HttpResponseMessage(HttpStatusCode.Found);
                redir.Headers.Location=new Uri("/tpl/default/login.html?ip=10.1.1.1&nasId=1",UriKind.Relative);
                return redir;
            }
            var body="{\"csrf_token\":\"example\"}";
            if(path!="/api/csrf-token"){
                Require(req.Headers.Contains("X-Csrf-Token"));
                if(path.EndsWith("status")){
                    polls++;
                    await statusGate;
                    bool current=statuses.Count>0?statuses.Dequeue():online;
                    body=current?"{\"code\":0,\"enableDial\":true,\"dialCode\":\"ok:dialup\",\"online\":{\"UserIpv4\":\"10.1.1.1\",\"AddTime\":\""+DateTimeOffset.Now.AddMinutes(-82).ToString("o")+"\"}}":"{\"code\":1,\"msg\":\"未登录\"}";
                }
                else {
                    Require(req.Method==HttpMethod.Post && (await req.Content.ReadAsStringAsync()).Contains("password=test%23%26"));
                    posts++;
                    body=path.EndsWith("check")?"{\"code\":0,\"isChangePwd\":\""+check+"\"}":"{\"code\":"+login+"}";
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
        }
    }
    [STAThread] public static void Main(string[] args){
        try{
            var ct=CancellationToken.None;
#if TEST
            if(args.Length>0 && args[0]=="--live-update"){
                UpdateTests.Live().GetAwaiter().GetResult();
                return;
            }
            UpdateTests.CheckManifest();
            if(args.Length>0 && args[0]=="--motion"){
                App.ExerciseMotion();
                return;
            }
            if(args.Length>0 && args[0]=="--test-store"){
                try{
                    Vault.Save("mock-user","pass#测试&");
                    Require(Vault.Read(out string secret,true)=="mock-user" && secret=="pass#测试&");
                }finally{Require(Vault.Delete());}
                Require(Vault.Read(out _)=="");
                Console.WriteLine("Passed: isolated temporary credential write/read/delete");
                return;
            }
#endif
            if(args.Length>0 && args[0]=="--read-only"){
                using(var portal=new Portal()){
                    Console.WriteLine("Eligible links: "+Link.Candidates().Count);
                    portal.Init(Link.Candidates,ct).GetAwaiter().GetResult();
                    Console.WriteLine("Gateway ready: "+(portal.Network.Key!=null));
                    var data=portal.Status(ct).GetAwaiter().GetResult();
                    Console.WriteLine("Read-only status: "+data.Classify(portal.Network.Ip));
                    Require(portal.Network.Key!=null && data.Classify(portal.Network.Ip)!=Reply.State.Unknown);
                }
                return;
            }
            var mock=new Mock();
            using(var p=new Portal(mock)){
                p.Init(()=>new List<Link>{sample},ct).Wait();
                Require(p.Status(ct).Result.Classify(sample.Ip)==Reply.State.Offline);
                Require(p.Login("test","test#&",()=>true,ct).Result==null && mock.posts==2);
                mock.check="1";Require(p.Login("test","test#&",()=>true,ct).Result!=null && mock.posts==3);
                mock.check="0";mock.login="2";Require(p.Login("test","test#&",()=>true,ct).Result!=null);
                mock.login="1";Require(p.Login("test","test#&",()=>true,ct).Result!=null);
                int count=mock.posts;
                try{p.Login("test","test#&",()=>false,ct).GetAwaiter().GetResult();throw new Exception();}catch(InvalidOperationException){}
                Require(count==mock.posts);
            }
            var r=new Reply{code=0,online=new Online{UserIpv4=sample.Ip},enableDial=true};
            Require(r.Classify(sample.Ip)==Reply.State.Dialing);
            r.dialCode="ok:dialup";Require(r.Classify(sample.Ip)==Reply.State.Online && r.Classify("other")==Reply.State.Unknown);
            Require(new Reply{code=1,msg="令牌错误"}.Classify(sample.Ip)==Reply.State.Unknown);
            var retry=new Retry();var t=DateTime.UtcNow;
            for(int i=0;i<3;i++)retry.Attempts.Enqueue(t);
            Require(!retry.Ready(t) && retry.Ready(t.AddMinutes(5)));
            Console.WriteLine("Passed: mock flow, credential guard, forced change, CAPTCHA, rejection, encoding, status, limiter");
            var ui=new App(true);
            var sim=new Mock();sample.Type="以太网";
            var frame=new System.Windows.Threading.DispatcherFrame();
            Exception failure=null;
            ui.w.Dispatcher.BeginInvoke(new Action(async ()=>{
                try{
                    await new App(true).SimulateEviction(new Mock(),sample);
                    await ui.Simulate(()=>new Portal(sim),sample,()=>sim.online=true,()=>sim.posts);
                }
                catch(Exception ex){failure=ex;}
                finally{frame.Continue=false;}
            }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if(failure!=null)throw failure;
            ui.w.Width=880;ui.w.Height=636;
            foreach(int theme in new[]{1,2}){
                ui.Theme(theme);
                ui.RenderTray(theme);
                for(int i=0;i<4;i++){
                    ui.Page(i);
                    var view=(System.Windows.FrameworkElement)ui.w.Content;
                    view.Measure(new System.Windows.Size(880,636));view.Arrange(new System.Windows.Rect(0,0,880,636));view.UpdateLayout();
                    var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(880,636,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(view);
                    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using(var f=System.IO.File.Create("obj/view"+theme+i+".png"))png.Save(f);
                }
            }
            Console.WriteLine("Rendered 8 views");
        }catch(Exception e){Console.WriteLine(e.GetBaseException().GetType().Name+" "+e.GetBaseException().Message+" "+e.GetBaseException().StackTrace);Environment.ExitCode=1;}
    }
}
}
