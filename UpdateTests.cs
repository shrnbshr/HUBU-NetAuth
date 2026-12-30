using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Hubu {
internal static class UpdateTests {
    static void Require(bool ok){if(!ok)throw new Exception("Update check failed");}
    sealed class Redirect:HttpMessageHandler {
        readonly Uri target;
        internal Redirect(string location){target=new Uri(location);}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            Require(request.RequestUri.Host=="github.com" && request.RequestUri.AbsolutePath.Contains("/latest/download/"));
            Require(request.Headers.Authorization==null && !request.Headers.Contains("Cookie"));
            var response=new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location=target;
            return Task.FromResult(response);
        }
    }
    internal static void CheckManifest(){
        using(var signer=new ECDsaCng(256)){
            signer.HashAlgorithm=CngAlgorithm.Sha256;
            var pub=signer.Key.Export(CngKeyBlobFormat.EccPublicBlob);
            byte[] Manifest(string version)=>Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {
                product="HUBU-NetAuth",version,size=3,sha256=new string('0',64),notes="示例"
            }));
            UpdateInfo Signed(string version){
                var data=Manifest(version);
                return UpdateInfo.Verify(data,signer.SignData(data),pub);
            }
            void Reject(Action action){
                try{action();throw new Exception("Unexpectedly accepted invalid update");}
                catch(InvalidDataException){}
            }
            Require(Signed("1.10.0").Number>Signed("1.9.0").Number);
            Reject(()=>Signed("1.4.0-beta"));Reject(()=>Signed("1.4.0/extra"));Reject(()=>Signed("01.2.3"));
            var msg=Manifest(UpdateInfo.Current.ToString(3));
            var signature=signer.SignData(msg);
            Reject(()=>UpdateInfo.Verify(msg,signature,UpdateInfo.PublicKey()));
            msg[1]^=1;Reject(()=>UpdateInfo.Verify(msg,signature,pub));
            msg[1]^=1;signature[0]^=1;Reject(()=>UpdateInfo.Verify(msg,signature,pub));
            Reject(()=>Signed("2.0.0").Validate(new MemoryStream(new byte[3])));
            using(var feed=new UpdateFeed()){
                foreach(var v in new[]{"0.1.0",UpdateInfo.Current.ToString(3)})
                    Reject(()=>feed.Download(Signed(v),"",null,CancellationToken.None).GetAwaiter().GetResult());
            }
            foreach(string url in new[]{"https://github.com/another/repository","http://github.com/shrnbshr/HUBU-NetAuth/releases/"}){
                using(var feed=new UpdateFeed(new Redirect(url)))
                    Reject(()=>feed.Latest(CancellationToken.None).GetAwaiter().GetResult());
            }
        }
        Console.WriteLine("Passed: versions, downgrades, prerelease, key mismatch, metadata, signature, redirects and EXE tampering");
    }
    internal static async Task Live(){
        using(var feed=new UpdateFeed())
        using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(80))){
            var info=await feed.Latest(cancel.Token);
            if(info.Number>UpdateInfo.Current){
                var job=new Install();
                try{await feed.Download(info,job.Pending,null,cancel.Token);}
                finally{job.Discard();}
            }else{
                Require(info.Number==UpdateInfo.Current);
                using(var exe=File.OpenRead(Path.Combine("dist","HUBU-NetAuth.exe")))info.Validate(exe);
            }
            Console.WriteLine("Verified live signed release V"+info.version+" / "+info.size+" bytes");
        }
    }
#if UPDATE_FIXTURE
    // Test-only transport. All requests go to the temporary loopback fixture.
    sealed class Fixture:DelegatingHandler {
        readonly Uri origin;
        public Fixture(string port):base(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){
            origin=new Uri("http://127.0.0.1:"+int.Parse(port)+"/");
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            if(!request.RequestUri.AbsolutePath.StartsWith("/shrnbshr/HUBU-NetAuth/releases/"))throw new InvalidDataException();
            request.RequestUri=new Uri(origin,request.RequestUri.AbsolutePath.TrimStart('/'));
            return base.SendAsync(request,ct);
        }
    }
    [STAThread] public static int Main(string[] args){
        if(args[0]=="--apply")return Install.Apply(args);
        if(args[0]=="--updated" && File.Exists("fail-start"))return 20;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var demo=new App(true);
        demo.w.Opacity=0;demo.w.ShowActivated=false;demo.w.ShowInTaskbar=false;
        demo.w.Left=-14000;demo.w.Top=-14000;demo.w.WindowStartupLocation=WindowStartupLocation.Manual;
        if(Array.IndexOf(args,"--tray")<0)demo.w.Show();
        app.Dispatcher.BeginInvoke(new Action(async ()=>{
            try{
                if(args[0]=="--updated" || args[0]=="--restored"){
                    Require(Install.Acknowledge(args));
                    File.WriteAllText("result.txt",args[0]+" "+UpdateInfo.Current+" "+demo.w.IsVisible);
                    await Task.Delay(1500);
                    app.Shutdown();
                }else{
                    await demo.ExerciseUpdate(()=>new UpdateFeed(new Fixture(args[0])));
                }
            }catch(Exception ex){
                File.WriteAllText("error.txt",ex.Message+" "+ex.StackTrace);
                app.Shutdown(9);
            }
        }));
        return app.Run();
    }
#endif
}
#if UPDATE_FIXTURE
internal partial class App {
    sealed class DelayedDownload:HttpMessageHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            await Task.Delay(Timeout.Infinite,ct);
            throw new InvalidOperationException();
        }
    }
    internal async Task ExerciseUpdate(Func<UpdateFeed> feeds){
        void ClickButton(string id)=>B(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent,B(id)));
        async Task WaitForIdle(){
            for(int i=0;updateCancel!=null && i<400;i++)await Task.Delay(50);
            if(updateCancel!=null)throw new TimeoutException();
        }
        keyboardAction=true;Page(3);
        createFeed=feeds;
        CheckRelease(true);
        ClickButton("UpdateButton");
        if((string)B("UpdateButton").Content!="检查中…" || backgroundCheck)throw new Exception("Silent check feedback");
        await WaitForIdle();
        if(File.Exists("current")){
            if(offer!=null || Part("UpdateBadge").IsVisible || Text("UpdateHint").Text!="已是最新版本" ||
               opt.LastUpdateCheckUtc==0)throw new Exception("Current version not recognized");
            Application.Current.Shutdown();
            return;
        }
        if(offer==null || !Part("UpdateBadge").IsVisible)throw new Exception("No offer");
        ClickButton("UpdateButton");
        if(!Part("UpdateLayer").IsVisible || Text("UpdateNotes").Text!=offer.notes)throw new Exception("No release notes");
        createFeed=()=>new UpdateFeed(new DelayedDownload());
        ClickButton("UpdateConfirm");
        if(!downloading || !Part("DownloadMeter").IsVisible)throw new Exception("No progress");
        ClickButton("UpdateLater");
        await WaitForIdle();
        if(downloading || !Text("UpdateMessage").Text.Contains("已取消") || !B("UpdateConfirm").IsEnabled ||
           Directory.GetFiles(".","*.new").Length!=0)throw new Exception("Cancel failed");
        createFeed=feeds;
        ClickButton("UpdateConfirm");
        if(File.Exists("tray"))w.Hide();
        await WaitForIdle();
        // Success shuts down this dispatcher during handoff.
        if(File.Exists("tamper") && Text("UpdateMessage").Text.Contains("未通过安全校验")){
            File.WriteAllText("rejected.txt","integrity");
            Application.Current.Shutdown();
        }else if(!quitting)throw new Exception("Update did not complete: "+Text("UpdateMessage").Text);
    }
}
#endif
}
