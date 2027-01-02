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
        opt.Remember(link,"有线网络");
        linksNow=()=>new List<Link>{link};
        newPortal=()=>new Portal(sim);
        getPassword=name=>{reads++;return "test#&";};
        try{
            sim.online=true;
            await Check(ct);
            if(!connected || reads!=0 || sim.posts!=0)throw new Exception("Already connected");

            // One offline result, then recovery during the two-second confirmation.
            sim.statuses.Enqueue(false);
            await Check(ct);
            if(!connected || opt.Drop!="暂无" || reads!=0 || sim.posts!=0)throw new Exception("Transient disconnect");

            // Both polls say offline but the new portal session already sees a connection.
            sim.statuses.Enqueue(false);
            sim.statuses.Enqueue(false);
            await Check(ct);
            await Check(ct);
            if(!connected || opt.Count!=0 || reads!=0 || sim.posts!=0)throw new Exception("Session recovered before login");

            sim.online=false;
            int before=sim.polls;
            sim.sent=path=>{if(path.EndsWith("/login"))AssertStatus("正在重连","正在自动登录");};
            await Check(ct);
            sim.sent=null;
            if(connected || sim.polls-before!=3 || reads!=1 || sim.posts!=2 || opt.Count!=0)
                throw new Exception("Expected exactly one login after confirmed eviction");
            sim.online=true;
            NetworkChanged(null);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await Check(ct);
            await Check(ct);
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
        await Check(ct);
        if(posts()!=0 || connected)throw new Exception("Untrusted network");
        opt.Remember(link,"有线网络");
        await Check(ct);
        if(posts()!=2 || connected)throw new Exception("Missing login");
        AssertStatus("正在连接","登录成功");
        await Check(ct);
        if(posts()!=2)throw new Exception("Repeated login");
        AssertStatus("等待重试","自动重试");
        setOnline();
        await Check(ct);await Check(ct);
        if(!connected || posts()!=2 || opt.Count!=1)throw new Exception("Not reconnected");
        Text("Foot").Text="上次检测   10:20:18    ·    自动重连已开启";
        Console.WriteLine("Passed: untrusted network, offline recheck, login, cooldown, online, count");
    }
}
class Tests {
    static void Require(bool ok){if(!ok)throw new Exception("Test failed");}
    static Link sample=Sample();
    // Synthetic, locally administered hardware identifiers. No recordings.
    internal static Link Sample(bool wifi=false,string ssid=null,string ip="10.1.1.1",int index=1,
             byte router=1,bool physical=true,string security="demo",string gateway="10.1.1.254",int? device=null){
        string Mac(byte last)=>BitConverter.ToString(new byte[]{2,0,0,0,0,last});
        int hardware=device??index;
        return new Link(new Guid(hardware,0,0,new byte[8]),index,physical,wifi,ssid,ip,Mac((byte)(hardware+100)),
                        gateway,router==0?null:Mac(router),security);
    }
    internal class Mock:HttpMessageHandler {
        public string check="0",login="0";public int posts,polls;public bool online;
        public Task statusGate=Task.CompletedTask;
        public string account="test",checkBody,loginBody;
        public readonly Queue<string> replies=new Queue<string>();
        public string ip="10.1.1.1",redirect,statusBody;
        public int requests;
        public Action<string> sent;
        public CancellationToken lastToken;
        public readonly Queue<bool> statuses=new Queue<bool>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var path=req.RequestUri.AbsolutePath;
            requests++;lastToken=ct;
            sent?.Invoke(path);
            Require(req.RequestUri.GetLeftPart(UriPartial.Authority)==Portal.Root);
            if(req.Method==HttpMethod.Get)Require(req.Content==null);
            if(path=="/api/r/default"){
                var redir=new HttpResponseMessage(HttpStatusCode.Found);
                redir.Headers.Location=new Uri(redirect??"/tpl/default/login.html?ip="+ip+"&nasId=1",UriKind.RelativeOrAbsolute);
                return redir;
            }
            var body="{\"csrf_token\":\"example\"}";
            string session="{\"code\":0,\"authCode\":\"ok:radius\",\"enableDial\":true,\"dialCode\":\"ok:dialup\",\"online\":{\"Username\":\""+account+"\",\"UserIpv4\":\""+ip+"\",\"AddTime\":\""+DateTimeOffset.Now.AddMinutes(-82).ToString("o")+"\"}}";
            if(path!="/api/csrf-token"){
                Require(req.Headers.Contains("X-Csrf-Token"));
                if(path.EndsWith("status")){
                    polls++;
                    await statusGate;
                    bool current=statuses.Count>0?statuses.Dequeue():online;
                    body=replies.Count>0?replies.Dequeue():statusBody??(current?session:"{\"code\":1,\"msg\":\"未登录\"}");
                }
                else {
                    Require(req.Method==HttpMethod.Post && (await req.Content.ReadAsStringAsync()).Contains("password=test%23%26"));
                    posts++;
                    body=path.EndsWith("check")?checkBody??"{\"code\":0,\"isChangePwd\":\""+check+"\"}":
                        loginBody??(login=="0"?session:"{\"code\":"+login+"}");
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
            if(args.Length==0 || args[0]=="--logs"){
                App.CheckLogPage();
                if(args.Length>0)return;
            }
            if(args.Length>0 && (args[0]=="--motion" || args[0]=="--log-motion")){
                App.ExerciseMotion(args[0]=="--log-motion");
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
                var links=Link.Candidates();
                foreach(var n in links.FindAll(n=>n.CanProbe)){
                    using(var socket=new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,
                        System.Net.Sockets.SocketType.Stream,System.Net.Sockets.ProtocolType.Tcp)){
                        CampusHttp.Bind(socket,n.Index,IPAddress.Parse(n.Ip));
                        Require(!socket.Connected);
                    }
                }
                Console.WriteLine("Physical interfaces: "+links.Count+"; ready for confirmation: "+links.FindAll(n=>n.CanProbe).Count);
                return;
            }
            var mock=new Mock();
            using(var p=new Portal(mock)){
                p.Init(sample,()=>true,ct).Wait();
                Require(p.Status(ct).Result.Classify(sample)==Reply.State.Offline);
                Require(p.Login("test","test#&",()=>true,ct).Result==null && mock.posts==2);
                mock.check="1";Require(p.Login("test","test#&",()=>true,ct).Result!=null && mock.posts==3);
                mock.check="0";mock.login="2";Require(p.Login("test","test#&",()=>true,ct).Result!=null);
                mock.login="1";Require(p.Login("test","test#&",()=>true,ct).Result!=null);
                int count=mock.posts;
                try{p.Login("test","test#&",()=>false,ct).GetAwaiter().GetResult();throw new Exception();}catch(InvalidOperationException){}
                Require(count==mock.posts);
            }
            var r=new Reply{code=0,authCode="ok:radius",online=new Online{UserIpv4=sample.Ip},enableDial=true};
            Require(r.Classify(sample)==Reply.State.Dialing);
            r.dialCode="ok:dialup";Require(r.Classify(sample)==Reply.State.Online && r.Classify(Sample(ip:"10.1.1.2"))==Reply.State.Unknown);
            Require(new Reply{code=1,msg="令牌错误"}.Classify(sample)==Reply.State.Unknown);
            Require(new Reply{code=1,msg="本机未下线"}.Classify(sample)==Reply.State.Unknown);
            Require(new Reply{code=1,msg="未认证",dialCode="ok:dialup"}.Classify(sample)==Reply.State.Unknown);
            Require(new Reply{code=1,msg="已在线，请先下线"}.Classify(sample)==Reply.State.Unknown);
            var retry=new Retry();var t=DateTime.UtcNow;
            for(int i=0;i<3;i++)retry.Attempts.Enqueue(t);
            Require(!retry.Ready(t) && retry.Ready(t.AddMinutes(5)));
            Console.WriteLine("Passed: mock flow, credential guard, forced change, CAPTCHA, rejection, encoding, status, limiter");
            var ui=new App(true);
            var sim=new Mock();
            var frame=new System.Windows.Threading.DispatcherFrame();
            Exception failure=null;
            ui.w.Dispatcher.BeginInvoke(new Action(async ()=>{
                try{
                    if(args.Length>0 && args[0]=="--home"){
                        await new App(true).ObserveLocalOnly();return;
                    }
                    await new App(true).SignInScenarios();
                    if(args.Length>0 && args[0]=="--sign-in")return;
                    await new App(true).CheckNetworks();
                    await new App(true).SimulateEviction(new Mock(),sample);
                    await ui.Simulate(()=>new Portal(sim),sample,()=>sim.online=true,()=>sim.posts);
                }
                catch(Exception ex){failure=ex;}
                finally{frame.Continue=false;}
            }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if(failure!=null)throw failure;
            if(args.Length>0 && (args[0]=="--home" || args[0]=="--sign-in"))return;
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
            ui.RenderCampuses();
        }catch(Exception e){Console.WriteLine(e.GetBaseException().GetType().Name+" "+e.GetBaseException().Message+" "+e.GetBaseException().StackTrace);Environment.ExitCode=1;}
    }
}
}
